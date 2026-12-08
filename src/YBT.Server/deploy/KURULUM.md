# YBT.Server — Ubuntu kurulum ve güncelleme talimatı (Revizyon 58, sürüm 0.11.6)

YBT merkezi sunucusu ve **YBT Web Admin** paneli (Revizyon 58: kullanıcı girişi, Dashboard, merkezi bilgisayar / reader envanteri, kullanıcılar, işlem kayıtları). Sunucu **yalnızca bu makinede** (`127.0.0.1:5080`) dinler; dış ağa açılmaz.

Şu uç noktaları sunar:

- sağlık denetimi;
- veritabanı bağlantı denetimi;
- sürüm bilgisi;
- çalışma süresi;
- UTC saat.

**Değişmeyenler:**

- Windows YBT uygulaması, yerel SQLite yarış dosyaları ve ana makineye Ethernet ile bağlı reader'lar sunucudan **bağımsız** çalışır. Sunucu ya da internet kesilse de yarış zamanlaması durmaz.
- Kurulum Nginx'i, güvenlik duvarını (ufw) ve PostgreSQL ayarlarını **değiştirmez**.
- Veritabanı **silinmez ve yeniden oluşturulmaz**. Sunucu ilk açılışta yalnızca eksik `ybt_` tablolarını sürüm numaralı geçişlerle (migration) ekler; geçişler `ybt_schema_migrations` tablosuna yazılır.
- Varsayılan ya da sabit yönetici parolası **yoktur**. İlk yönetici sunucu terminalinde oluşturulur (bölüm 3).

## Gerekenler (sunucuda hazır)

- Ubuntu, Linux x64
- ASP.NET Core Runtime 10. Denetlemek için:

  ```bash
  dotnet --list-runtimes
  ```

  Çıktıda `Microsoft.AspNetCore.App 10.x` görünmeli.
- PostgreSQL. Bu aşamada beklenen değerler:
  - veritabanı `ybt`;
  - kullanıcı `ybt_app`;
  - port `5432`;
  - yalnızca localhost erişimi.

## 1. Paketi Windows'tan sunucuya aktarın

Paket, Windows bilgisayardaki `dist\YBT.Server-linux-x64.tar.gz` dosyasıdır. Windows PowerShell'de, YBT klasöründe şunu çalıştırın (`<kullanıcı>` ve `<sunucu>` yerine kendi SSH bilgilerinizi yazın):

```powershell
scp .\dist\YBT.Server-linux-x64.tar.gz <kullanıcı>@<sunucu>:/tmp/
```

## 2. Sunucuda açın ve kurun

```bash
ssh <kullanıcı>@<sunucu>
rm -rf /tmp/ybt-server && mkdir /tmp/ybt-server
tar -xzf /tmp/YBT.Server-linux-x64.tar.gz -C /tmp/ybt-server
sudo bash /tmp/ybt-server/YBT.Server/deploy/kur.sh
```

`kur.sh` sırasıyla şunları yapar:

1. Giriş yapamayan bir `ybt-server` sistem kullanıcısı oluşturur.
2. Programı `/opt/ybt-server` klasörüne kopyalar. Önceki sürüm `/opt/ybt-server.onceki` olarak saklanır.
3. `/etc/ybt-server/ybt-server.env` dosyasını yoksa oluşturur. Bu dosyada **parola yoktur**; izni 600, sahibi root.
4. `/etc/ybt-server/db-password` yoksa `ybt_app` parolasını **sunucu terminalinde gizli olarak** sorar ve yalnızca root'un okuyabildiği bu dosyaya yazar.
   - Parola sohbete, e-postaya ya da başka bir dosyaya yazılmaz.
   - Servis parolayı systemd `LoadCredential` ile alır.
5. `ybt-server` systemd servisini kurar, açılışta başlayacak şekilde ayarlar ve hemen başlatır.
6. `/health/live` ve `/health/ready` adreslerini sınar ve dinlenen adresi gösterir.

