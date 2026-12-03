using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Veri → Dışa Aktar: önce biçim (Excel / PDF), sonra kapsam sorulur; kapsam ve aktarılacak sporcu sayısı dosya
/// oluşturulmadan önce gösterilir; dosya adı ve klasör kullanıcı tarafından seçilir.
/// </summary>
public static class ExportDialog
{
    public static async Task ShowAsync(MainWindow owner, MainViewModel vm, EventRuntime rt, IReadOnlyList<int> filteredIds)
    {
        var d = new FormDialog("Dışa Aktar — Sonuçlar", owner, 560, "Devam — dosya adı ve klasör seç…");
        var format = d.AddCombo("1) Dosya biçimi", [("Excel (.xlsx)", "xlsx"), ("PDF (.pdf)", "pdf")], "xlsx");
        var scope = d.AddCombo("2) Hangi sonuçlar aktarılsın?",
        [
            ("Tüm yarış sonuçları", ExportScope.All), ("Seçili yarış mesafesi", ExportScope.Distance), ("Seçili kategori", ExportScope.Category),
            ("Sadece finish yapan sporcular", ExportScope.Finishers), ($"Mevcut filtrelenmiş sonuç listesi (ana ekrandaki tablo, {filteredIds.Count:N0} satır)", ExportScope.Filtered),
        ], ExportScope.All);
        var races = rt.Engine.Races;
        var distance = FormDialog.NewCombo(races.Select(r => (r.Name, (object?)r.Id)), races.FirstOrDefault()?.Id);
        var categories = rt.Engine.Athletes.Select(a => a.AgeCategory).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.CurrentCulture).ToList();
        var category = FormDialog.NewCombo(categories.Select(c => (c, (object?)c)), categories.FirstOrDefault());
        d.AddRow(("Mesafe", distance), ("Kategori", category));
        var orientation = d.AddCombo("PDF sayfa yönü (A4)",
            [("Dikey — temel sütunlar", false), ("Yatay — çok sütunlu (kulüp, kategori sırası, ara geçişler)", true)], false);
        var summary = d.AddElement(new TextBlock
        {
            FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush("AccentBrush"),
        });
        string logoPath = vm.Settings.CompanyLogoPath ?? "";
        bool hasLogo = logoPath.Length > 0 && File.Exists(logoPath);
        var logoNote = d.AddNote(hasLogo
            ? "Şirket logosu: " + Path.GetFileName(logoPath)
            : "Şirket logosu seçilmemiş (Ayarlar → Genel → Şirket logosu). PDF logosuz oluşturulur.");
        d.AddNote("Süreler tam çözünürlükle yazılır. Gun Time ve Mat Time yan yana; start matı okuması olmayan finisherlarda Mat Time boş. Göğüs no ve chip ID metin olarak korunur." +
                  (rt.DataClass == DataClass.Sim ? " Bu yarış SİMÜLASYON verisidir; dosyada açıkça belirtilir." : ""));

        ExportRequest Request() => new((ExportScope)scope.SelectedValue!, distance.SelectedValue is int id ? id : 0, category.SelectedValue as string ?? "", filteredIds);
        List<int> selected = [];
        ExportRequest? selectedFor = null;
        int version = 0;
        // Kapsamdaki sporcular ARKA PLANDA seçilir (100.000 sporcuda bile pencere donmaz); yalnızca en son seçimin sonucu kullanılır.
        async void Update()
        {
            var req = Request();
            int v = ++version;
            distance.IsEnabled = req.Scope == ExportScope.Distance && races.Count > 0;
            category.IsEnabled = req.Scope == ExportScope.Category && categories.Count > 0;
            bool pdf = (string)format.SelectedValue! == "pdf";
            orientation.IsEnabled = pdf;
            logoNote.Visibility = pdf ? Visibility.Visible : Visibility.Collapsed;
            selectedFor = null;
            summary.Text = $"Kapsam: {ResultExporter.ScopeLabel(rt, req)}   ·   Aktarılacak sporcu sayısı hesaplanıyor…";
            try
            {
                var ids = await Task.Run(() => ResultExporter.SelectAthletes(rt, req));
                if (v != version) return;
                selected = ids;
                selectedFor = req;
                summary.Text = $"Kapsam: {ResultExporter.ScopeLabel(rt, req)}   ·   Aktarılacak sporcu: {selected.Count:N0}";
            }
            catch (Exception ex)
            {
                if (v != version) return;
                rt.LogError("Dışa aktarma: kapsamdaki sporcular seçilemedi", ex);
                summary.Text = "Sporcular seçilemedi: " + ex.Message;
            }
        }
        foreach (var c in new[] { format, scope, distance, category }) c.SelectionChanged += (_, _) => Update();
        Update();
        d.Validate = () =>
        {
            var req = Request();
            if (req.Scope == ExportScope.Distance && races.Count == 0) return "Yarışta mesafe tanımlı değil.";
            if (req.Scope == ExportScope.Category && categories.Count == 0) return "Sporcularda kategori bilgisi yok.";
            if (selectedFor is null || selectedFor != req) return "Aktarılacak sporcu sayısı hesaplanıyor; bir an bekleyip yeniden deneyin.";
            return selected.Count == 0 ? "Bu kapsamda aktarılacak sporcu yok." : null;
        };
        if (d.ShowDialog() != true) return;

