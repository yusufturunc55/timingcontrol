#!/usr/bin/env bash
# YBT.Server elle geri donus (Revizyon 58): guncelle.sh'nin sakladigi onceki surume (/opt/ybt-server.onceki) doner.
#   sudo bash /opt/ybt-server/deploy/geri-al.sh
# Program dosyalari degistirilir; /etc/ybt-server (ortam dosyasi, veritabani parolasi) ve veritabani DEGISTIRILMEZ.
# Simdiki surum /opt/ybt-server.geri-alinan-<zaman> olarak saklanir (silinmez).
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then echo "HATA: sudo ile calistirin: sudo bash $0" >&2; exit 1; fi
APP=/opt/ybt-server
PREV="$APP.onceki"
URL=http://127.0.0.1:5080
TS="$(date -u +%Y%m%d-%H%M%S)"

[ -f "$PREV/YBT.Server.dll" ] || { echo "HATA: onceki surum yok ($PREV)." >&2; exit 1; }
# --surum yalnizca 0.11.6 (Revizyon 58) ve sonrasinda vardir; eski surume verilirse sunucuyu baslatir -> once surum denetlenir.
OLD_VER=""
if [ -f "$PREV/deploy/guncelle.sh" ]; then
  DOTNET="$(readlink -f "$(command -v dotnet)")"
  OLD_VER="$("$DOTNET" "$PREV/YBT.Server.dll" --surum 2>/dev/null | head -n1 || true)"
fi
CUR_VER="$(curl -fsS "$URL/api/v1/server/info" 2>/dev/null | sed -n 's/.*"version":"\([^"]*\)".*/\1/p' || true)"
echo "Simdiki surum: ${CUR_VER:-bilinmiyor}  ->  geri donulecek surum: ${OLD_VER:-0.11.4 ya da oncesi}"
if [ -t 0 ]; then
  read -r -p "Devam edilsin mi? (evet/hayir): " ANSWER
  [ "$ANSWER" = "evet" ] || { echo "Vazgecildi."; exit 0; }
fi

systemctl stop ybt-server || true
mv "$APP" "$APP.geri-alinan-$TS"
cp -a "$PREV" "$APP"
systemctl start ybt-server
for _ in $(seq 1 30); do
  if curl -fsS "$URL/health/live" >/dev/null 2>&1; then
    echo "Tamam: onceki surum calisiyor. Geri alinan surum: $APP.geri-alinan-$TS"
    curl -sS "$URL/health"; echo
    exit 0
  fi
  sleep 1
done
echo "HATA: onceki surum yanit vermedi. Denetleyin: journalctl -u ybt-server -n 100" >&2
exit 1
