#!/bin/bash
# YBT PostgreSQL ilk kurulum (Revizyon 59). YALNIZCA bos veri klasorunde (ilk baslatma) calisir; var olan veritabanina DOKUNMAZ.
# Uygulama kullanicisi ybt_app ayri tanimlanir (super kullanici degil); parola Docker secret dosyasindan okunur, komut satirina yazilmaz.
# Tablolari YBT.Server surum numarali gecislerle (ybt_schema_migrations) kendisi olusturur.
set -euo pipefail
if [ ! -s /run/secrets/ybt_app_db_password ]; then
  echo "HATA: ybt_app parola dosyasi (/run/secrets/ybt_app_db_password) yok ya da bos." >&2
  exit 1
fi
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<'EOSQL'
\set apppw `cat /run/secrets/ybt_app_db_password`
CREATE ROLE ybt_app LOGIN PASSWORD :'apppw' NOSUPERUSER NOCREATEDB NOCREATEROLE;
\unset apppw
ALTER DATABASE ybt OWNER TO ybt_app;
ALTER SCHEMA public OWNER TO ybt_app;
REVOKE ALL ON DATABASE ybt FROM PUBLIC;
GRANT CONNECT, TEMPORARY ON DATABASE ybt TO ybt_app;
EOSQL
echo "YBT: ybt_app kullanicisi ve ybt veritabani hazir."