        var request = Request();
        bool asPdf = (string)format.SelectedValue! == "pdf";
        bool landscape = orientation.SelectedValue is true;
        string scopeLabel = ResultExporter.ScopeLabel(rt, request);
        string cls = rt.DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK";
        Directory.CreateDirectory(vm.Paths.ExportDir);
        var save = new SaveFileDialog
        {
            Title = "Dışa aktarma dosyasının adı ve klasörü",
            Filter = asPdf ? "PDF (*.pdf)|*.pdf" : "Excel (*.xlsx)|*.xlsx",
            InitialDirectory = vm.Paths.ExportDir,
            FileName = $"{Safe(rt.Name)}_sonuclar_{cls}_{DateTime.Now:yyyyMMdd_HHmm}{(asPdf ? ".pdf" : ".xlsx")}",
            OverwritePrompt = true,
        };
        if (save.ShowDialog(owner) != true) return;
        string path = save.FileName;
        PdfImage? logo = asPdf && hasLogo ? TryLoadLogo(logoPath) : null;
        var ids = selected;

        bool existed = File.Exists(path);
        string kind = asPdf ? "PDF" : "Excel";
        int count;
        try
        {
            // Dosya ARKA PLANDA, önce geçici adla yazılır; yalnızca tamamlanınca seçilen ada taşınır (yarım dosya kalmaz).
            count = await OperationProgressWindow.RunAsync(owner, "Dışa Aktar — Timing Control Center",
                $"{kind} dosyası oluşturuluyor ({ids.Count:N0} sporcu)…\n{Path.GetFileName(path)}",
                (p, ct) => asPdf
                    ? ResultExporter.WritePdf(rt, path, ids, new PdfExportOptions(landscape, scopeLabel, logo, vm.Settings.CompanyName), p, ct)
                    : ResultExporter.WriteXlsx(rt, path, ids, p, ct));
        }
        catch (OperationCanceledException)
        {
            rt.LogInfo($"{kind} dışa aktarma kullanıcı tarafından iptal edildi: {path}");
            vm.SetStatus("Dışa aktarma iptal edildi; dosya oluşturulmadı.");
            FormDialog.Info(owner, "Dışa Aktar", "Dışa aktarma iptal edildi. Dosya oluşturulmadı" + (existed ? "; aynı adlı mevcut dosya değiştirilmedi." : "."));
            return;
        }
        catch (Exception ex)
        {
            rt.LogError($"{kind} dışa aktarma başarısız: {path}", ex);
            vm.SetStatus("Dışa aktarma başarısız: " + ex.Message);
            FormDialog.Error(owner, $"{kind} dosyası oluşturulamadı.\n\n{ex.Message}\n\nYarım dosya bırakılmadı" + (existed ? ", aynı adlı mevcut dosya değiştirilmedi" : "") +
                                    ". Ayrıntılar hata kayıtlarına yazıldı.");
            return;
        }
        vm.SetStatus($"{count:N0} sporcu dışa aktarıldı: {path}");
        FormDialog.Info(owner, "Dışa Aktar", $"Dosya oluşturuldu ({count:N0} sporcu, {ResultExporter.ScopeLabel(rt, request)}):\n{path}");
    }

    private static string Safe(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        string s = new string(name.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray()).Trim('_');
        return s.Length == 0 ? "yaris" : s.Length > 40 ? s[..40] : s;
    }

    /// <summary>PNG/JPG/BMP logoyu PDF için RGB + alfa verisine çevirir (en fazla 600 piksel genişlik). Okunamazsa null.</summary>
    public static PdfImage? TryLoadLogo(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            BitmapSource src = bmp;
            if (src.PixelWidth > 600)
            {
                double k = 600.0 / src.PixelWidth;
                src = new TransformedBitmap(src, new ScaleTransform(k, k));
            }
            var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            var px = new byte[w * h * 4];
            bgra.CopyPixels(px, w * 4, 0);
            var rgb = new byte[w * h * 3];
            var alpha = new byte[w * h];
            bool transparent = false;
            for (int i = 0; i < w * h; i++)
            {
                rgb[i * 3] = px[i * 4 + 2];
                rgb[i * 3 + 1] = px[i * 4 + 1];
                rgb[i * 3 + 2] = px[i * 4];
                alpha[i] = px[i * 4 + 3];
                if (alpha[i] != 255) transparent = true;
            }
            return new PdfImage(w, h, rgb, transparent ? alpha : null);
        }
        catch (Exception)
        {
            return null;
        }
    }
}

