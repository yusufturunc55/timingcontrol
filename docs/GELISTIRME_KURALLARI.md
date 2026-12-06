# YBT — Kalıcı Geliştirme ve Regresyon Kuralları

Bu belge Revizyon 29'da kullanıcı tarafından konulan kuralları kalıcı olarak saklar. **Bütün sonraki revizyonlarda geçerlidir.**
`CLAUDE.md` içindeki "Kesin kurallar" ile birlikte uygulanır.

## 1. Hata düzeltme kuralları (Revizyon 29, bölüm 14)

- Sorunun belirtisini değil **kök nedenini** düzelt.
- Yarışa özel geçici çözüm üretme.
- Yapılan düzeltmeyi bütün ilgili yarış formatlarına uygula.
- Önceki çalışan fonksiyonları koru.
- Her hata düzeltmesi için **regresyon testi** oluştur.
- Mevcut yarışların yeni düzeltmelerden yararlanmasını sağla (veri işleme motoru sürümü — `EventRuntime.ProcessingVersion`).
- Yeni EXE tesliminden önce ilgili bütün testleri çalıştır.
- Kullanıcıya doğrulanmamış başarı bilgisi verme.

## 2. Veri işleme kuralları

- Yarışa özel kod yazma. Dosya isimlerine bağımlı ayrıştırma yapma (dosya adı yalnızca içerikle doğrulanan ipucudur).
- Mesafeleri, kontrol noktalarını ve yarış tarihlerini sabit kodlama.
- Geçici yamalarla hataları gizleme. Başarısız kayıtları sessizce atlama (her satır: eklenen + mükerrer + atanamayan + okunmayan).
- Tanınmayan formatları yanlış yorumlayarak sonuç üretme. Yeni / bilinmeyen bir dosya formatı geldiğinde doğrulanmamış ayrıştırıcı yazıp çalıştırma; dosyayı raporla.
- Gerçek ham kayıtları ve manuel düzeltmeleri koru. Gerçekte bulunmayan geçişleri üretme.
- Orijinal yarış dosyalarını silme veya değiştirme. `C:\YBT` içerisindeki bağımsız yarış klasörü mimarisini koru.
- Eski program sonuçlarını otomatik olarak doğru kabul etme; farklılıkları gizleme, sonuçları zorla eşitleme.
- Gerçek yarış dosyaları yalnızca format doğrulama ve test amacıyla, yalnızca KOPYA üzerinde kullanılır; ad / göğüs no gibi bilgiler depoya ve belgelere konmaz.

## 3. Test ve teslim kuralları

- Erişilemeyen dosyalar için test yapılmış gibi rapor verme ("DENETLENMEDİ" yazılır).
- Önceki çalışan testleri kaldırma veya başarısız testleri gizleme.
- Kritik regresyon testleri başarısızsa sürümü başarılı ve kullanıma hazır olarak teslim etme.
- `derle.ps1` EXE üretmeden önce bütün testleri çalıştırır; test başarısızsa EXE üretilmez.
- Gerçek yarış regresyon testi (`Revizyon29GercekYarisTests`): `YBT_R29_REAL` (";" ile ayrılmış yarış klasörleri) tanımlı değilse
  `derle.ps1` `C:\YBT` altındaki eski program yarışlarını (kökte ya da `Import\Eski program` altında `EventData.txt`) otomatik bulur.
  Test her klasörü geçici bir kopyaya alır; özgün klasöre yazılmaz. Klasör yoksa test geçer ama çıktıda "DENETLENMEDİ" yazar.

## 4. Veri işleme motoru sürümü

- Okuyucularda / eşleştirme kurallarında mevcut yarışları etkileyen kalıcı bir düzeltme yapıldığında `EventRuntime.ProcessingVersion` artırılır.
- Yarış açılırken kayıtlı sürüm (`processing_version`) küçükse yarış **önce yedek alınarak** yeni kurallarla bir kez yeniden işlenir.
  Ham okumalar, elle düzeltmeler ve mevcut chip bağlantıları değişmez. Yeni oluşturulan yarışa güncel sürüm yazılır.
- Sonuçlar kesinleştirilmişse hiçbir şey değiştirilmez; düzeltmeler "onay bekliyor" olarak YBT Kontrol ekranında gösterilir ve yalnızca
  kullanıcı onayıyla uygulanır.
- Kullanıcıdan yarışı silip yeniden oluşturması istenmez.
