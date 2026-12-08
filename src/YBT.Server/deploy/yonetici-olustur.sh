#!/usr/bin/env bash
# YBT Web Admin ilk yonetici hesabi (Revizyon 58). Varsayilan / sabit parola YOKTUR; parola BU SUNUCU TERMINALINDE gizli olarak iki kez sorulur.
#   sudo bash /opt/ybt-server/deploy/yonetici-olustur.sh <kullanici-adi>
#   sudo bash /opt/ybt-server/deploy/yonetici-olustur.sh --parola-sifirla <kullanici-adi>    (erisimi kaybeden yonetici icin)
# Veritabani baglantisi servisle ayni yapilandirmadan okunur (/etc/ybt-server/ybt-server.env + db-password); hicbir dosya degistirilmez.
# Parola ozeti (PBKDF2-SHA256) veritabanina yazilir; acik parola hicbir yere kaydedilmez. Islem kaydina "sunucu-konsolu" olarak yazilir.
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then echo "HATA: sudo ile calistirin: sudo bash $0 <kullanici-adi>" >&2; exit 1; fi
if [ ! -t 0 ]; then echo "HATA: bu komut etkilesimli terminal ister (parola gizli olarak sorulur)." >&2; exit 1; fi

MODE=--yonetici-olustur
if [ "${1:-}" = "--parola-sifirla" ]; then MODE=--parola-sifirla; shift; fi
NAME="${1:-}"
if [ -z "$NAME" ]; then echo "Kullanim: sudo bash $0 [--parola-sifirla] <kullanici-adi>" >&2; exit 1; fi

APP=/opt/ybt-server
ETC=/etc/ybt-server
[ -f "$APP/YBT.Server.dll" ] || { echo "HATA: $APP/YBT.Server.dll yok." >&2; exit 1; }
[ -f "$ETC/ybt-server.env" ] || { echo "HATA: $ETC/ybt-server.env yok." >&2; exit 1; }
DOTNET="$(readlink -f "$(command -v dotnet)")"

exec "$DOTNET" "$APP/YBT.Server.dll" "$MODE" "$NAME" --ortam-dosyasi "$ETC/ybt-server.env" --parola-dosyasi "$ETC/db-password"