Sunucuda daha önce kurulum varsa `kur.sh` işi kendiliğinden güvenli güncelleme betiğine (`guncelle.sh`) devreder (bölüm 8).

## 3. İlk yönetici hesabı (Web Admin)

Varsayılan kullanıcı ya da parola yoktur. İlk yöneticiyi **sunucu terminalinde** oluşturun:

```bash
sudo bash /opt/ybt-server/deploy/yonetici-olustur.sh <kullanıcı-adı>
```

- Parola ekrana yazılmadan iki kez sorulur. Kural: en az 12 karakter, kullanıcı adını içermez, en az 4 farklı karakter.
- Veritabanına yalnızca parolanın PBKDF2-SHA256 özeti yazılır; açık parola hiçbir yere kaydedilmez.
- İşlem kayıtlarına "sunucu-konsolu" olarak yazılır.
- Erişimi kaybeden yönetici için: `sudo bash /opt/ybt-server/deploy/yonetici-olustur.sh --parola-sifirla <kullanıcı-adı>` (o kullanıcının açık oturumları kapanır).

Diğer kullanıcılar Web Admin → Kullanıcılar sayfasından eklenir (rol: Yönetici / İzleyici). Yeni kullanıcı ilk girişte parolasını değiştirmek zorundadır.

Oturum güvenliği:

- Oturum çerezi `ybt_oturum` (HttpOnly, SameSite=Strict); veritabanında yalnızca özeti tutulur.
- 60 dakika işlem yapılmazsa ya da 12 saat sonunda oturum kapanır.
- 5 hatalı girişten sonra hesap 15 dakika kilitlenir.
- Giriş, çıkış, kullanıcı ve envanter değişiklikleri **Log Kayıtları** sayfasında (işlem kaydı) görünür.

## 4. Doğrulama (sunucuda)

```bash
systemctl status ybt-server --no-pager
curl -s http://127.0.0.1:5080/health/live
curl -s http://127.0.0.1:5080/health/ready
curl -s http://127.0.0.1:5080/health
curl -s http://127.0.0.1:5080/api/v1/server/info
curl -s http://127.0.0.1:5080/api/v1/time
ss -ltnp | grep 5080
```

Beklenen sonuçlar:

- `/health/ready` → HTTP 200. Yanıtta veritabanı `"state":"Connected"` ve şema durumu (`schema`: güncel sürüm 3) yazar. Şema kurulamadıysa 503 döner.
- `ss` çıktısında **yalnızca** `127.0.0.1:5080` görünür. `0.0.0.0:5080` ya da `*:5080` OLMAMALI.
- `/api/v1/time` → `ntpSynchronized: true`. Değer `false` ya da `null` ise sunucunun sistem saati eşitli değil ya da doğrulanamadı. Denetlemek için: `timedatectl`.

Veritabanı hata verirse yanıttaki `message` alanına bakın:

- "Kimlik doğrulaması başarısız (SQLSTATE 28P01)": parola yanlış. Dosyayı düzeltin, sonra servisi yeniden başlatın:

  ```bash
  sudo nano /etc/ybt-server/db-password
  sudo systemctl restart ybt-server
  ```

- "PostgreSQL'e ulaşılamadı": PostgreSQL çalışmıyor ya da port farklı. `/etc/ybt-server/ybt-server.env` dosyasındaki `ConnectionStrings__Ybt` satırını denetleyin.
- "Veritabanı kullanıcısının tablo oluşturma yetkisi yok (SQLSTATE 42501)": aşağıdaki "Veritabanı yetkisi" bölümüne bakın.

### Veritabanı yetkisi

Web Admin tabloları (`ybt_users`, `ybt_sessions`, `ybt_audit_log`, `ybt_meta`, `ybt_computers`, `ybt_readers`, `ybt_api_keys`, `ybt_schema_migrations`) `ybt` veritabanının `public` şemasında oluşturulur. PostgreSQL 15 ve sonrasında `public` şemasında tablo oluşturma izni varsayılan olarak yalnızca veritabanı sahibine verilir. `ybt_app` veritabanının sahibi değilse PostgreSQL yöneticisi olarak bir kez şunu çalıştırın:

