#!/usr/bin/env bash
# YBT.Server ilk kurulum betigi (Revizyon 56; Revizyon 58: mevcut kurulumda guvenli guncelleme betigine (guncelle.sh) devreder). Ubuntu, sudo ile:
#   sudo bash YBT.Server/deploy/kur.sh
# Yaptiklari:
#   - ybt-server sistem kullanicisi (giris yapamaz)
#   - uygulama dosyalari -> /opt/ybt-server (onceki surum /opt/ybt-server.onceki olarak bir kez saklanir)
#   - /etc/ybt-server/ybt-server.env (yoksa ornekten; PAROLA ICERMEZ)
#   - /etc/ybt-server/db-password (yoksa parola BU TERMINALDE gizli olarak sorulur; yalnizca root okur)
#   - systemd servisi ybt-server (127.0.0.1:5080)
# YAPMADIKLARI: Nginx, guvenlik duvari (ufw), PostgreSQL ayarlari, dis ag erisimi DEGISTIRILMEZ. Veritabani silinmez; Web Admin tablolarini
# (ybt_ onekli) servis ilk calismada surumlendirilmis migration'larla ekler (Revizyon 58).
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then echo "HATA: sudo ile calistirin: sudo bash $0" >&2; exit 1; fi

PKG="$(cd "$(dirname "$0")/.." && pwd)"
APP=/opt/ybt-server
ETC=/etc/ybt-server
UNIT=/etc/systemd/system/ybt-server.service

if [ ! -f "$PKG/YBT.Server.dll" ]; then echo "HATA: $PKG icinde YBT.Server.dll yok (paketi dogru klasore actiniz mi?)" >&2; exit 1; fi

# Revizyon 58: mevcut kurulum varsa guvenli guncelleme (veritabani yedegi, otomatik geri donus) kullanilir.
if [ -f "$APP/YBT.Server.dll" ]; then
  echo "Mevcut kurulum bulundu ($APP): guvenli guncelleme betigi calistiriliyor (deploy/guncelle.sh)."
  exec bash "$PKG/deploy/guncelle.sh" "$@"
fi

DOTNET="$(command -v dotnet || true)"
if [ -z "$DOTNET" ]; then echo "HATA: dotnet bulunamadi (ASP.NET Core Runtime 10 kurulu olmali)." >&2; exit 1; fi
DOTNET="$(readlink -f "$DOTNET")"
if ! "$DOTNET" --list-runtimes | grep -q '^Microsoft.AspNetCore.App 10\.'; then
  echo "HATA: ASP.NET Core Runtime 10 bulunamadi:" >&2; "$DOTNET" --list-runtimes >&2; exit 1
fi
echo "dotnet: $DOTNET"

if ! id ybt-server >/dev/null 2>&1; then
  useradd --system --no-create-home --home-dir /nonexistent --shell /usr/sbin/nologin ybt-server
  echo "Sistem kullanicisi olusturuldu: ybt-server"
fi

if systemctl is-active --quiet ybt-server; then systemctl stop ybt-server; echo "Calisan servis durduruldu."; fi

# Uygulama dosyalari (program dosyalaridir; veri / gunluk degildir).
rm -rf "$APP.yeni"
cp -a "$PKG" "$APP.yeni"
if [ -d "$APP" ]; then rm -rf "$APP.onceki"; mv "$APP" "$APP.onceki"; echo "Onceki surum: $APP.onceki"; fi
mv "$APP.yeni" "$APP"
chown -R root:ybt-server "$APP"
find "$APP" -type d -exec chmod 750 {} +
find "$APP" -type f -exec chmod 640 {} +

# Yapilandirma (mevcutsa DEGISTIRILMEZ).
install -d -m 750 -o root -g root "$ETC"
if [ ! -f "$ETC/ybt-server.env" ]; then
  install -m 600 -o root -g root "$PKG/deploy/ybt-server.env.example" "$ETC/ybt-server.env"
  echo "Ortam dosyasi olusturuldu: $ETC/ybt-server.env (parola icermez; gerekirse duzenleyin)"
fi
if [ ! -s "$ETC/db-password" ]; then
  if [ -t 0 ]; then
    read -r -s -p "ybt_app PostgreSQL parolasi (ekranda gorunmez, yalnizca bu sunucuda saklanir): " DBPASS; echo
    if [ -z "$DBPASS" ]; then echo "HATA: parola bos." >&2; exit 1; fi
    ( umask 077; printf '%s' "$DBPASS" > "$ETC/db-password" )
    unset DBPASS
  else
    echo "HATA: $ETC/db-password yok ve terminal yok. Olusturun: sudo install -m 600 /dev/null $ETC/db-password && sudo nano $ETC/db-password" >&2
    exit 1
  fi
fi
chown root:root "$ETC/db-password"; chmod 600 "$ETC/db-password"

# systemd servisi.
sed "s#/usr/bin/dotnet#$DOTNET#" "$PKG/deploy/ybt-server.service" > "$UNIT"
chmod 644 "$UNIT"
systemctl daemon-reload
systemctl enable ybt-server >/dev/null
systemctl start ybt-server
echo "Servis baslatildi. Denetim:"

ok=0
for i in $(seq 1 20); do
  if curl -fsS http://127.0.0.1:5080/health/live >/dev/null 2>&1; then ok=1; break; fi
  sleep 1
done
if [ "$ok" -ne 1 ]; then
  echo "HATA: servis yanit vermedi. Son kayitlar:" >&2
  journalctl -u ybt-server -n 40 --no-pager >&2 || true
  exit 1
fi
echo "--- /health/live"; curl -sS http://127.0.0.1:5080/health/live; echo
echo "--- /health/ready (veritabani)"; curl -sS http://127.0.0.1:5080/health/ready; echo
echo "--- dinlenen adres (yalnizca 127.0.0.1:5080 olmali)"; ss -ltnp | grep ':5080' || true
echo "Tamam. Gunlukler: journalctl -u ybt-server -f  ve  /var/log/ybt-server/"
echo "Web Admin ilk yonetici hesabi:  sudo bash $APP/deploy/yonetici-olustur.sh <kullanici-adi>"
