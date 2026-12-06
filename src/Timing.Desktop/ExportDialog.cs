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
        var form = new ExportForm(owner, vm, rt, filteredIds);
        if (form.Dialog.ShowDialog() != true) return;

        var request = form.Request();
        bool asPdf = form.IsPdf;
        bool landscape = form.Landscape;
        bool hasLogo = form.HasLogo;
        string logoPath = form.LogoPath;
        var selected = form.Selected;
        string scopeLabel = ResultExporter.ScopeLabel(rt, request);
        string cls = rt.DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK";
        Directory.CreateDirectory(vm.ExportDir);
        var save = new SaveFileDialog
        {
            Title = "Dışa aktarma dosyasının adı ve klasörü",
            Filter = asPdf ? "PDF (*.pdf)|*.pdf" : "Excel (*.xlsx)|*.xlsx",
            InitialDirectory = vm.ExportDir,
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
            count = await OperationProgressWindow.RunAsync(owner, "Dışa Aktar — YBT",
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

/// <summary>
/// Revizyon 37: Dışa Aktar formu. Kök neden düzeltmesi: Mesafe ve Kategori kutuları eskiden yalnızca kapsam "Seçili yarış mesafesi" /
/// "Seçili kategori" iken etkindi (varsayılan "Tüm yarış sonuçları"nda ikisi de kilitliydi) ve kapsam tek seçimli olduğundan birlikte
/// kullanılamıyordu. Artık ikisi de HER ZAMAN etkin ve kapsam türünden bağımsız süzgeçtir:
/// <list type="bullet">
/// <item>Mesafe: "Tüm mesafeler" + yarışta tanımlı mesafeler.</item>
/// <item>Kategori: "Tüm kategoriler" + seçilen mesafedeki GERÇEK yaş kategorileri (<see cref="ResultExporter.CategoriesOf"/>); mesafe değişince
/// liste yenilenir, önceki seçim yeni listede varsa korunur. Cinsiyet ayrı alandır, kategori listesine karışmaz.</item>
/// <item>Kapsam metni ve aktarılacak sporcu sayısı her değişiklikte arka planda yeniden hesaplanır; dosya, sayılan sporcuların AYNISIYLA yazılır.</item>
/// <item>PDF sayfa yönü ve logo bilgisi yalnızca PDF seçiliyken görünür.</item>
/// </list>
/// </summary>
public sealed class ExportForm
{
    private readonly EventRuntime _rt;
    private readonly IReadOnlyList<int> _filteredIds;
    private readonly ComboBox _format, _scope, _distance, _category;
    private readonly FrameworkElement _orientationRow;
    private readonly ComboBox _orientation;
    private readonly TextBlock _summary, _logoNote;
    private ExportRequest? _selectedFor;
    private int _version;
    private bool _fillingCategories;
    private Task _pending = Task.CompletedTask;

    public FormDialog Dialog { get; }
    public string LogoPath { get; }
    public bool HasLogo { get; }
    public List<int> Selected { get; private set; } = [];
    public bool IsPdf => (string)_format.SelectedValue! == "pdf";
    public bool Landscape => _orientation.SelectedValue is true;

    public ExportForm(Window owner, MainViewModel vm, EventRuntime rt, IReadOnlyList<int> filteredIds)
    {
        _rt = rt;
        _filteredIds = filteredIds;
        var d = Dialog = new FormDialog("Dışa Aktar — Sonuçlar", owner, 560, "Devam — dosya adı ve klasör seç…");
        _format = d.AddCombo("1) Dosya biçimi", [("Excel (.xlsx)", "xlsx"), ("PDF (.pdf)", "pdf")], "xlsx");
        _scope = d.AddCombo("2) Hangi sonuçlar aktarılsın?",
        [
            ("Tüm sonuçlar", ExportScope.All), ("Sadece finish yapan sporcular", ExportScope.Finishers),
            ($"Mevcut filtrelenmiş sonuç listesi (ana ekrandaki tablo, {filteredIds.Count:N0} satır)", ExportScope.Filtered),
        ], ExportScope.All);
        var races = rt.Engine.Races.OrderBy(r => r.SortOrder).ToList();
        _distance = FormDialog.NewCombo([("Tüm mesafeler", (object?)0), .. races.Select(r => (r.Name, (object?)r.Id))], 0);
        _category = FormDialog.NewCombo([("Tüm kategoriler", (object?)"")], "");
        d.AddRow(("3) Mesafe", _distance), ("4) Kategori", _category));
        _orientation = FormDialog.NewCombo([("Dikey — temel sütunlar", (object?)false), ("Yatay — çok sütunlu (kulüp, kategori sırası, ara geçişler)", true)], false);
        _orientationRow = d.AddRow(("PDF sayfa yönü (A4)", _orientation));
        _summary = d.AddElement(new TextBlock
        {
            FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush("AccentBrush"),
        });
        LogoPath = vm.Settings.CompanyLogoPath ?? "";
        HasLogo = LogoPath.Length > 0 && File.Exists(LogoPath);
        _logoNote = d.AddNote(HasLogo
            ? "Şirket logosu: " + Path.GetFileName(LogoPath)
            : "Şirket logosu seçilmemiş (Ayarlar → Genel → Şirket logosu). PDF logosuz oluşturulur.");
        d.AddNote("Kategori = sporcunun yaş kategorisi alanı (cinsiyet ayrı alandır). Süreler tam çözünürlükle yazılır. Gun Time ve Mat Time yan yana; " +
                  "start matı okuması olmayan finisherlarda Mat Time boş. Göğüs no ve chip ID metin olarak korunur." +
                  (rt.DataClass == DataClass.Sim ? " Bu yarış SİMÜLASYON verisidir; dosyada açıkça belirtilir." : ""));

        FillCategories();
        _format.SelectionChanged += (_, _) => Update();
        _scope.SelectionChanged += (_, _) => Update();
        _distance.SelectionChanged += (_, _) =>
        {
            FillCategories();
            Update();
        };
        _category.SelectionChanged += (_, _) => { if (!_fillingCategories) Update(); };
        Update();
        d.Validate = () =>
        {
            var req = Request();
            if (_selectedFor is null || _selectedFor != req) return "Aktarılacak sporcu sayısı hesaplanıyor; bir an bekleyip yeniden deneyin.";
            return Selected.Count == 0 ? "Bu kapsamda aktarılacak sporcu yok." : null;
        };
    }

    public ExportRequest Request() =>
        new((ExportScope)_scope.SelectedValue!, _distance.SelectedValue is int id ? id : 0, _category.SelectedValue as string ?? "", _filteredIds);

    /// <summary>Seçilen mesafenin gerçek kategorileri; önceki seçim yeni listede varsa korunur, yoksa "Tüm kategoriler".</summary>
    private void FillCategories()
    {
        string previous = _category.SelectedValue as string ?? "";
        int raceId = _distance.SelectedValue is int id ? id : 0;
        var list = ResultExporter.CategoriesOf(_rt, raceId);
        _fillingCategories = true;
        try
        {
            _category.Items.Clear();
            _category.Items.Add(new KeyValuePair<string, object?>("Tüm kategoriler", ""));
            foreach (string c in list) _category.Items.Add(new KeyValuePair<string, object?>(c, c));
            string keep = list.FirstOrDefault(c => string.Equals(c, previous, StringComparison.OrdinalIgnoreCase)) ?? "";
            _category.SelectedValue = keep;
            if (_category.SelectedIndex < 0) _category.SelectedIndex = 0;
        }
        finally
        {
            _fillingCategories = false;
        }
    }

    /// <summary>Görünürlük, kapsam metni ve aktarılacak sporcu sayısı. Sporcular ARKA PLANDA seçilir; yalnızca en son seçimin sonucu kullanılır.</summary>
    private void Update()
    {
        var req = Request();
        int v = ++_version;
        bool pdf = IsPdf;
        _orientationRow.Visibility = pdf ? Visibility.Visible : Visibility.Collapsed;
        _logoNote.Visibility = pdf ? Visibility.Visible : Visibility.Collapsed;
        _selectedFor = null;
        string label = ResultExporter.ScopeLabel(_rt, req);
        _summary.Text = $"Kapsam: {label}   ·   Aktarılacak sporcu sayısı hesaplanıyor…";
        _pending = Run();

        async Task Run()
        {
            try
            {
                var ids = await Task.Run(() => ResultExporter.SelectAthletes(_rt, req));
                if (v != _version) return;
                Selected = ids;
                _selectedFor = req;
                _summary.Text = $"Kapsam: {label}   ·   Aktarılacak sporcu: {ids.Count:N0}";
            }
            catch (Exception ex)
            {
                if (v != _version) return;
                _rt.LogError("Dışa aktarma: kapsamdaki sporcular seçilemedi", ex);
                _summary.Text = "Sporcular seçilemedi: " + ex.Message;
            }
        }
    }

    // ===================================================================== tanılama

    internal async Task WaitForDiagnostics()
    {
        for (int i = 0; i < 200 && _selectedFor is null; i++)
        {
            await _pending;
            await Task.Delay(20);
        }
    }

    internal bool DistanceEnabledForDiagnostics => _distance.IsEnabled;
    internal bool CategoryEnabledForDiagnostics => _category.IsEnabled;
    internal bool OrientationVisibleForDiagnostics => _orientationRow.Visibility == Visibility.Visible;
    internal string SummaryForDiagnostics => _summary.Text;
    internal IReadOnlyList<string> CategoryItemsForDiagnostics => [.. _category.Items.Cast<KeyValuePair<string, object?>>().Select(k => k.Key)];
    internal IReadOnlyList<string> DistanceItemsForDiagnostics => [.. _distance.Items.Cast<KeyValuePair<string, object?>>().Select(k => k.Key)];
    internal string? ValidateForDiagnostics() => Dialog.Validate?.Invoke();
    internal void SetForDiagnostics(string? format = null, ExportScope? scope = null, int? raceId = null, string? category = null)
    {
        if (format is not null) _format.SelectedValue = format;
        if (scope is not null) _scope.SelectedValue = scope;
        if (raceId is not null) _distance.SelectedValue = raceId;
        if (category is not null) _category.SelectedValue = category;
    }
}