```bash
sudo -u postgres psql -d ybt -c "GRANT CREATE ON SCHEMA public TO ybt_app;"
sudo systemctl restart ybt-server
```

Bu komut veri silmez ve başka kullanıcıların izinlerini değiştirmez. PostgreSQL 10 ve sonrası desteklenir.

## 5. Windows'tan Web Admin'e güvenli erişim (SSH tüneli — port açmadan)

Windows PowerShell'de:

```powershell
ssh -N -L 5080:127.0.0.1:5080 <kullanıcı>@<sunucu>
```

Tünel açıkken tarayıcıda **`http://localhost:5080`** adresini açın → YBT Web Admin giriş sayfası. Tünel kapanınca erişim de kapanır. Sunucuda hiçbir port dışarıya açılmaz; Nginx, VPN ve güvenlik duvarı ayarları değiştirilmez.

Web Admin menüsü:

| Sayfa | Durum |
|---|---|
| Dashboard | Gerçek değerler: sunucu durumu, sürüm, çalışma süresi, CPU, RAM, disk, PostgreSQL, saat eşitlemesi, kayıtlı bilgisayar / reader sayısı. Bağlı cihaz sayısı "—": cihazlar henüz sunucuya bağlanmıyor (ölçülmeyen değer uydurulmaz). |
| Bilgisayarlar | PC01–PC20 hazır kayıt (adres boş); ekle / düzenle / pasifleştir; 20 ile sınırlı değil. |
| Reader'lar | Reader01–Reader20 hazır kayıt (IP / port boş); IP, TCP port, bilgisayar, bağlantı yöntemi (ana makineye doğrudan Ethernet / saha bilgisayarı üzerinden / SIM router + VPN), açıklama. |
| Kullanıcılar, Log Kayıtları, Ayarlar | Çalışır (Kullanıcılar ve API anahtarları yalnızca yönetici). |
| Yarışlar, Canlı Veriler, Uzaktan Yönetim | **Pasif** ("Henüz yok"): bu revizyonda geliştirilmedi. |

Bağlantı durumu, saat eşitlemesi ve son bağlantı alanları cihazlar sunucuya bağlanana kadar "Bilinmiyor" / boş kalır.

### Envanter API'si (Windows kurulum sihirbazı için hazırlık)

- `GET /api/v1/inventory/snapshot`: bilgisayar ve reader envanterinin salt okunur görüntüsü (revizyon numarası, SHA-256 özeti, ETag; değişmediyse 304).
- Erişim: Web Admin oturumu ya da Ayarlar → API Anahtarları sayfasında oluşturulan `inventory:read` anahtarı (`Authorization: Bearer ybt_…`). Anahtar yalnızca oluşturulduğu anda bir kez gösterilir; sunucuda yalnızca özeti tutulur; iptal edilebilir.
- Windows YBT bu revizyonda sunucuya **bağlanmaz**; yerel cihaz envanteri ve çevrimdışı çalışma aynen sürer.

## 6. Kayıtlar

- `journalctl -u ybt-server -f` — canlı izleme (systemd journal).
- `/var/log/ybt-server/ybt-server-YYYYMMDD.log` — günlük dosyaları (UTC).
  - 30 günden eski dosyalar kendiliğinden silinir.
  - Her istek, hata (iz numarasıyla), başlangıç / durma ve veritabanı durum değişiklikleri buraya yazılır.
  - Parola hiçbir kayda yazılmaz.

## 7. Yapılandırma dosyaları

| Dosya | İçerik | İzin |
|---|---|---|
| `/etc/ybt-server/ybt-server.env` | `ASPNETCORE_URLS=http://127.0.0.1:5080`, `ConnectionStrings__Ybt=Host=localhost;Port=5432;Database=ybt;Username=ybt_app` | 600 root |
| `/etc/ybt-server/db-password` | yalnızca parola | 600 root |
| `/etc/systemd/system/ybt-server.service` | servis (sertleştirilmiş: yalnızca kendi günlük klasörüne yazar) | 644 root |

