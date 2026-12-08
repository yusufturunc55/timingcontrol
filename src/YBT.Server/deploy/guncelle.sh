#!/usr/bin/env bash
# YBT.Server guvenli guncelleme betigi (Revizyon 58). Ubuntu, sudo ile (paket /tmp/ybt-server altina acildiktan sonra):
#   sudo bash /tmp/ybt-server/YBT.Server/deploy/guncelle.sh
# Sirasiyla:
#   1. Denetim: paket, ASP.NET Core Runtime 10, mevcut kurulum, /etc/ybt-server/ybt-server.env ve db-password (DEGISTIRILMEZ).
#   2. Veritabani yedegi: pg_dump (salt okunur) -> /var/backups/ybt-server/ybt-<zaman>.dump. Yedek alinamazsa guncelleme YAPILMAZ.
#   3. Program yedegi: /opt/ybt-server -> /opt/ybt-server.onceki (geri donus kaynagi); servis dosyasi yedegi.
#   4. Yeni surum kurulur, servis baslatilir; /health/live ve (onceden hazirsa) /health/ready (veritabani + sema) beklenir.
#   5. Basarisizsa OTOMATIK GERI DONUS: onceki program ve servis dosyasi geri yuklenir, servis yeniden baslatilir.
# YAPMADIKLARI: Nginx, guvenlik duvari (ufw), VPN, PostgreSQL ayarlari ve dis ag erisimi DEGISTIRILMEZ; veritabani silinmez / yeniden
# olusturulmaz (yeni surum yalnizca eksik tablolari ekler); parola dosyasi ve ortam dosyasi okunmaz-yazilmaz (yalnizca varligi denetlenir).
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then echo "HATA: sudo ile calistirin: sudo bash $0" >&2; exit 1; fi

PKG="$(cd "$(dirname "$0")/.." && pwd)"
APP=/opt/ybt-server
PREV="$APP.onceki"
ETC=/etc/ybt-server
UNIT=/etc/systemd/system/ybt-server.service
BACKUPS=/var/backups/ybt-server
TS="$(date -u +%Y%m%d-%H%M%S)"
URL=http://127.0.0.1:5080
SKIP_DB_BACKUP=0
for arg in "$@"; do
  case "$arg" in
    --veritabani-yedeksiz) SKIP_DB_BACKUP=1 ;;
    *) echo "HATA: bilinmeyen secenek: $arg" >&2; exit 1 ;;
  esac
done

say() { echo "[guncelle] $*"; }
fail() { echo "[guncelle] HATA: $*" >&2; exit 1; }

# ---------------------------------------------------------------- 1. denetim
[ -f "$PKG/YBT.Server.dll" ] || fail "$PKG icinde YBT.Server.dll yok (paketi dogru klasore actiniz mi?)"
[ "$PKG" != "$APP" ] || fail "betik kurulu klasorden degil, acilan paketten calistirilmali (/tmp/ybt-server/YBT.Server/deploy/guncelle.sh)."
[ -f "$APP/YBT.Server.dll" ] || fail "mevcut kurulum yok ($APP). Ilk kurulum icin: sudo bash $PKG/deploy/kur.sh"
[ -f "$ETC/ybt-server.env" ] || fail "$ETC/ybt-server.env yok. Mevcut yapilandirma bulunamadi; guncelleme durduruldu."
[ -s "$ETC/db-password" ] || fail "$ETC/db-password yok ya da bos. Mevcut yapilandirma bulunamadi; guncelleme durduruldu."

DOTNET="$(command -v dotnet || true)"
[ -n "$DOTNET" ] || fail "dotnet bulunamadi (ASP.NET Core Runtime 10 kurulu olmali)."
DOTNET="$(readlink -f "$DOTNET")"
"$DOTNET" --list-runtimes | grep -q '^Microsoft.AspNetCore.App 10\.' || fail "ASP.NET Core Runtime 10 bulunamadi."

