#!/bin/sh
# YBT veritabani geri yukleme (Revizyon 71; YBT-GeriYukle.ps1 postgres konteynerinde calistirir): TEK ISLEM - hata olursa hicbir sey degismez.
# Yedek onceki bir semadan olabilir: hedefte yedekten SONRA eklenmis YBT tablolari da (yabanci anahtarlariyla) kaldirilir; sunucu acilista
# eksik tablolari surum numarali gecislerle yeniden ekler. Yalnizca public semasindaki ybt_ onekli tablolar.
set -e
dump="$1"
sql="$dump.sql"
psql -U postgres -d ybt -At -c "select format('drop table if exists %I.%I cascade;', schemaname, tablename) from pg_tables where schemaname = 'public' and left(tablename, 4) = 'ybt_'" > "$sql"
pg_restore -f - --no-owner --role=ybt_app "$dump" >> "$sql"
psql -U postgres -d ybt -q --single-transaction -v ON_ERROR_STOP=1 -f "$sql" > /dev/null
