using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Timing.App;
using Timing.App.Processing;
using Timing.Protocol;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 29: YBT Kontrol ekranı — yarışın veri bütünlüğü (mesaj kutuları yerine). 12 sayaç, 18 işleme aşamasının durumu, "Detaylar" bölümünde
/// her bulgunun aşaması, kaynak dosyası ve örnekleri; son otomatik yeniden işlemenin raporu. Denetim arka planda çalışır ve YALNIZCA okur.
/// "Güvenli düzeltmeleri uygula" önce önizler, onayla (kesinleştirilmiş sonuçta ayrıca açık onayla) uygular; önce yedek alınır.
/// "Raporu dışa aktar" yarışın Export klasörüne metin rapor yazar.
/// </summary>
public sealed class ControlCenterWindow : OpsWindow
{
    internal const string Key = "control";

    private readonly TextBlock _summary = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _processing = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = Theme.Brush("MutedBrush") };
    private readonly WrapPanel _counters = new() { Margin = new Thickness(0, 10, 0, 4) };
    private readonly StackPanel _stages = new();
    private readonly DataGrid _findings = NewGrid();
    private readonly TextBox _detail = new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"),
        BorderThickness = new Thickness(1), Padding = new Thickness(6),
    };
    private readonly Button _recheck, _repair, _export, _compare;
    private IntegrityReport? _report;
    private bool _busy;

    public ControlCenterWindow(MainWindow main) : base(main, "YBT Kontrol", 1080, 760, TimeSpan.FromSeconds(2))
    {
        MinWidth = 760;
        _detail.Background = Theme.Brush("InputBrush");
        _detail.Foreground = Theme.Brush("TextBrush");
        _detail.BorderBrush = Theme.Brush("BorderBrush");
        _recheck = ToolbarButton("", "Yeniden Denetle", () => _ = RecheckAsync());
        _repair = ToolbarButton("", "Güvenli Düzeltmeleri Uygula…", () => _ = RepairAsync(), primary: true);
        _export = ToolbarButton("", "Raporu Dışa Aktar", ExportReport);
        _compare = ToolbarButton("", "Eski Program Sonuçlarıyla Karşılaştır", () => _ = CompareAsync());
        var toolbar = new WrapPanel();
        foreach (var b in new[] { _recheck, _repair, _export, _compare }) toolbar.Children.Add(b);

        _findings.Columns.Add(TextColumn("Aşama", nameof(FindingRow.Stage), 190));
        _findings.Columns.Add(StatusColumn("Durum", nameof(FindingRow.Level), nameof(FindingRow.Brush), nameof(FindingRow.Level), 120));
        _findings.Columns.Add(TextColumn("Bulgu", nameof(FindingRow.Title), double.NaN));
        _findings.Columns.Add(TextColumn("Kaynak", nameof(FindingRow.Source), 220));
        _findings.Columns.Add(TextColumn("Düzeltme", nameof(FindingRow.Fix), 110));
        _findings.SelectionChanged += (_, _) => ShowDetail(_findings.SelectedItem as FindingRow);

        var stageScroll = new ScrollViewer { Content = _stages, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var stageBox = new GroupBox { Header = "İşleme aşamaları", Content = stageScroll, Margin = new Thickness(0, 0, 10, 0), Padding = new Thickness(6) };
        var detailGrid = new Grid();
        detailGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        detailGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        detailGrid.Children.Add(_findings);
        _detail.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(_detail, 1);
        detailGrid.Children.Add(_detail);
        var detailBox = new GroupBox { Header = "Detaylar", Content = detailGrid, Padding = new Thickness(6) };

        var lower = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) });
        lower.ColumnDefinitions.Add(new ColumnDefinition());
        lower.Children.Add(stageBox);
        Grid.SetColumn(detailBox, 1);
        lower.Children.Add(detailBox);

        var top = new StackPanel();
        top.Children.Add(_summary);
        top.Children.Add(_processing);
        top.Children.Add(_counters);
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        body.Children.Add(top);
        Grid.SetRow(lower, 1);
        body.Children.Add(lower);
        SetLayout("", toolbar, body);
    }

    /// <summary>Tanılama / test: son denetim raporu.</summary>
    internal IntegrityReport? Report => _report;

    internal int FindingCount => _findings.Items.Count;

    /// <summary>Hazır denetim raporunu gösterir (yarış açılışında arka planda çalıştırılan denetim).</summary>
    internal void ShowReport(IntegrityReport report)
    {
        _report = report;
        Render();
    }

    protected override void OnBind(EventRuntime rt)
    {
        _report = null;
        Render();
        _ = RecheckAsync();
    }

    protected override void OnUnbind(EventRuntime rt)
    {
        _report = null;
        Render();
    }

    protected override void OnTick()
    {
        bool open = Rt is not null;
        _recheck.IsEnabled = open && !_busy;
        _repair.IsEnabled = open && !_busy && !Vm.Settings.ReadOnly && Rt?.DataClass == DataClass.Real;
        _export.IsEnabled = open && !_busy && _report is not null;
        _compare.IsEnabled = open && !_busy;
        StatusText.Foreground = Theme.Brush("MutedBrush");
        StatusText.Text = Rt is null ? "Yarış açık değil."
            : _busy ? "Denetleniyor… (yalnızca okunur; ana ekran ve reader okumaları çalışmaya devam eder)"
            : _report is null ? "Denetim bekleniyor."
            : $"Son denetim {_report.At:HH:mm:ss}. Denetim hiçbir veriyi değiştirmez.";
    }

    internal async Task RecheckAsync()
    {
        if (Rt is not { } rt || _busy) return;
        _busy = true;
        OnTick();
        try
        {
            var report = await Task.Run(() => RaceIntegrity.Run(rt));
            if (ReferenceEquals(rt, Rt)) ShowReport(report);
        }
        catch (Exception ex)
        {
            rt.LogError("YBT Kontrol: denetim tamamlanamadı", ex);
            _summary.Text = "Denetim tamamlanamadı: " + ex.Message;
            _summary.Foreground = Theme.Brush("RedBrush");
        }
        finally
        {
            _busy = false;
            OnTick();
        }
    }

    private void Render()
    {
        _counters.Children.Clear();
        _stages.Children.Clear();
        _findings.ItemsSource = null;
        _detail.Text = "";
        if (_report is not { } r)
        {
            _summary.Text = Rt is null ? "Yarış açık değil." : "Denetleniyor…";
            _summary.Foreground = Theme.Brush("TextBrush");
            _processing.Text = "";
            return;
        }
        (_summary.Text, _summary.Foreground) = r.Problems > 0
            ? ($"{r.Problems} çözülemeyen hata, {r.Warnings} uyarı." + (r.HasSafeFix ? " Güvenli şekilde düzeltilebilecek bulgular var." : ""), Theme.Brush("RedBrush"))
            : r.Warnings > 0
                ? ($"Çözülemeyen hata yok; {r.Warnings} uyarı.", Theme.Brush("AmberBrush"))
                : ("Sorun bulunmadı.", Theme.Brush("GreenBrush"));
        _processing.Text = r.Processing is { } p ? p.ToText() : "";
        foreach (var (label, value) in r.CounterRows()) _counters.Children.Add(CounterTile(label, value));
        for (int s = 1; s <= RaceIntegrity.Stages.Count; s++) _stages.Children.Add(StageRow(s, RaceIntegrity.StageName(s), r.StageLevel(s)));
        var rows = r.Findings.Select(f => new FindingRow(f)).ToList();
        _findings.ItemsSource = rows;
        if (rows.Count > 0) _findings.SelectedIndex = 0;
        else _detail.Text = "Detay yok: bütün aşamalar sorunsuz.";
    }

    private static Border CounterTile(string label, string value)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = value, FontSize = 17, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = Theme.Brush("MutedBrush"), TextWrapping = TextWrapping.Wrap });
        return new Border
        {
            Child = panel, Width = 150, MinHeight = 52, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(4),
            Background = Theme.Brush("PanelBrush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1),
        };
    }

    private static FrameworkElement StageRow(int stage, string name, IntegrityLevel level)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = LevelBrush(level), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(dot);
        row.Children.Add(new TextBlock { Text = $"{stage,2}. {name}", TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = IntegrityReport.LevelText(level) });
        return row;
    }

    internal static Brush LevelBrush(IntegrityLevel l) => l switch
    {
        IntegrityLevel.Problem => Theme.Brush("RedBrush"),
        IntegrityLevel.Warning => Theme.Brush("AmberBrush"),
        IntegrityLevel.Fixed => Theme.Brush("AccentBrush"),
        IntegrityLevel.Info => Theme.Brush("MutedBrush"),
        _ => Theme.Brush("GreenBrush"),
    };

    private void ShowDetail(FindingRow? row)
    {
        if (row is null) return;
        var f = row.Finding;
        var sb = new StringBuilder();
        sb.AppendLine($"[{IntegrityReport.LevelText(f.Level)}] {f.Title}");
        sb.AppendLine($"Aşama: {f.Stage}. {f.StageName}");
        if (f.Source.Length > 0) sb.AppendLine("Kaynak: " + f.Source);
        if (f.Detail.Length > 0) sb.AppendLine().AppendLine(f.Detail);
        if (f.Examples.Count > 0)
        {
            sb.AppendLine().AppendLine("Örnekler:");
            foreach (string e in f.Examples) sb.AppendLine("  " + e);
        }
        if (f.SafeFix) sb.AppendLine().AppendLine("Güvenli şekilde düzeltilebilir: \"Güvenli Düzeltmeleri Uygula\" önce önizler, onayınızla uygular (önce yedek alınır).");
        _detail.Text = sb.ToString();
    }

    private async Task RepairAsync()
    {
        if (Rt is not { } rt || _busy) return;
        var plan = await Task.Run(rt.PlanRepairs);
        if (plan.Count == 0)
        {
            FormDialog.Info(this, "YBT Kontrol", "Güvenli şekilde düzeltilebilecek bir şey bulunamadı; hiçbir şey değiştirilmedi.");
            return;
        }
        string final = rt.ResultsFinal
            ? "\n\nDİKKAT: Sonuçlar KESİNLEŞTİRİLMİŞ. Onaylarsanız sonuçlar yeni kurallarla yeniden hesaplanır (kesinleştirme işareti kalır)."
            : "";
        if (!FormDialog.Confirm(this, "Şu düzeltmeler yapılacak:\n\n• " + string.Join("\n• ", plan) +
                                      "\n\nÖnce yarışın yedeği alınır (Backup). Ham okumalar ve elle düzeltmeler silinmez / değiştirilmez; geçiş uydurulmaz." + final +
                                      "\n\nUygulansın mı?")) return;
        _busy = true;
        try
        {
            var report = await OperationProgressWindow.RunAsync(this, "Güvenli düzeltmeler uygulanıyor", rt.Name,
                (p, _) => rt.ReprocessIfNeeded(force: true, approveFinal: true, progress: p));
            rt.LogInfo("YBT Kontrol: güvenli düzeltmeler uygulandı. " + (report?.ToText().Replace(Environment.NewLine, " | ") ?? "değişiklik yok"));
            Vm.SetStatus(report is null ? "Uygulanacak düzeltme kalmadı." : $"Güvenli düzeltmeler uygulandı ({report.FixCount}). Yedek: {report.BackupPath}");
        }
        catch (Exception ex)
        {
            rt.LogError("YBT Kontrol: güvenli düzeltmeler uygulanamadı (ham okumalar değişmedi, yedek Backup klasöründe)", ex);
            FormDialog.Error(this, "Düzeltmeler uygulanamadı:\n" + ex.Message + "\n\nHam okumalar değişmedi; ayrıntı günlükte.");
        }
        finally
        {
            _busy = false;
        }
        await RecheckAsync();
    }

    private void ExportReport()
    {
        if (Rt is not { } rt || _report is not { } r) return;
        string dir = rt.RaceFolderPath is { } folder ? Path.Combine(folder, RaceFolder.ExportDir) : Vm.Paths.ExportDir;
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"YBT-Kontrol-Raporu-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        var sb = new StringBuilder(r.ToText());
        if (rt.Db.GetSetting(EventRuntime.ProcessingReportKey) is { Length: > 0 } last && r.Processing is null)
        {
            sb.AppendLine().AppendLine("SON YENİDEN İŞLEME").AppendLine(last);
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        rt.LogInfo("YBT Kontrol raporu yazıldı: " + path);
        Vm.SetStatus("Kontrol raporu yazıldı: " + path);
        FormDialog.Info(this, "YBT Kontrol", "Teknik rapor yazıldı:\n" + path);
    }

    private async Task CompareAsync()
    {
        if (Rt is not { } rt || _busy) return;
        _busy = true;
        try
        {
            var c = await Task.Run(rt.CompareWithLegacyFile);
            _findings.SelectedItem = null;
            _detail.Text = c is null
                ? "Eski programın sonuç listesi (QuickExport.csv) bu yarışta bulunamadı; karşılaştırma yapılmadı."
                : "ESKİ PROGRAM SONUÇLARI İLE KARŞILAŞTIRMA (eski sonuçlar doğru kabul edilmez; farklar gizlenmez, YBT değerleri değiştirilmez)\n\n" + c.ToText();
        }
        catch (Exception ex)
        {
            rt.LogError("YBT Kontrol: karşılaştırma yapılamadı", ex);
            _detail.Text = "Karşılaştırma yapılamadı: " + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    private sealed class FindingRow(IntegrityFinding f)
    {
        public IntegrityFinding Finding { get; } = f;
        public string Stage { get; } = $"{f.Stage}. {f.StageName}";
        public string Level { get; } = IntegrityReport.LevelText(f.Level);
        public Brush Brush { get; } = LevelBrush(f.Level);
        public string Title { get; } = f.Title;
        public string Source { get; } = f.Source;
        public string Fix { get; } = f.SafeFix ? "güvenli" : "—";
    }
}