Güvenlik kuralları (programda zorunlu; kural dışında sunucu başlamaz ya da veritabanına bağlanmaz):

- Dinleme adresi yalnızca `127.0.0.1`, `::1` ya da `localhost` olabilir. `0.0.0.0`, `*`, `HTTP_PORTS` ve dış IP adresleri reddedilir.
- PostgreSQL ana makinesi yalnızca `localhost`, döngü IP'si ya da Unix soketi olabilir.
- Parola paketteki `appsettings.json` dosyasında ya da başka bir JSON ayar dosyasında bulunursa kullanılmaz.

## 8. Güncelleme (önceki sürüm kuruluysa)

Paketi bölüm 1–2'deki gibi `/tmp/ybt-server` altına açın, sonra:

```bash
sudo bash /tmp/ybt-server/YBT.Server/deploy/guncelle.sh
```

`guncelle.sh` sırasıyla:

1. Paketi, ASP.NET Core Runtime 10'u, mevcut kurulumu ve `/etc/ybt-server/ybt-server.env` ile `db-password` dosyalarının varlığını denetler. Bu iki dosya **okunmaz ve değiştirilmez**.
2. Veritabanı yedeği alır: `pg_dump` → `/var/backups/ybt-server/ybt-<zaman>.dump` (yalnızca root okur). **Yedek alınamazsa güncelleme yapılmaz**, mevcut sürüm çalışmaya devam eder.
3. Mevcut programı `/opt/ybt-server.onceki` olarak, servis dosyasını `/var/backups/ybt-server` altına saklar.
4. Yeni sürümü kurar, servisi başlatır; `/health/live` ve (önceden hazırsa) `/health/ready` yanıtını bekler.
5. Başarısızsa **otomatik geri döner**: önceki program ve servis dosyası geri yüklenir, servis yeniden başlatılır.

Veritabanı geri yüklenmez: yeni sürüm yalnızca tablo ekler, önceki sürüm onları kullanmaz.

Elle geri dönüş (yeni sürüm çalışıyor ama önceki sürüme dönmek istiyorsanız):

```bash
sudo bash /opt/ybt-server/deploy/geri-al.sh
```

Şimdiki sürüm silinmez, `/opt/ybt-server.geri-alinan-<zaman>` olarak saklanır.

Veritabanı yedeğini geri yükleme (yalnızca gerekirse ve bilerek; mevcut `ybt_` tablolarının üzerine yazar):

```bash
sudo -u postgres pg_restore --clean --if-exists -d ybt /var/backups/ybt-server/ybt-<zaman>.dump
```

## 9. Kaldırma (gerekirse)

```bash
sudo systemctl disable --now ybt-server
sudo rm /etc/systemd/system/ybt-server.service && sudo systemctl daemon-reload
```

Program (`/opt/ybt-server`), yapılandırma (`/etc/ybt-server`) ve kayıtlar (`/var/log/ybt-server`) elle silinebilir. Veritabanına dokunulmaz.

## Henüz yapılmayanlar

Aşağıdakiler bu aşamada yok; sonraki revizyonlarda kullanıcı onayıyla eklenecek:

- HTTPS / Nginx yayını (Web Admin yalnızca SSH tüneliyle açılır);
- YBT Agent ve cihazların sunucuya bağlanması (bağlantı durumu / saat eşitlemesi bu yüzden "Bilinmiyor");
- Windows kurulum sihirbazının sunucu envanterini kullanması;
- yarışlar sayfası, canlı chip aktarımı, çevrimdışı senkronizasyon;
- uzaktan yönetim / uzaktan masaüstü;
- SIM'li router bağlantısının kurulması (yalnızca bağlantı yöntemi olarak kaydedilir).
