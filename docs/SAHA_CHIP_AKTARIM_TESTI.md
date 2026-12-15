# Saha chip okuması → merkez → ana YBT: saha test adımları (Revizyon 92)

Bu adımlar GERÇEK donanımla kullanıcı tarafından uygulanır. Otomatik testler yalnızca sahte reader / sahte ya da Docker ybt-test sunucusuyla yapıldı; gerçek reader ve saha bilgisayarı ile doğrulama bu adımlarla yapılır.

Yer tutucular: `<sunucu-ip>` = Docker ybt-dev'in çalıştığı bilgisayarın reader / yerel ağdaki adresi, `<reader-ip>` = ara nokta reader'ının adresi.

## 0. Hazırlık (bir kez)

1. **Sunucu güncellemesi:** ybt-dev 0.15.1'e güncellenir (önce yedek alınır: `docker\YBT-Yedekle.ps1`, sonra `docker\YBT-Guncelle.ps1` — varsayılan ortam Geliştirme = ybt-dev). Eski sunucuda `/api/v1/device/reads` yoktur; Client okumaları "Bekliyor" olarak tutar, kaybetmez.
2. **Sunucuya yerel ağdan erişim:** ybt-dev yalnızca 127.0.0.1'de dinler. Saha bilgisayarının ulaşabilmesi için `docker\YBT-YerelAg.ps1 -Ac -Ip <sunucu-ip>` ile bu adreste yayın açılır (güvenlik duvarı kuralı yalnızca önerilir, otomatik eklenmez). Saha bilgisayarında tarayıcıdan `http://<sunucu-ip>:8088/health/ready` açılıp "ready" görülmelidir.
3. **Reader portu:** Web Admin → Envanter → Reader01 → "Ham chip veri portu" **10000** (ya da boş). 9999 IPICO kontrol (saat) portudur; artık kabul edilmez.
4. **Client kurulumu:** saha bilgisayarına yeni `YBT-Client-Setup` (0.15.1) kurulur.
5. **Sunucu adresi ve eşleştirme:** Client'ta Ctrl+Shift+K → sunucu adresi `http://<sunucu-ip>:8088`. Adres değiştiyse güvenlik kuralı gereği eski eşleştirme kullanılmaz: Web Admin'den o bilgisayar için yeni eşleştirme kodu alınıp "Cihazı Eşleştir" ile girilir.
6. **Yarış:** ana YBT'de yarış (ör. 10K, 4K ara nokta, 4K'ya saha bilgisayarı + Reader01 atanmış) "Yarışı Sunucuya Gönder" ile gönderilir; Web Admin'de yarış etkinleştirilir.

## 1. Bağlantı ve renkler

| Adım | Beklenen |
|---|---|
| Client açılır | "Merkezi sunucu: BAĞLI" (yeşil); yarış adı, 10K, 4K KONTROL NOKTASI |
| Reader kartı | "Chip veri bağlantısı var"; saat eşitse YEŞİL, değilse KIRMIZI + ZAMANI EŞİTLE |
| Reader kablosu çıkarılır | Kart SİYAH, birkaç saniye içinde; kablo takılınca kendiliğinden yeniden bağlanır |

## 2. Chip okuması (resmi start ÖNCESİ de)

1. Bir test chip'i 4K antenine okutulur.
2. Client: Okunan +1, kısa süre sonra Aktarılan +1, Bekleyen 0; tablo en üstte chip, reader saati (milisaniyeli), "Aktarıldı" (yeşil); "Son başarılı aktarım" saati güncellenir.
3. Ana YBT (aynı yarış açık): birkaç saniye içinde sporcunun 4K sütununa geçiş gelir (yenile düğmesi yok). Resmi start verilmemişse derece hesaplanmaz ama okuma saklanır.

## 3. Resmi start sonrası ara derece

1. Ana YBT'den 10K resmi startı verilir.
2. Chip 4K'da okutulur → ana sonuç ekranında 4K derecesi = reader saati − resmi Gun Start.
3. Aynı chip birkaç kez okutulur → mevcut motor kuralları geçerli (en kısa süre / tekrar süresi); ham okumalar silinmez.

## 4. Sunucu kesintisi

1. ybt-dev Nginx durdurulur (ya da saha bilgisayarının ağı kesilir).
2. Client: "Merkezi sunucuya ulaşılamıyor" (kırmızı), reader rengi değişmez, okumalar sürer; Bekleyen artar, satırlar "Bekliyor" (turuncu).
3. Bağlantı geri gelir → kullanıcı işlemi olmadan Bekleyen 0, satırlar "Aktarıldı"; ana YBT'de okumalar mükerrersiz görünür.

## 5. Yeniden başlatma

1. Bekleyen okuma varken saha bilgisayarı yeniden başlatılır.
2. Açılışta sayaçlar aynı; bağlantı gelince bekleyenler gider; tabloda okumalar korunur.

## 6. Yarışı Sıfırla / yeni deneme

1. Ana YBT'den "Yarışı Sıfırla" → yeni resmi start.
2. Client sayaçları yeni denemeyi gösterir (eski deneme okumaları silinmez); ana YBT eski deneme okumalarını yeni sonuca karıştırmaz.

## 7. Çoklu bilgisayar

Birden çok saha bilgisayarı / reader ile aynı adımlar; her Client yalnızca kendi görevini ve kendi okumalarını gösterir, ana YBT her okumayı kendi noktasına işler.

## Sorun olursa

- Client günlüğü: `C:\ProgramData\YBT\Agent\Logs` ("Merkeze aktarım" / "AKTARIM:" satırları — anahtar yazılmaz).
- Ana YBT günlüğü: `%LOCALAPPDATA%\YBT\kayitlar\tcc-YYYYMMDD.log` ("Saha okumaları" satırları).
- Kartta "VERİ PORTU HATALI (9999)" → adım 0.3.
