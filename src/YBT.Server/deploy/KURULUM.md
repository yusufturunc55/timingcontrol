# YBT.Server — Ubuntu kurulum talimatı (Revizyon 56)

YBT merkezi sunucusunun ilk aşaması. Sunucu **yalnızca bu makinede** (`127.0.0.1:5080`) dinler; dış ağa açılmaz.

Şu uç noktaları sunar:

- sağlık denetimi;
- veritabanı bağlantı denetimi;
- sürüm bilgisi;
- çalışma süresi;
- UTC saat.

**Değişmeyenler:**

- Windows YBT uygulaması, yerel SQLite yarış dosyaları ve ana makineye Ethernet ile bağlı reader'lar sunucudan **bağımsız** çalışır. Sunucu ya da internet kesilse de yarış zamanlaması durmaz.
- Kurulum Nginx'i, güvenlik duvarını (ufw) ve PostgreSQL ayarlarını **değiştirmez**.
- Veritabanında tablo **oluşturulmaz**.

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

Güncelleme için aynı adımları yeni paketle tekrarlayın. Mevcut `ybt-server.env` ve `db-password` dosyaları **değiştirilmez**.

## 3. Doğrulama (sunucuda)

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

- `/health/ready` → HTTP 200 ve `"state":"Connected"`. Yanıtta PostgreSQL sürümü, veritabanı (`ybt`) ve kullanıcı (`ybt_app`) da yazar.
- `ss` çıktısında **yalnızca** `127.0.0.1:5080` görünür. `0.0.0.0:5080` ya da `*:5080` OLMAMALI.
- `/api/v1/time` → `ntpSynchronized: true`. Değer `false` ya da `null` ise sunucunun sistem saati eşitli değil ya da doğrulanamadı. Denetlemek için: `timedatectl`.

Veritabanı hata verirse yanıttaki `message` alanına bakın:

- "Kimlik doğrulaması başarısız (SQLSTATE 28P01)": parola yanlış. Dosyayı düzeltin, sonra servisi yeniden başlatın:

  ```bash
  sudo nano /etc/ybt-server/db-password
  sudo systemctl restart ybt-server
  ```

- "PostgreSQL'e ulaşılamadı": PostgreSQL çalışmıyor ya da port farklı. `/etc/ybt-server/ybt-server.env` dosyasındaki `ConnectionStrings__Ybt` satırını denetleyin.

## 4. Windows'tan güvenli erişim (SSH tüneli — port açmadan)

Windows PowerShell'de:

```powershell
ssh -N -L 5080:127.0.0.1:5080 <kullanıcı>@<sunucu>
```

Tünel açıkken tarayıcıda `http://localhost:5080/health` adresi açılır. Tünel kapanınca erişim de kapanır. Sunucuda hiçbir port dışarıya açılmaz.

## 5. Kayıtlar

- `journalctl -u ybt-server -f` — canlı izleme (systemd journal).
- `/var/log/ybt-server/ybt-server-YYYYMMDD.log` — günlük dosyaları (UTC).
  - 30 günden eski dosyalar kendiliğinden silinir.
  - Her istek, hata (iz numarasıyla), başlangıç / durma ve veritabanı durum değişiklikleri buraya yazılır.
  - Parola hiçbir kayda yazılmaz.

## 6. Yapılandırma dosyaları

| Dosya | İçerik | İzin |
|---|---|---|
| `/etc/ybt-server/ybt-server.env` | `ASPNETCORE_URLS=http://127.0.0.1:5080`, `ConnectionStrings__Ybt=Host=localhost;Port=5432;Database=ybt;Username=ybt_app` | 600 root |
| `/etc/ybt-server/db-password` | yalnızca parola | 600 root |
| `/etc/systemd/system/ybt-server.service` | servis (sertleştirilmiş: yalnızca kendi günlük klasörüne yazar) | 644 root |

Güvenlik kuralları (programda zorunlu; kural dışında sunucu başlamaz ya da veritabanına bağlanmaz):

- Dinleme adresi yalnızca `127.0.0.1`, `::1` ya da `localhost` olabilir. `0.0.0.0`, `*`, `HTTP_PORTS` ve dış IP adresleri reddedilir.
- PostgreSQL ana makinesi yalnızca `localhost`, döngü IP'si ya da Unix soketi olabilir.
- Parola paketteki `appsettings.json` dosyasında ya da başka bir JSON ayar dosyasında bulunursa kullanılmaz.

## 7. Kaldırma (gerekirse)

```bash
sudo systemctl disable --now ybt-server
sudo rm /etc/systemd/system/ybt-server.service && sudo systemctl daemon-reload
```

Program (`/opt/ybt-server`), yapılandırma (`/etc/ybt-server`) ve kayıtlar (`/var/log/ybt-server`) elle silinebilir. Veritabanına dokunulmaz.

## Henüz yapılmayanlar

Aşağıdakiler bu aşamada yok; sonraki revizyonlarda kullanıcı onayıyla eklenecek:

- Web Admin paneli;
- kimlik doğrulama;
- HTTPS / Nginx yayını;
- 20 bilgisayar / 20 reader yönetimi;
- cihaz envanteri;
- YBT Agent;
- canlı chip aktarımı;
- çevrimdışı senkronizasyon;
- uzaktan yönetim;
- SIM'li router bağlantısı.
