# YBT sunucusunun Docker'a geçiş planı (Ubuntu) — HAZIRLIK, UYGULANMADI

Revizyon 59 kapsamında hazırlandı. **Bu plan kullanıcının ayrı onayı olmadan uygulanmaz.** Şu an Ubuntu
sunucusunda (`<sunucu>`) YBT.Server 0.11.6 systemd servisi ve yerel PostgreSQL çalışıyor. Bu belgedeki hiçbir
adım çalıştırılmadı. Sunucu adresi, kullanıcı adı ve parola bu belgeye yazılmaz.

## Değişmeyecekler

- Mevcut systemd servisi, PostgreSQL kümesi, `ybt` veritabanı ve kullanıcıları SİLİNMEZ. Geçiş başarısız olursa
  bunlar hiç değişmeden geri dönüş noktası olarak kalır.
- Güvenlik duvarı (ufw / iptables), Nginx (sunucudaki), VPN, SSH ayarları değiştirilmez.
- Docker'daki Nginx yalnızca `127.0.0.1`'e yayın yapar; dış erişim ayrı bir onaylı aşamadır (Public IP, WAN,
  Cloudflare, VPN ertelendi).

## Ön koşullar (onaydan sonra, salt okunur denetimlerle)

1. Ubuntu'da Docker Engine + Compose eklentisi kurulu mu (`docker version`, `docker compose version`).
   Kurulu değilse kurulum ayrıca onaylanır.
2. Disk: veritabanı boyutunun en az 3 katı boş alan (`df -h`, `sudo -u postgres psql -c "\l+"`).
3. Geliştirmede kalite kapısından geçmiş imaj: `ybt-server:<sürüm>` (Windows: `docker save ybt-server:<sürüm> -o ybt-server-<sürüm>.tar`
   + SHA-256).

## Adımlar

1. **Yedek (salt okunur):** mevcut veritabanı
   `sudo -u postgres pg_dump -Fc ybt > /var/backups/ybt/ybt-gecis-oncesi-<zaman>.dump` ve
   `pg_restore -l` ile doğrulama, SHA-256 kaydı. Yedek ikinci bir konuma da kopyalanır.
2. **Taşıma:** imaj arşivi + `docker/` klasörü (`compose.yaml`, `compose.uretim.yaml`, `nginx/`, `postgres/init/`)
   `/opt/ybt-docker/` altına. `docker load -i ...` ve SHA-256 denetimi.
3. **Parolalar:** `/etc/ybt-docker/secrets/postgres_password.txt` ve `ybt_app_db_password.txt` sunucuda rastgele
   üretilir (`openssl rand -base64 32`), izin `600`, sahibi root. Sohbet / belge / depoya yazılmaz.
4. **Paralel kurulum:** Docker projesi `ybt-prod` ayrı bir yerel portta (ör. mevcut servisle çakışmayan bir port)
   başlatılır. Mevcut systemd servisi bu sırada ÇALIŞMAYA DEVAM EDER.
5. **Veri aktarımı:** 1. adımdaki yedek Docker PostgreSQL'ine
   `pg_restore --clean --if-exists --no-owner --role=ybt_app --single-transaction --exit-on-error`
   (Windows'taki `YBT-GeriYukle.ps1` ile aynı kurallar).
6. **Doğrulama:** `/health/ready` 200; kullanıcı / bilgisayar / reader / işlem kaydı sayıları kaynakla aynı;
   Web Admin'de mevcut yöneticiyle giriş; envanter anlık görüntüsü özeti (`ContentSha256`) kaynakla aynı.
7. **Geçiş (ayrı onay):** systemd servisi `systemctl stop` + `disable` (SİLİNMEZ), Docker Nginx'i servisin eski
   yerel portuna alınır ya da SSH tüneli yeni porta yönlendirilir. Kısa kesinti olur; yarış günü yapılmaz.
8. **İzleme:** 24 saat `docker compose ps`, sağlık denetimleri ve günlükler izlenir.

## Geri dönüş

- 7. adımdan önce: yalnızca `ybt-prod` projesi durdurulur (`docker compose stop`; volume silinmez). Mevcut servis
  hiç değişmediği için başka işlem gerekmez.
- 7. adımdan sonra: Docker projesi durdurulur, `systemctl enable --now ybt-server` ile eski servis açılır. Docker'da
  yapılmış değişiklikler gerekiyorsa Docker veritabanından alınan yedek ayrıca değerlendirilir (otomatik geri
  yazılmaz).

## Onay noktaları

| Adım | Onay |
| --- | --- |
| Docker Engine kurulumu (gerekirse) | Ayrı onay |
| 1–6 (paralel kurulum, mevcut servis çalışırken) | Ayrı onay |
| 7 (asıl geçiş) | Ayrı onay, yarış günü değil |
| Dış erişim (Public IP / Cloudflare / VPN) | Ertelendi, ayrı aşama |