NEW_VER="$("$DOTNET" "$PKG/YBT.Server.dll" --surum 2>/dev/null | head -n1 || true)"
[ -n "$NEW_VER" ] || fail "paketteki surum okunamadi."
OLD_VER="bilinmiyor"
PRE_READY=0
if systemctl is-active --quiet ybt-server; then
  OLD_VER="$(curl -fsS "$URL/api/v1/server/info" 2>/dev/null | sed -n 's/.*"version":"\([^"]*\)".*/\1/p' || true)"
  [ -n "$OLD_VER" ] || OLD_VER="bilinmiyor"
  if curl -fsS "$URL/health/ready" >/dev/null 2>&1; then PRE_READY=1; fi
fi
say "Kurulu surum: $OLD_VER  ->  yeni surum: $NEW_VER  (onceden hazir: $([ $PRE_READY -eq 1 ] && echo evet || echo hayir))"

install -d -m 700 -o root -g root "$BACKUPS"

# ---------------------------------------------------------------- 2. veritabani yedegi (salt okunur)
DBNAME="$(sed -n 's/^ConnectionStrings__Ybt=.*[Dd]atabase=\([^;]*\).*/\1/p' "$ETC/ybt-server.env" | head -n1)"
DBNAME="${DBNAME:-ybt}"
if [ "$SKIP_DB_BACKUP" -eq 1 ]; then
  say "UYARI: veritabani yedegi kullanici istegiyle atlandi (--veritabani-yedeksiz)."
else
  command -v pg_dump >/dev/null || fail "pg_dump yok; veritabani yedegi alinamadi. Guncelleme yapilmadi."
  DUMP="$BACKUPS/ybt-$TS.dump"
  if ! ( umask 077; runuser -u postgres -- pg_dump -Fc -d "$DBNAME" > "$DUMP" ); then
    rm -f "$DUMP"
    fail "veritabani yedegi alinamadi (pg_dump, veritabani $DBNAME). Guncelleme yapilmadi; mevcut surum calismaya devam ediyor."
  fi
  say "Veritabani yedegi: $DUMP ($(du -h "$DUMP" | cut -f1))"
fi

# ---------------------------------------------------------------- 3. program ve servis dosyasi yedegi
rm -rf "$PREV"
cp -a "$APP" "$PREV"
UNIT_BACKUP=""
if [ -f "$UNIT" ]; then UNIT_BACKUP="$BACKUPS/ybt-server.service-$TS"; cp -a "$UNIT" "$UNIT_BACKUP"; fi
say "Program yedegi: $PREV (surum $OLD_VER)"

rollback() {
  echo "[guncelle] GERI DONUS: onceki surum geri yukleniyor..." >&2
  journalctl -u ybt-server -n 40 --no-pager >&2 || true
  systemctl stop ybt-server || true
  rm -rf "$APP.basarisiz-$TS"
  if [ -d "$APP" ]; then mv "$APP" "$APP.basarisiz-$TS"; fi
  cp -a "$PREV" "$APP"
  if [ -n "$UNIT_BACKUP" ]; then cp -a "$UNIT_BACKUP" "$UNIT"; fi
  systemctl daemon-reload
  systemctl start ybt-server || true
  for _ in $(seq 1 30); do
    if curl -fsS "$URL/health/live" >/dev/null 2>&1; then
      echo "[guncelle] Onceki surum ($OLD_VER) yeniden calisiyor. Basarisiz kurulum: $APP.basarisiz-$TS" >&2
      echo "[guncelle] Veritabani geri yuklenmedi: yeni surum yalnizca tablo ekler, onceki surum onlari kullanmaz. Gerekirse yedek: ${DUMP:-yok}" >&2
      exit 1
    fi
    sleep 1
  done
  echo "[guncelle] KRITIK: onceki surum de yanit vermedi. Denetleyin: journalctl -u ybt-server -n 100" >&2
  exit 2
}

# ---------------------------------------------------------------- 4. yeni surum
if systemctl is-active --quiet ybt-server; then systemctl stop ybt-server; say "Servis durduruldu."; fi
trap 'echo "[guncelle] beklenmeyen hata (satir $LINENO)" >&2; rollback' ERR
rm -rf "$APP.yeni"
cp -a "$PKG" "$APP.yeni"
chown -R root:ybt-server "$APP.yeni"
find "$APP.yeni" -type d -exec chmod 750 {} +
find "$APP.yeni" -type f -exec chmod 640 {} +
rm -rf "$APP"
mv "$APP.yeni" "$APP"

NEW_UNIT="$(mktemp)"
sed "s#/usr/bin/dotnet#$DOTNET#" "$PKG/deploy/ybt-server.service" > "$NEW_UNIT"
if ! cmp -s "$NEW_UNIT" "$UNIT"; then
  install -m 644 "$NEW_UNIT" "$UNIT"
  say "Servis dosyasi guncellendi (yedek: ${UNIT_BACKUP:-yok})."
fi
rm -f "$NEW_UNIT"
systemctl daemon-reload
systemctl start ybt-server
trap - ERR

ok=0
for _ in $(seq 1 40); do
  if curl -fsS "$URL/health/live" >/dev/null 2>&1; then
    if [ "$PRE_READY" -eq 0 ] || curl -fsS "$URL/health/ready" >/dev/null 2>&1; then ok=1; break; fi
  fi
  sleep 1
done
if [ "$ok" -ne 1 ]; then
  echo "[guncelle] Yeni surum saglik denetiminden gecmedi:" >&2
  curl -sS "$URL/health" >&2 || true
  echo >&2
  rollback
fi

RUNNING="$(curl -fsS "$URL/api/v1/server/info" | sed -n 's/.*"version":"\([^"]*\)".*/\1/p')"
say "Tamam: YBT.Server $RUNNING calisiyor."
echo "--- /health"; curl -sS "$URL/health"; echo
echo "--- dinlenen adres (yalnizca 127.0.0.1:5080 olmali)"; ss -ltnp | grep ':5080' || true
if curl -fsS "$URL/api/v1/auth/status" 2>/dev/null | grep -q '"usersExist":false'; then
  echo "Web Admin icin henuz yonetici yok. Olusturmak icin:  sudo bash $APP/deploy/yonetici-olustur.sh <kullanici-adi>"
fi
echo "Geri donus gerekirse:  sudo bash $APP/deploy/geri-al.sh"
