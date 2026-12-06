using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>Ana pencerenin iletişim pencereleri (yarış, reader, sporcu, veri, raporlar, hakkında).</summary>
public partial class MainWindow
{
    // ================================================================== yarış
    /// <summary>Tag List ön inceleme özeti: toplam, yinelenen ve okunamayan satırlar; dosyanın korunduğu bilgisi.</summary>
    private void ShowTagListSummary(string path, TagListInspection r)
    {
        var d = new FormDialog(Loc.T("TagList.Title"), this, 560, Loc.T("Dlg.Ok"), showCancel: false);
        var grid = d.AddElement(KeyValueGrid(out var add));
        _ = grid;
        add(Loc.T("TagList.File")).Text = Path.GetFileName(path);
        add(Loc.T("TagList.Total")).Text = r.RecordCount.ToString("N0");
        add(Loc.T("TagList.Unique")).Text = r.UniqueCount.ToString("N0");
        var dup = add(Loc.T("TagList.Duplicates"));
        dup.Text = r.DuplicateLines.Count.ToString("N0");
        if (r.DuplicateLines.Count > 0) dup.Foreground = (Brush)FindResource("AmberBrush");
        var bad = add(Loc.T("TagList.Invalid"));
        bad.Text = r.InvalidLines.Count.ToString("N0");
        if (r.InvalidLines.Count > 0) bad.Foreground = (Brush)FindResource("RedBrush");
        add(Loc.T("TagList.Empty")).Text = r.EmptyLines.ToString("N0");
        add(Loc.T("TagList.Encoding")).Text = r.Encoding;
        add(Loc.T("TagList.Size")).Text = $"{r.SizeBytes:N0} " + (En ? "bytes" : "bayt");
        add("SHA-256").Text = r.Sha256;

        var issues = r.DuplicateLines.Take(10).Select(x => (x.LineNo, (En ? "duplicate: " : "yinelenen: ") + Short(x.Text)))
            .Concat(r.InvalidLines.Take(10).Select(x => (x.LineNo, x.Reason)))
            .OrderBy(x => x.LineNo).Select(x => new { Line = x.LineNo, Note = x.Item2 }).ToList();
        if (issues.Count > 0)
        {
            d.AddElement(new TextBlock { Text = Loc.T("TagList.Issues"), Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, 12, 0, 4) });
            var list = FormDialog.MakeGrid(issues, (En ? "LINE" : "SATIR", "Line", 70, true), (En ? "NOTE" : "AÇIKLAMA", "Note", double.NaN, false));
            list.MaxHeight = 180;
            d.AddElement(list);
        }
        d.AddNote(Loc.T("TagList.Note"));
        d.ShowDialog();

        static string Short(string s) => s.Length > 60 ? s[..60] + "…" : s;
    }

    /// <summary>
    /// Test modülü (Ctrl+Shift+T): örnek sporcular ve 20 sanal reader ile SİMÜLASYON yarışı oluşturur.
    /// Gerçek yarış oluşturma akışından ayrıdır; simülasyon dosyaları ayrı klasörde tutulur.
    /// </summary>
    private async void ShowSimulationTestModule()
    {
        var d = new FormDialog(Loc.T("Sim.Title"), this, 480, Loc.T("Sim.Create"));
        var name = d.AddText(Loc.T("New.Name"), En ? "Simulation test" : "Simülasyon testi");
        var size = d.AddCombo(Loc.T("New.SampleSize"), [("500", 500), ("2.000", 2000), ("24.000", 24000), ("100.000", 100000)], 2000);
        d.AddNote(Loc.T("Sim.Note"));
        d.Validate = () => name.Text.Trim().Length == 0 ? Loc.T("New.NameRequired") : null;
        if (d.ShowDialog() != true) return;
        await Guard(() => Vm.NewEventAsync(name.Text.Trim(), DataClass.Sim, (int)size.SelectedValue!));
    }

    // Revizyon 20-B: Yarış Aç penceresi YBT yarış dosyalarını ve eski program yarış klasörlerini birlikte listeler (MainWindow.Revision20.cs).
    private async void OpenEvent_Click(object sender, RoutedEventArgs e) => await ShowOpenEventAsync();

    private void Refresh_Click(object sender, RoutedEventArgs e) => Vm.RequestRefresh();

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        CaptureLayoutToSettings();
        var window = new SettingsWindow(Vm, this);
        window.ShowDialog();
        if (window.EventToOpen is { } path) await Guard(() => Vm.OpenEventAsync(path));
    }

    private void WebServices_Click(object sender, RoutedEventArgs e) =>
        FormDialog.Info(this, Loc.T("Menu.WebServices"), Loc.T("Web.Text"));

    // ================================================================== veri ve raporlar
    /// <summary>
    /// Veri menüsü. Üst menüdeki Veri butonunda açılır menü; sol navigasyonda aynı işlemler pencere olarak.
    /// Temel işlemler: İçe Aktar (sporcu kayıt listesi) ve Dışa Aktar (Excel / PDF).
    /// </summary>
    private List<(string Text, Func<Task>? Action)> DataMenuItems() =>
    [
        ("İçe Aktar — Sporcu Kayıt Listesi (Excel / CSV)…", () => { ShowAthleteImport(); return Task.CompletedTask; }),
        ("Dışa Aktar — Sonuçlar (Excel / PDF)…", ShowExportAsync),
        ("", null),
        ("Yarış Kurulumu / Kurulum Özeti…", () => { ShowSetupWizard(); return Task.CompletedTask; }),
        ("Tag List Yükle / Kontrol Et…", ShowTagListImportAsync),
        ("Geçiş Dosyası İçe Aktar — çevrimdışı Start / TP…", ShowPassImportAsync),
        ("Çevrimdışı Klasör İçe Aktar — FSLS dosyaları (Start / TP / Finish)…", ShowFslsFolderImportAsync),
        ("YBT Kontrol — veri bütünlüğü ve hata tespiti…", () => { ShowControlCenter(); return Task.CompletedTask; }),
        ("Saat Senkronizasyonu…",() => { new ClockSyncWindow(Rt!, this).ShowDialog(); return Task.CompletedTask; }),
        (Loc.T("Data.AddAthlete"), () => { ShowAthleteDialog(null); return Task.CompletedTask; }),
        (Loc.T("Data.AddPoint"), () => { AddCheckpoint(); return Task.CompletedTask; }),
        (Loc.T("Data.ExportRaw"), ExportRawAsync),
        (Rt?.ResultsFinal == true ? "Sonuç Kesinleştirmesini Kaldır…" : "Sonuçları Kesinleştir…", ToggleResultsFinalAsync),
        (Loc.T("Data.OpenFolder"), () =>
        {
            string dir = Rt?.RaceFolderPath ?? Vm.Paths.DataRoot;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            return Task.CompletedTask;
        }),
    ];

    private void Data_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedEvent()) return;
        if (sender is Button button)
        {
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var (text, action) in DataMenuItems())
            {
                if (action is null)
                {
                    menu.Items.Add(new Separator { Margin = new Thickness(4, 3, 4, 3), Background = (Brush)FindResource("BorderBrush") });
                    continue;
                }
                var item = new MenuItem { Header = text };
                if (menu.Items.Count < 2) item.FontWeight = FontWeights.SemiBold;
                item.Click += async (_, _) => await RunDataAction(action);
                menu.Items.Add(item);
            }
            LastDataMenu = menu;
            menu.IsOpen = true;
            return;
        }
        var d = new FormDialog(Loc.T("Data.Title"), this, 460, Loc.T("Dlg.Close"), showCancel: false);
        foreach (var (text, action) in DataMenuItems())
        {
            if (action is null)
            {
                d.AddElement(new Border { Height = 1, Background = (Brush)FindResource("BorderBrush"), Margin = new Thickness(0, 4, 0, 10) });
                continue;
            }
            var b = d.AddElement(new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(12, 8, 12, 8) });
            b.Click += async (_, _) =>
            {
                d.Close();
                await RunDataAction(action);
            };
        }
        d.ShowDialog();
    }

    /// <summary>Veri → İçe Aktar: sporcu kayıt listesi (sütun eşleştirme, önizleme, Tag List ile eşleştirme, onay).</summary>
    internal void ShowAthleteImport()
    {
        if (!NeedEvent()) return;
        var w = new AthleteImportWindow(this, Rt!, Vm.Settings.LoadStrict);
        if (w.ShowDialog() == true && w.Saved is { } s)
        {
            Vm.SetStatus($"Sporcu listesi kaydedildi: {s.Added:N0} yeni, {s.Updated:N0} güncellendi.");
        }
    }

    /// <summary>Veri → Dışa Aktar: biçim ve kapsam sorulur; "mevcut filtrelenmiş liste" ana ekrandaki tablonun görünümüdür.</summary>
    internal Task ShowExportAsync() =>
        NeedEvent() ? ExportDialog.ShowAsync(this, Vm, Rt!, [.. VisibleRows().Select(r => r.A.Id)]) : Task.CompletedTask;

    /// <summary>Tag List: onaylanmamış saklı dosya varsa onu, yoksa yeni dosyayı yükleyip veri kontrolü penceresini açar.</summary>
    internal async Task ShowTagListImportAsync()
    {
        if (!NeedEvent()) return;
        var rt = Rt!;
        var pending = rt.Db.GetTagListFiles().LastOrDefault(f => !rt.IsTagListApproved(f.Id));
        TagListFile file;
        if (pending is not null && FormDialog.Confirm(this, $"\"{pending.FileName}\" Tag List dosyası yarışa yüklenmiş ama henüz onaylanmamış.\nBu dosyanın veri kontrolünü açmak ister misiniz?\n\n(Hayır derseniz yeni bir Tag List dosyası seçersiniz.)"))
        {
            file = pending;
        }
        else
        {
            var open = new OpenFileDialog { Title = Loc.T("New.TagList"), Filter = "Tag List (*.txt;*.csv;*.xlsx)|*.txt;*.csv;*.xlsx|" + Loc.T("New.TagListFilter") };
            if (open.ShowDialog(this) != true) return;
            (file, _) = await WithBusyCursor(() => Task.Run(() => rt.AttachTagList(open.FileName)));
        }
        OpenTagListWindow(rt, file);
    }

    /// <summary>Arka plan işi sürerken yalnızca ana pencerede bekleme imleci (arayüz iş parçacığı beklemez).</summary>
    private async Task<T> WithBusyCursor<T>(Func<Task<T>> work)
    {
        var previous = Cursor;
        Cursor = Cursors.Wait;
        try
        {
            return await work();
        }
        finally
        {
            Cursor = previous;
        }
    }

    private void OpenTagListWindow(EventRuntime rt, TagListFile file)
    {
        // Dosya pencerenin içinde arka planda okunur ve kontrol edilir; pencere açılırken arayüz beklemez.
        var w = new TagListImportWindow(this, rt, file);
        if (w.ShowDialog() == true && w.Result is { } r) Vm.SetStatus($"Tag List onaylandı: {r.Created:N0} göğüs numarası koşu listesine \"Kayıtsız\" olarak eklendi.");
    }

    private void ShowReports()
    {
        if (!NeedEvent()) return;
        var d = new FormDialog(Loc.T("Nav.Reports"), this, 480, Loc.T("Dlg.Close"), showCancel: false);
        void Add(string text, Func<Task> action)
        {
            var b = d.AddElement(new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(12, 8, 12, 8) });
            b.Click += async (_, _) => await RunDataAction(action);
        }
        Add(En ? "Results — Excel / PDF (choose scope)…" : "Sonuçlar — Excel / PDF (kapsam seçerek)…", ShowExportAsync);
        Add(En ? "Result list — all distances (Excel)" : "Sonuç listesi — tüm mesafeler (Excel)", () => ExportRowsAsync(AllRowsByResult(), "sonuclar", excel: true));
        Add(En ? "Result list — all distances (CSV)" : "Sonuç listesi — tüm mesafeler (CSV)", () => ExportRowsAsync(AllRowsByResult(), "sonuclar", excel: false));
        Add(En ? "Current table view (Excel)" : "Ekrandaki tablo görünümü (Excel)", () => ExportRowsAsync(VisibleRows(), "gorunum", excel: true));
        Add(En ? "Checked / selected athletes (Excel)" : "İşaretli / seçili sporcular (Excel)", () => ExportRowsAsync(TargetRows(), "secilenler", excel: true));
        Add(En ? "Raw chip reads (CSV)" : "Ham chip okumaları (CSV)", ExportRawAsync);
        d.AddNote(En
            ? "Award lists and certificates are not built yet. All exports contain full-resolution times and the REAL / SIMULATION class."
            : "Ödül listeleri ve sertifikalar henüz geliştirilmedi. Tüm dışa aktarımlar tam çözünürlüklü süreleri ve GERÇEK / SİMÜLASYON sınıfını içerir.");
        d.ShowDialog();
    }

    /// <summary>Tüm sporcular: mesafe sırası, sonra genel sıra, sonra göğüs numarası.</summary>
    private List<AthleteRow> AllRowsByResult()
    {
        var order = Rt?.Engine.Races.ToDictionary(r => r.Id, r => r.SortOrder) ?? [];
        return [.. Vm.Rows
            .OrderBy(r => order.GetValueOrDefault(r.A.RaceId, int.MaxValue))
            .ThenBy(r => r.R.OverallRank ?? int.MaxValue)
            .ThenBy(r => long.TryParse(r.Bib, out long b) ? b : long.MaxValue)
            .ThenBy(r => r.Bib, StringComparer.Ordinal)];
    }

    private async Task ExportRowsAsync(IReadOnlyList<AthleteRow> rows, string baseName, bool excel)
    {
        var rt = Rt!;
        if (rows.Count == 0)
        {
            FormDialog.Info(this, Loc.T("Table.Export"), En ? "No rows to export." : "Dışa aktarılacak satır yok.");
            return;
        }
        Directory.CreateDirectory(Vm.ExportDir);
        string cls = rt.DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK";
        var save = new SaveFileDialog
        {
            Filter = excel ? "Excel (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv" : "CSV (*.csv)|*.csv|Excel (*.xlsx)|*.xlsx",
            InitialDirectory = Vm.ExportDir,
            FileName = $"{baseName}_{cls}_{DateTime.Now:yyyyMMdd_HHmmss}{(excel ? ".xlsx" : ".csv")}",
        };
        if (save.ShowDialog(this) != true) return;
        var ids = rows.Select(r => r.A.Id).ToList();
        int count = await WithBusyCursor(() => Task.Run(() => rt.ExportAthletes(save.FileName, ids)));
        Vm.SetStatus(Loc.F("Data.Exported", count, save.FileName));
    }

    private async Task ExportRawAsync()
    {
        var rt = Rt!;
        Directory.CreateDirectory(Vm.ExportDir);
        string cls = rt.DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK";
        var save = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv", InitialDirectory = Vm.ExportDir, FileName = $"ham_okumalar_{cls}_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
        };
        if (save.ShowDialog(this) != true) return;
        long count = await WithBusyCursor(() => Task.Run(() => rt.ExportRawCsv(save.FileName)));
        Vm.SetStatus(Loc.F("Data.Exported", count, save.FileName));
    }

    private async Task ImportAthletesAsync()
    {
        var rt = Rt!;
        var open = new OpenFileDialog { Filter = "CSV (*.csv;*.txt)|*.csv;*.txt|*.*|*.*" };
        if (open.ShowDialog(this) != true) return;
        bool strict = Vm.Settings.LoadStrict;
        var (result, counts) = await Task.Run(() =>
        {
            using var reader = new StreamReader(open.FileName, detectEncodingFromByteOrderMarks: true);
            var parsed = Csv.ImportAthletes(reader, strict);
            return (parsed, parsed.Athletes.Count > 0 ? rt.ImportAthletes(parsed.Athletes) : (0, 0));
        });
        string message = Loc.F("Data.Imported", counts.Item1, counts.Item2, result.Warnings.Count);
        if (result.Warnings.Count > 0) message += "\n\n" + string.Join("\n", result.Warnings.Take(12)) + (result.Warnings.Count > 12 ? "\n…" : "");
        FormDialog.Info(this, Loc.T("Data.Title"), message);
        Vm.SetStatus(Loc.F("Data.Imported", counts.Item1, counts.Item2, result.Warnings.Count));
    }

    private void AddCheckpoint()
    {
        var rt = Rt!;
        var d = new FormDialog(Loc.T("Point.Title"), this);
        var name = d.AddText(Loc.T("Point.Name"), "");
        var dist = d.AddText(Loc.T("Point.Distance"), "10000");
        d.Validate = () =>
        {
            if (!int.TryParse(dist.Text, out int m) || m <= 0) return Loc.T("Point.Distance");
            rt.SavePoint(new TimingPoint(0, name.Text, PointKind.Checkpoint, 10 + m / 1000, m));
            return null;
        };
        d.ShowDialog();
    }

    // ================================================================== manuel zaman / start
    /// <summary>
    /// Revizyon 34: Manuel Zaman menüsü iki seçenek sunar — Manuel Derece Girişi (sporcunun kendi parkuru satır satır) ve Toplu Derece
    /// Hesaplama (eksik ara geçişlerin ödül korumalı tahmini). Eski tek noktalı manuel zaman penceresi yerine Manuel Derece Girişi açılır.
    /// </summary>
    private void ManualTimes_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedEvent()) return;
        string bib = AthleteGrid.SelectedItem is AthleteRow row ? row.Bib : "";
        var menu = new ContextMenu { PlacementTarget = sender as UIElement, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var entry = new MenuItem { Header = "Manuel Derece Girişi" + (bib.Length > 0 ? $" (#{bib})" : "") };
        entry.Click += (_, _) => ShowManualTime(bib);
        var batch = new MenuItem { Header = "Toplu Derece Hesaplama" };
        batch.Click += (_, _) => OpsWindows.ShowBatchEstimate(this);
        menu.Items.Add(entry);
        menu.Items.Add(batch);
        menu.IsOpen = true;
    }

    /// <summary>Revizyon 34: Manuel Derece Girişi penceresini (varsa göğüs no ile) açar.</summary>
    private void ShowManualTime(string presetBib) => OpsWindows.ShowManualEntry(this, presetBib);

    private void ManualStart_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedEvent()) return;
        ShowManualStart(Vm.SelectedRace is { IsRace: true } sel ? sel.Id : 0);
    }

    private void ShowManualStart(int preselectRaceId)
    {
        var rt = Rt!;
        var races = rt.Engine.Races;
        var d = new FormDialog(Loc.T("Start.Title"), this, 460);
        var items = new List<(string, object?)> { (Loc.T("Start.AllWaiting"), 0) };
        items.AddRange(races.Select(r => (r.GunTime is null ? r.Name : $"{r.Name}  ({TimeFormat.Clock(r.GunTime)})", (object?)r.Id)));
        // Revizyon 21: yarış grubunun kendi startı (değer = -grup no). Grubun startı yoksa sporcular mesafelerinin startını kullanır.
        var groups = rt.Groups;
        items.AddRange(groups.Select(g => ((En ? "Group: " : "Grup: ") + (g.GunTime is null ? g.Name : $"{g.Name}  ({TimeFormat.Clock(g.GunTime)})"), (object?)(-g.Id))));
        var race = d.AddCombo(Loc.T("Start.Race"), items, preselectRaceId);
        var time = d.AddText(Loc.T("Start.Time"), TimeFormat.Clock(rt.Now));
        var clear = d.AddCheck(Loc.T("Start.Clear"), false);
        d.AddNote(Loc.T("Start.Note"));
        d.Validate = () =>
        {
            DateTime? gun = null;
            if (clear.IsChecked != true)
            {
                if (!TimeFormat.TryParseClock(time.Text, EventDay, out var t)) return Loc.T("Time.Invalid");
                gun = t;
            }
            int id = (int)race.SelectedValue!;
            if (id < 0 && groups.FirstOrDefault(g => g.Id == -id) is { } group)
            {
                string q = gun is DateTime gg
                    ? (En ? $"Set gun time {TimeFormat.Clock(gg)} for race group {group.Name}?" : $"{group.Name} yarış grubu için start saati {TimeFormat.Clock(gg)} olarak verilsin mi?")
                    : (En ? $"Clear the start of race group {group.Name}? Its athletes will use their distance start." : $"{group.Name} yarış grubunun startı kaldırılsın mı? Gruptaki sporcular mesafelerinin startını kullanır.");
                if (group.GunTime is not null && gun is not null) q += "\n\n" + (En ? "Warning: a start already exists and will be overwritten." : "Dikkat: daha önce verilmiş start'ın üzerine yazılacak.");
                if (!FormDialog.Confirm(d, q)) return En ? "Cancelled." : "Vazgeçildi.";
                rt.SetGroupGun(group.Id, gun, "Manuel Start penceresi");
                return null;
            }
            var targets = id == 0 ? races.Where(r => r.GunTime is null && gun is not null).ToList() : races.Where(r => r.Id == id).ToList();
            if (targets.Count == 0) return En ? "No distance to start." : "Start verilecek mesafe yok.";
            // Kritik işlem: tüm hedefler ve saat tek onayda gösterilir.
            string names = string.Join(", ", targets.Select(r => r.Name));
            string question = gun is DateTime g
                ? (En ? $"Set gun time {TimeFormat.Clock(g)} for: {names}?" : $"{names} için start saati {TimeFormat.Clock(g)} olarak verilsin mi?")
                : (En ? $"Clear the start of: {names}? Results of these distances will be removed until a new start is given." : $"{names} için start kaldırılsın mı? Yeni start verilene kadar bu mesafelerin sonuçları kalkar.");
            if (targets.Any(r => r.GunTime is not null && gun is not null))
            {
                question += "\n\n" + (En ? "Warning: a start already exists and will be overwritten." : "Dikkat: daha önce verilmiş start'ın üzerine yazılacak.");
            }
            if (!FormDialog.Confirm(d, question)) return En ? "Cancelled." : "Vazgeçildi.";
            foreach (var r in targets) rt.SetGun(r.Id, gun, "Manuel Start penceresi");
            return null;
        };
        d.ShowDialog();
    }

    private void UnknownTags_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedEvent()) return;
        var rt = Rt!;
        var d = new FormDialog(Loc.T("Unknown.Title"), this, 680, Loc.T("Dlg.Close"), showCancel: false);
        var rows = rt.Engine.GetUnknownTags().Select(u => new
        {
            u.TagId, First = TimeFormat.ShowDateClock(u.First), Last = TimeFormat.ShowDateClock(u.Last), u.Count, Point = Vm.PointName(u.LastPointId),
        }).ToList();
        d.AddElement(new TextBlock { Text = Loc.T("Unknown.Hint"), Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        d.AddElement(FormDialog.MakeGrid(rows,
            (Loc.T("Col.Chip"), "TagId", 130, true), (Loc.T("Unknown.First"), "First", 175, true), (Loc.T("Unknown.Last"), "Last", 175, true),
            (Loc.T("Unknown.Count"), "Count", 70, true), (Loc.T("Unknown.Point"), "Point", double.NaN, false)));
        d.ShowDialog();
    }

    // ================================================================== reader'lar
    private void AddReader_Click(object sender, RoutedEventArgs e)
    {
        if (NeedEvent()) EditReader(null);
    }

    /// <summary>Ayarlar penceresinden reader düzenleme.</summary>
    internal void EditReaderFromSettings(ReaderRuntime reader, Window owner)
    {
        if (reader.State != ConnectionState.Disconnected)
        {
            FormDialog.Error(owner, Loc.T("Reader.BusyEdit"));
            return;
        }
        EditReader(reader, owner);
    }

    /// <param name="presetComputer">Revizyon 41 (kurulum sihirbazı "Reader Ekle"): yeni reader'ın bağlanacağı bilgisayar adı / IP'si ve önerilen nokta.</param>
    /// <returns>Reader kaydedildiyse true.</returns>
    internal bool EditReader(ReaderRuntime? existing, Window? owner = null, (string Name, string Ip, int PointId)? presetComputer = null)
    {
        var rt = Rt!;
        bool sim = rt.DataClass == DataClass.Sim;
        var points = rt.Engine.Points;
        var d = new FormDialog(Loc.T("Reader.Title"), owner ?? this, 560, Loc.T("Dlg.Save"));
        var name = d.AddText(Loc.T("Reader.Name"), existing?.Config.Name ?? $"Reader {rt.Readers.Count + 1}");
        var host = new TextBox { Text = sim ? "simülatör" : existing?.Config.Host ?? Vm.Settings.Host, IsEnabled = !sim };
        var port = new TextBox { Text = sim ? "—" : (existing?.Config.Port ?? Vm.Settings.Port).ToString(CultureInfo.InvariantCulture), IsEnabled = !sim };
        d.AddRow((Loc.T("Reader.Host"), host), (Loc.T("Reader.Port"), port));
        // Revizyon 02: bağlı bilgisayar, kontrol noktası (kilometre) ve atanan yarış. Bilgisayar bilgileri yalnızca kayıt amaçlıdır;
        // Timing Agent henüz olmadığı için bu bilgisayara bağlanılmaz ve durumu doğrulanmaz.
        var pcName = new TextBox { Text = existing?.Config.ComputerName ?? presetComputer?.Name ?? "" };
        var pcIp = new TextBox { Text = existing?.Config.ComputerIp ?? presetComputer?.Ip ?? "", FontFamily = new FontFamily("Consolas") };
        var pcRow = d.AddRow((En ? "Connected computer name" : "Bağlı bilgisayar adı", pcName), (En ? "Computer IP" : "Bilgisayar IP", pcIp));
        // Revizyon 15-B / 31: ana Finish her zaman ana bilgisayardır; ana Finish reader'ı için bilgisayar sorulmaz. Diğer Finish ölçüm
        // noktalarının reader'ı saha bilgisayarına bağlı olabilir (bilgisayar adı / IP sorulur).
        var mainMachine = d.AddNote(En
            ? "COMPUTER: Main PC (locked) — the Finish reader is a physical reader connected to this main computer over Ethernet; no computer selection is needed."
            : "BİLGİSAYAR: Ana Makine (kilitli) — Finish reader'ı bu ana bilgisayara Ethernet ile bağlı fiziksel reader'dır; bilgisayar seçimi gerekmez. " +
              "Reader IP adresi, port ve bağlantı ayarları yukarıdan değiştirilebilir.");
        int mainFinishId = rt.MainFinish?.Id ?? 0;
        var point = d.AddCombo((En ? "Kilometre / checkpoint" : "Kilometre / kontrol noktası"), points.Select(p => (p.Id == mainFinishId ? p.Name + (En ? " · Main PC" : " · Ana Makine") : rt.PointLabel(p), (object?)p.Id)),
            existing?.Config.PointId ?? (presetComputer is { PointId: > 0 } pc ? pc.PointId : mainFinishId > 0 ? mainFinishId : null));
        bool FinishSelected() => point.SelectedValue is int sel && sel == mainFinishId;   // Revizyon 31: yalnızca ana Finish ana makinedir
        void SyncComputer()
        {
            bool finish = FinishSelected();
            pcRow.Visibility = finish ? Visibility.Collapsed : Visibility.Visible;
            mainMachine.Visibility = finish ? Visibility.Visible : Visibility.Collapsed;
        }
        point.SelectionChanged += (_, _) => SyncComputer();
        SyncComputer();
        var race = d.AddCombo(En ? "Assigned race / distance" : "Atanan yarış / mesafe",
            new[] { (En ? "All distances" : "Tüm mesafeler", (object?)0) }.Concat(rt.Engine.Races.Select(r => (r.Name, (object?)r.Id))),
            existing?.Config.RaceId ?? 0);
        var deviceId = new TextBox { Text = existing?.Config.DeviceId ?? "" };
        var stream = FormDialog.NewCombo(
            [(En ? "Raw data (port 10000 per manual)" : "Ham veri (belgeye göre port 10000)", 0), (En ? "First / Last Seen (port 10200 per manual)" : "First / Last Seen (belgeye göre port 10200)", 1)],
            existing?.Config.StreamKind ?? 0);
        stream.IsEnabled = !sim;
        d.AddRow((En ? "Device ID / description" : "Cihaz kimliği / açıklama", deviceId), (En ? "Stream type" : "Akış türü", stream));
        var timeout = new TextBox { Text = (existing?.Config.ConnectTimeoutSeconds ?? Vm.Settings.ConnectTimeoutSeconds).ToString(CultureInfo.InvariantCulture), IsEnabled = !sim };
        var reconnect = new CheckBox { IsChecked = existing?.Config.AutoReconnect ?? Vm.Settings.AutoReconnect, Content = En ? "Auto reconnect" : "Otomatik yeniden bağlan", Margin = new Thickness(0, 6, 0, 0) };
        d.AddRow((En ? "Connection timeout (s)" : "Bağlantı zaman aşımı (sn)", timeout), (" ", reconnect));
        // Akış türü değişince, port hâlâ öteki akışın belgelenen varsayılanıysa öner.
        stream.SelectionChanged += (_, _) =>
        {
            if (stream.SelectedValue is int kind && port.Text.Trim() is "10000" or "10200") port.Text = kind == 1 ? "10200" : "10000";
        };
        if (!sim)
        {
            var result = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            Button? test = null;
            test = d.AddExtraButton(En ? "Connection test" : "Bağlantı testi", async () =>
            {
                if (!int.TryParse(port.Text.Trim(), out int tp) || tp is < 1 or > 65535 || Uri.CheckHostName(host.Text.Trim()) == UriHostNameType.Unknown)
                {
                    result.Foreground = (Brush)FindResource("RedBrush");
                    result.Text = En ? "Enter a valid IP address and port first." : "Önce geçerli bir IP adresi ve port girin.";
                    return;
                }
                test!.IsEnabled = false;
                result.Foreground = (Brush)FindResource("MutedBrush");
                result.Text = En ? "testing…" : "deneniyor…";
                int seconds = int.TryParse(timeout.Text.Trim(), out int ts) ? Math.Clamp(ts, 1, 60) : 5;
                var (ok, message) = await EventRuntime.TestConnectionAsync(host.Text.Trim(), tp, TimeSpan.FromSeconds(seconds));
                result.Foreground = (Brush)FindResource(ok ? "GreenBrush" : "RedBrush");
                result.Text = message;
                test.IsEnabled = true;
            });
            d.AddElement(result);
        }
        d.AddNote(Loc.T(sim ? "Reader.SimNote" : "Reader.Note"));
        d.Validate = () =>
        {
            int p = 0;
            if (!sim && !int.TryParse(port.Text.Trim(), out p)) return Loc.T("Reader.Port") + " ?";
            int timeoutSeconds = 5;
            if (!sim && (!int.TryParse(timeout.Text.Trim(), out timeoutSeconds) || timeoutSeconds is < 1 or > 60))
            {
                return En ? "Timeout must be 1–60 seconds." : "Zaman aşımı 1–60 saniye olmalı.";
            }
            bool finish = FinishSelected();
            // Ana Finish reader'ı ana makineye bağlıdır: saha bilgisayarı bilgisi tutulmaz.
            string ip = finish ? "" : pcIp.Text.Trim();
            if (ip.Length > 0 && !System.Net.IPAddress.TryParse(ip, out _))
            {
                return En ? "Enter a valid computer IP address or leave it empty." : "Geçerli bir bilgisayar IP adresi girin ya da boş bırakın.";
            }
            if (finish) pcName.Text = "";
            if (point.SelectedValue is not int pointId) return Loc.T("Reader.Point") + " ?";
            rt.SaveReader(new ReaderConfig(existing?.Config.Id ?? 0, name.Text, host.Text, p, pointId, existing?.Config.Enabled ?? true,
                deviceId.Text.Trim(), stream.SelectedValue is int k ? k : 0, reconnect.IsChecked == true, timeoutSeconds,
                pcName.Text.Trim(), ip, race.SelectedValue is int raceId ? raceId : 0));
            if (!sim)
            {
                Vm.Settings.Host = host.Text.Trim();
                Vm.Settings.Port = p;
                Vm.SaveSettings();
            }
            return null;
        };
        return d.ShowDialog() == true;
    }

    private void ReaderAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ReaderRow { Runtime: { } reader }) _ = ToggleReaderAsync(reader);
    }

    internal async Task ToggleReaderAsync(ReaderRuntime reader, Window? owner = null)
    {
        if (Rt is not { } rt) return;
        owner ??= this;
        if (reader.State == ConnectionState.Disconnected)
        {
            try
            {
                rt.Connect(reader.Config.Id);
            }
            catch (Exception ex)
            {
                FormDialog.Error(owner, ex.Message);
            }
            return;
        }
        if (rt.DataClass == DataClass.Real && !FormDialog.Confirm(owner, Loc.F("Reader.DisconnectConfirm", reader.Config.Name))) return;
        await Guard(() => rt.DisconnectAsync(reader.Config.Id));
    }

    /// <summary>Sağ paneldeki reader'a tıklanınca cihaz detay ekranı açılır (bağlan/kes düğmesi hariç).</summary>
    private void ReaderList_Click(object sender, MouseButtonEventArgs e)
    {
        if (Rt is null) return;
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is Button) return;
            if (d is ListBoxItem { DataContext: ReaderRow row })
            {
                // Revizyon 25: tek kaynaklı satır reader ekranını, çok kaynaklı nokta (ör. Finish) nokta dashboard'unu açar.
                if (row.Group.Members.Count == 1 && row.Runtime is { } single) OpsWindows.ShowReaderDashboard(this, single.Config.Id);
                else OpsWindows.ShowPointDashboard(this, row.Key);
                return;
            }
        }
    }

    private void ConnectAll_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Rt?.ConnectAll();
        }
        catch (Exception ex)
        {
            FormDialog.Error(this, ex.Message);
        }
    }

    private async void DisconnectAll_Click(object sender, RoutedEventArgs e)
    {
        if (Rt is not { } rt || !rt.HasActiveReaders) return;
        if (!FormDialog.Confirm(this, Loc.T("Reader.DisconnectAllConfirm"))) return;
        await Guard(rt.DisconnectAllAsync);
    }

    private static Grid KeyValueGrid(out Func<string, TextBlock> addRow)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        addRow = label =>
        {
            int r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var key = new TextBlock { Text = label, Style = (Style)Application.Current.Resources["Small"], Margin = new Thickness(0, 3, 10, 3) };
            var value = new TextBlock { FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 3, 0, 3), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(key, r);
            Grid.SetRow(value, r);
            Grid.SetColumn(value, 1);
            grid.Children.Add(key);
            grid.Children.Add(value);
            return value;
        };
        return grid;
    }

    // ================================================================== mesafeler (Düzenle penceresi: MainWindow.Revision12.cs)
    private void RaceList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Rt is not null) EditSelectedCard();
    }

    /// <summary>Seçili kart bir parkur mesafesi ya da yarış grubuysa düzenleme penceresini açar.</summary>
    private bool EditSelectedCard()
    {
        var rt = Rt!;
        if (Vm.SelectedRace is { IsRace: true } card && rt.Engine.Races.FirstOrDefault(r => r.Id == card.Id) is { } race)
        {
            EditCourse(race);
            return true;
        }
        if (Vm.SelectedRace is { IsGroup: true } gcard && rt.Groups.FirstOrDefault(g => g.Id == gcard.GroupId) is { } group)
        {
            EditGroup(group);
            return true;
        }
        return false;
    }

    /// <summary>Yarış grubunun adını değiştirir. Grup sporcuların parkur mesafesini ve sonuçlarını etkilemez.</summary>
    private void EditGroup(RaceGroup existing, Window? owner = null)
    {
        var rt = Rt!;
        var d = new FormDialog((En ? "Race group — " : "Yarış Grubu — ") + existing.Name, owner ?? this, 420, Loc.T("Dlg.Save"));
        var name = d.AddText(Loc.T("Race.Name"), existing.Name);
        d.AddElement(new TextBlock
        {
            Text = En ? "A race group is independent of the course distance and the age category. Deleting a group never deletes athletes or chips."
                      : "Yarış grubu parkur mesafesinden ve yaş kategorisinden bağımsızdır. Grup silinirse sporcu ve chip kayıtları silinmez.",
            Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
        });
        d.Validate = () =>
        {
            try
            {
                rt.SaveGroup(existing with { Name = name.Text });
            }
            catch (ArgumentException ex)
            {
                return ex.Message;
            }
            return null;
        };
        d.ShowDialog();
    }

    /// <summary>
    /// Parkur mesafesi oluşturma/düzenleme: ad, uzunluk (m), tur, en kısa süre. Yeni kayıtta tür seçilebilir:
    /// "Yarış grubu" seçilirse ayrı bir yarış grubu (yalnızca ad) oluşturulur. Mevcut kaydın türü değiştirilemez.
    /// </summary>
    internal void EditRace(Race? existing, Window? owner = null) => BuildEditRaceDialog(existing, owner, out _).ShowDialog();

    /// <summary>Revizyon 42: <see cref="EditRace"/> penceresini kurar (göstermez); tanılama pencereyi modal olmadan açar.</summary>
    internal FormDialog BuildEditRaceDialog(Race? existing, Window? owner, out DurationBoxes minLapBoxes)
    {
        var rt = Rt!;
        var d = new FormDialog(existing is null ? (En ? "New course distance / race group" : "Yeni Parkur Mesafesi / Yarış Grubu") : (En ? "Course distance — " : "Parkur Mesafesi — ") + existing.Name,
            owner ?? this, 460, Loc.T("Dlg.Save"));
        var name = d.AddText(Loc.T("Race.Name"), existing?.Name ?? "");
        var kind = FormDialog.NewCombo(
            [(En ? "Course distance (e.g. Marathon, 10K)" : "Parkur mesafesi (ör. Marathon, 10K)", (object?)false),
             (En ? "Race group (e.g. General, Elite, Wheelchair)" : "Yarış grubu (ör. Genel, Elite, Wheelchair)", (object?)true)], false);
        if (existing is null) d.AddRow((En ? "TYPE" : "TÜR", kind));
        // Revizyon 43-C: uzunluk METRE olarak girilir (ör. 5000, 21097,5, 42195); boş = belirtilmedi. Varsayılan değer uydurulmaz.
        var km = new TextBox { Text = existing is null ? "" : MetreInput.Text(existing.DistanceM), ToolTip = En ? "Metres, e.g. 5000, 21097.5, 42195" : "Metre, ör. 5000, 21097,5, 42195" };
        var laps = new TextBox { Text = (existing?.Laps ?? 1).ToString(CultureInfo.InvariantCulture) };
        d.AddRow((En ? "COURSE LENGTH (m)" : "PARKUR UZUNLUĞU (m)", km), (Loc.T("Race.Laps"), laps));
        // Revizyon 42: En Kısa Geçerli Derece Saat / Dakika / Saniye kutucuklarıyla (saklama saniye; 00:00:00 = kontrol kapalı).
        var minLap = new DurationBoxes(existing?.MinLapSeconds ?? 0);
        d.AddRow((Loc.T("Race.MinLap"), minLap));
        d.AddElement(new TextBlock
        {
            Text = En ? "00:00:00 = minimum time check off. Short distances: leave hours at 0. Finish reads earlier than this after the start are not counted as finish (raw reads are kept); shorter legs are marked ⚠."
                     : "00:00:00 = minimum süre kontrolü kapalı. Kısa mesafede saati 0 bırakın. Starttan sonra bu süreden önce gelen finish okuması finiş sayılmaz (ham okuma silinmez); daha kısa etaplar ⚠ ile işaretlenir.",
            Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
        });
        d.AddElement(new TextBlock
        {
            Text = En ? "Course distance, race group and age category are separate fields of an athlete. A course can have several race groups. Deleting never deletes athletes or chips."
                      : "Parkur mesafesi, yarış grubu ve yaş kategorisi sporcunun ayrı alanlarıdır. Bir parkurda birden çok yarış grubu olabilir. Silme işlemi sporcu ve chip kayıtlarını silmez.",
            Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
        });
        kind.SelectionChanged += (_, _) => km.IsEnabled = laps.IsEnabled = minLap.IsEnabled = kind.SelectedValue is not true;
        d.Validate = () =>
        {
            if (existing is null && kind.SelectedValue is true)
            {
                try
                {
                    rt.SaveGroup(new RaceGroup(0, name.Text, 0));
                }
                catch (ArgumentException ex)
                {
                    return ex.Message;
                }
                return null;
            }
            if (!MetreInput.TryParse(km.Text, out double m)) return En ? "Course length: enter metres, e.g. 42195 or 21097.5 (or leave empty)" : "Parkur uzunluğu: metre girin, ör. 42195 ya da 21097,5 (ya da boş bırakın)";
            if ((existing is null || m != existing.DistanceM) && MetreInput.CheckRaceLength(m, required: false) is { } lengthError) return lengthError;
            if (!int.TryParse(laps.Text, out int l) || l is < 1 or > 500) return Loc.T("Race.Laps") + " ?";
            if (!minLap.TryGetSeconds(out int s, out string? minError)) return Loc.T("Race.MinLap") + ": " + minError;
            try
            {
                rt.SaveRace(existing is null
                    ? new Race(0, name.Text, 0, m, l, null, s)
                    : existing with { Name = name.Text, DistanceM = m, Laps = l, MinLapSeconds = s });
            }
            catch (ArgumentException ex)
            {
                return ex.Message;
            }
            return null;
        };
        minLapBoxes = minLap;
        return d;
    }

    /// <summary>Onaydan sonraki grup silme adımı (tanılama da bunu kullanır). Grubu boşalan sporcu sayısı; hata olursa -1.</summary>
    internal int DeleteGroupCore(int groupId, string name)
    {
        var rt = Rt!;
        try
        {
            int moved = rt.DeleteGroup(groupId);
            Vm.SelectedRace = Vm.Races.FirstOrDefault();
            Vm.SetStatus(En ? $"Race group \"{name}\" deleted; {moved:N0} athletes kept (group empty)." : $"\"{name}\" yarış grubu silindi; {moved:N0} sporcu korundu (grubu boş).");
            return moved;
        }
        catch (Exception ex)
        {
            rt.LogError("Yarış grubu silinemedi: " + name, ex);
            FormDialog.Error(this, ex.Message);
            return -1;
        }
    }

    /// <summary>Mesafeyi siler; sporcular ve chip kayıtları silinmez, "Mesafesi Atanmamış" olur. Sonuçların yeniden hesabı arka planda yapılır.</summary>
    private async void DeleteRace(int id, string name, Window owner)
    {
        var rt = Rt!;
        int count = rt.Engine.GetSummary(id).Registered;
        string message = En
            ? $"Delete \"{name}\"?\n\nThe {count:N0} athletes in it are NOT deleted; their bib numbers, chips and raw reads stay. They become \"No Distance Assigned\"."
            : $"\"{name}\" silinsin mi?\n\nBu mesafedeki {count:N0} sporcu SİLİNMEZ; göğüs no, chip ve ham okumaları korunur. Sporcular \"Mesafesi Atanmamış\" olur.";
        if (!FormDialog.Confirm(owner, message)) return;
        await DeleteRaceCoreAsync(id, name, owner);
    }

    /// <summary>Onaydan sonraki silme adımı (tanılama da bunu kullanır). Silinen mesafedeki sporcu sayısını döner; hata olursa -1.</summary>
    internal async Task<int> DeleteRaceCoreAsync(int id, string name, Window owner)
    {
        var rt = Rt!;
        try
        {
            int moved = await OperationProgressWindow.RunAsync(owner, En ? "Delete distance" : "Mesafe siliniyor", name,
                (p, _) => rt.DeleteRace(id, p), En ? "Saving is a single database step and cannot be interrupted." : "Kayıt tek veritabanı işlemidir; yarıda kesilemez.");
            if (Vm.SelectedRace?.Id == id) Vm.SelectedRace = Vm.Races.FirstOrDefault();
            Vm.SetStatus(En ? $"Distance \"{name}\" deleted; {moved:N0} athletes kept (no distance assigned)." : $"\"{name}\" silindi; {moved:N0} sporcu korundu (mesafesi atanmamış).");
            return moved;
        }
        catch (Exception ex)
        {
            rt.LogError("Mesafe silinemedi: " + name, ex);
            FormDialog.Error(owner, ex.Message);
            return -1;
        }
    }


    /// <summary>İşaretli (yoksa seçili) sporculara mesafe atar. Göğüs no, chip ve ham okumalar değişmez.</summary>
    internal async Task<int> AssignRaceAsync(IReadOnlyList<AthleteRow> targets, int? preselect = null, Window? owner = null)
    {
        var rt = Rt!;
        if (targets.Count == 0)
        {
            FormDialog.Error(owner ?? this, En ? "Check or select athletes in the table first." : "Önce tabloda sporcuları işaretleyin ya da seçin.");
            return 0;
        }
        // Parkur mesafesi ve yarış grubu ayrı ayrı atanır; "değiştirme" seçilen alan olduğu gibi kalır.
        const int Keep = -1;
        var raceOptions = new List<(string, object?)>
        {
            (En ? "— do not change —" : "— değiştirme —", Keep),
            (En ? "— no distance (unassigned) —" : "— mesafe yok (atanmamış) —", Race.Unassigned),
        };
        raceOptions.AddRange(rt.Engine.Races.Select(r => (r.Name, (object?)r.Id)));
        var groupOptions = new List<(string, object?)>
        {
            (En ? "— do not change —" : "— değiştirme —", Keep),
            (En ? "— no group —" : "— grup yok —", RaceGroup.None),
        };
        groupOptions.AddRange(rt.Groups.Select(g => (g.Name, (object?)g.Id)));
        int initialRace = preselect ?? (Vm.SelectedRace is { IsRace: true } sel ? sel.Id : Keep);
        int initialGroup = Vm.SelectedRace is { IsGroup: true } gsel ? gsel.GroupId : Keep;
        var d = new FormDialog(En ? "Assign course distance / race group" : "Parkur Mesafesi / Yarış Grubu Ata", owner ?? this, 460, En ? "Assign" : "Ata");
        d.AddElement(new TextBlock
        {
            Text = En ? $"{targets.Count:N0} athletes selected. Age category is not changed." : $"{targets.Count:N0} sporcu seçildi. Yaş kategorisi değişmez.", Margin = new Thickness(0, 0, 0, 8),
        });
        var raceCombo = FormDialog.NewCombo(raceOptions, initialRace);
        var groupCombo = FormDialog.NewCombo(groupOptions, initialGroup);
        d.AddRow((En ? "COURSE DISTANCE" : "PARKUR MESAFESİ", raceCombo), (En ? "RACE GROUP" : "YARIŞ GRUBU", groupCombo));
        d.Validate = () => raceCombo.SelectedValue is Keep && groupCombo.SelectedValue is Keep
            ? (En ? "Choose a distance or a group to assign." : "Atanacak mesafeyi ya da grubu seçin.")
            : null;
        if (d.ShowDialog() != true || raceCombo.SelectedValue is not int raceId || groupCombo.SelectedValue is not int groupId) return 0;
        var ids = targets.Select(t => t.A.Id).ToList();
        int changed = 0;
        if (raceId != Keep) changed += await AssignRaceCoreAsync(ids, raceId);
        if (groupId != Keep) changed += AssignGroupCore(ids, groupId);
        return changed;
    }

    /// <summary>Toplu yarış grubu ataması (tanılama da bunu kullanır). Sonuçlar yeniden hesaplanmaz; grup sonucu etkilemez.</summary>
    internal int AssignGroupCore(IReadOnlyList<int> ids, int groupId)
    {
        var rt = Rt!;
        try
        {
            int changed = rt.AssignGroup(ids, groupId);
            string target = groupId == RaceGroup.None ? (En ? "no group" : "grup yok") : rt.Groups.FirstOrDefault(g => g.Id == groupId)?.Name ?? "?";
            Vm.SetStatus(En ? $"{changed:N0} athletes → race group {target}." : $"{changed:N0} sporcu → yarış grubu {target}.");
            return changed;
        }
        catch (Exception ex)
        {
            rt.LogError("Toplu yarış grubu ataması yapılamadı", ex);
            FormDialog.Error(this, ex.Message);
            return 0;
        }
    }

    /// <summary>Seçimden sonraki atama adımı: arka planda, ilerleme penceresiyle (tanılama da bunu kullanır).</summary>
    internal async Task<int> AssignRaceCoreAsync(IReadOnlyList<int> ids, int raceId)
    {
        var rt = Rt!;
        try
        {
            int changed = await OperationProgressWindow.RunAsync(this, En ? "Assign distance" : "Mesafe atanıyor", $"{ids.Count:N0}",
                (p, _) => rt.AssignRace(ids, raceId, p), En ? "Saving is a single database step and cannot be interrupted." : "Kayıt tek veritabanı işlemidir; yarıda kesilemez.");
            string target = raceId == Race.Unassigned ? (En ? "no distance" : "mesafe yok") : rt.Engine.Races.FirstOrDefault(r => r.Id == raceId)?.Name ?? "?";
            Vm.SetStatus(En ? $"{changed:N0} athletes → {target}." : $"{changed:N0} sporcu → {target}.");
            return changed;
        }
        catch (Exception ex)
        {
            rt.LogError("Toplu mesafe ataması yapılamadı", ex);
            FormDialog.Error(this, ex.Message);
            return 0;
        }
    }

    // ================================================================== sporcu düzenleme
    private void ShowAthleteDialog(Athlete? athlete)
    {
        var rt = Rt!;
        var races = rt.Engine.Races;
        var d = new FormDialog(athlete is null ? Loc.T("Athlete.Title") : $"{Loc.T("Athlete.Title")} #{athlete.Bib} — {athlete.FullName}", this, 640, Loc.T("Dlg.Save"));
        var bib = new TextBox { Text = athlete?.Bib ?? "" };
        var chip = new TextBox { Text = athlete?.ChipId ?? "", FontFamily = new FontFamily("Consolas") };
        var first = new TextBox { Text = athlete?.FirstName ?? "" };
        var last = new TextBox { Text = athlete?.LastName ?? "" };
        // Mesafe kendiliğinden atanmaz: "atanmamış" seçeneği her zaman var; silinmiş mesafedeki sporcu da atanmamış görünür.
        int initialRace = athlete?.RaceId ?? (Vm.SelectedRace is { IsRace: true } sel ? sel.Id : Race.Unassigned);
        if (races.All(r => r.Id != initialRace)) initialRace = Race.Unassigned;
        var race = FormDialog.NewCombo(
            [(En ? "— unassigned —" : "— atanmamış —", (object?)Race.Unassigned), .. races.Select(r => (r.Name, (object?)r.Id))], initialRace);
        // Yarış grubu parkur mesafesinden bağımsız; grup kendiliğinden atanmaz.
        var groups = rt.Groups;
        int initialGroup = athlete?.GroupId ?? (Vm.SelectedRace is { IsGroup: true } gs ? gs.GroupId : RaceGroup.None);
        if (groups.All(g => g.Id != initialGroup)) initialGroup = RaceGroup.None;
        var group = FormDialog.NewCombo(
            [(En ? "— no group —" : "— grup yok —", (object?)RaceGroup.None), .. groups.Select(g => (g.Name, (object?)g.Id))], initialGroup);
        var country = new TextBox { Text = athlete?.Country ?? "" };
        var club = new TextBox { Text = athlete?.Club ?? "" };
        var gender = new TextBox { Text = athlete?.Gender ?? "" };
        var age = new TextBox { Text = athlete?.AgeCategory ?? "" };
        var status = FormDialog.NewCombo(
            [(Loc.T("Status.Auto"), null), ("DNS", AthleteStatus.Dns), ("DNF", AthleteStatus.Dnf), ("DSQ", AthleteStatus.Dsq)], athlete?.StatusOverride);
        d.AddRow((Loc.T("Col.Bib"), bib), (Loc.T("Col.Chip"), chip), (Loc.T("Col.Race"), race));
        d.AddRow((Loc.T("Athlete.First"), first), (Loc.T("Athlete.Last"), last), (Loc.T("Col.Club"), club));
        d.AddRow((Loc.T("Col.Country"), country), (Loc.T("Col.Gender"), gender), (Loc.T("Col.Age"), age), (Loc.T("Athlete.StatusOverride"), status));
        d.AddRow((En ? "RACE GROUP" : "YARIŞ GRUBU", group));

        if (athlete is not null)
        {
            var r = rt.Engine.GetResult(athlete.Id);
            d.AddElement(new TextBlock
            {
                Text = Loc.F("Athlete.Summary", Dash(TimeFormat.Duration(r?.GunTime)), Dash(TimeFormat.Duration(r?.MatTime)), Dash(r?.OverallRank?.ToString()), Dash(r?.CategoryRank?.ToString())),
                FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 16, 0, 0), Foreground = (Brush)FindResource("AccentBrush"),
            });
            // Revizyon 42: En Kısa Geçerli Derece dolmadan gelen finish okuması (finiş sayılmadı, silinmedi).
            if (r is { EarlyFinishReads: > 0 } && rt.Engine.Races.FirstOrDefault(x => x.Id == athlete.RaceId) is { } ar)
            {
                d.AddElement(new TextBlock
                {
                    Text = (En ? $"⚠ {r.EarlyFinishReads} finish read(s) before the minimum valid time ({DurationInput.Text(ar.MinLapSeconds)}) after the start — not counted as finish; raw reads kept."
                               : $"⚠ Starttan sonra En Kısa Geçerli Derece ({DurationInput.Text(ar.MinLapSeconds)}) dolmadan {r.EarlyFinishReads} finish geçişi — finiş sayılmadı, ham okuma silinmedi."),
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = (Brush)FindResource("AmberBrush"),
                });
            }
            d.AddElement(new TextBlock { Text = Loc.T("Athlete.Crossings"), Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, 14, 0, 6) });
            var crossings = rt.Engine.GetCrossings(athlete.Id).Select(c => new
            {
                Point = Vm.PointName(c.PointId), First = TimeFormat.DateClock(c.First), Last = TimeFormat.DateClock(c.Last), c.Reads,
                Source = Loc.T(c.Manual ? "Athlete.Manual" : "Athlete.Chip"),
            }).ToList();
            var grid = FormDialog.MakeGrid(crossings,
                (Loc.T("Athlete.Point"), "Point", 110, false), (Loc.T("Athlete.FirstSeen"), "First", 175, true), (Loc.T("Athlete.LastSeen"), "Last", 175, true),
                (Loc.T("Athlete.Reads"), "Reads", 62, true), (Loc.T("Athlete.Source"), "Source", double.NaN, false));
            grid.MaxHeight = 200;
            grid.MinHeight = 80;
            d.AddElement(grid);
            d.AddExtraButton(Loc.T("Athlete.Delete"), () =>
            {
                if (!FormDialog.Confirm(d, Loc.F("Athlete.DeleteConfirm", athlete.Bib))) return;
                rt.DeleteAthlete(athlete.Id);
                d.DialogResult = false;
            });
        }

        d.Validate = () =>
        {
            // Mevcut kayıttan türetilir: pencerede olmayan alanlar (doğum tarihi vb.) korunur.
            var baseAthlete = athlete ?? new Athlete(0, "", "", "", "", Race.Unassigned, "", "", "", "", null);
            rt.SaveAthlete(baseAthlete with
            {
                Bib = bib.Text.Trim(), ChipId = chip.Text.Trim(), FirstName = first.Text.Trim(), LastName = last.Text.Trim(), RaceId = (int)race.SelectedValue!,
                Country = country.Text.Trim(), Club = club.Text.Trim(), Gender = gender.Text.Trim(), AgeCategory = age.Text.Trim(),
                StatusOverride = status.SelectedValue as AthleteStatus?, GroupId = (int)group.SelectedValue!,
            });
            return null;
        };
        d.ShowDialog();

        static string Dash(string? s) => string.IsNullOrEmpty(s) ? "—" : s;
    }

    // ================================================================== hakkında
    private void ShowAbout() => BuildAboutDialog().ShowDialog();

    /// <summary>Hakkında penceresi (Revizyon 39): solda program simgesi (64 px), sağda <see cref="AboutText"/>; yalnızca Tamam.</summary>
    internal FormDialog BuildAboutDialog()
    {
        var d = new FormDialog(Loc.T("Nav.About"), this, width: 560, showCancel: false);
        var row = new DockPanel();
        var icon = new System.Windows.Controls.Image
        {
            Name = "AboutIcon", Source = AppIcon.Frame(64), Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 16, 0), SnapsToDevicePixels = true,
        };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = AboutText(), TextWrapping = TextWrapping.Wrap });
        d.AddElement(row);
        return d;
    }

    /// <summary>Hakkında metni (Revizyon 38): sürüm, revizyon ve derleme tarihi EXE'nin kendi bilgilerinden (<see cref="ProgramVersion"/>).</summary>
    internal string AboutText()
    {
        var p = MainViewModel.Program;
        string unknown = En ? "unknown" : "bilinmiyor";
        string company = Vm.Settings.CompanyName.Length > 0 ? Vm.Settings.CompanyName + "\n" : "";
        return
            $"YBT\n{Loc.T("App.Subtitle")}\n\n{company}" +
            (En ? "Version" : "Sürüm") + $": {p.Short}" + (p.FileVersion is { } fv ? $"   ·   {(En ? "File version" : "Dosya sürümü")}: {fv}" : "") + "\n" +
            (En ? "Revision" : "Revizyon") + $": {(p.Revision is int r ? r.ToString(CultureInfo.InvariantCulture) : unknown)}\n" +
            (En ? "Build date" : "Derleme tarihi") + $": {(p.BuildTime is DateTime b ? b.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : unknown)}\n" +
            (En ? "Installation ID" : "Kurulum kimliği") + $": {Vm.Settings.InstallationId}\n" +
            $".NET {Environment.Version} · {(Environment.Is64BitProcess ? "x64" : "x86")}\n\n" +
            (En
                ? "Standalone in-house timing software. Runs fully offline; no server, licence check or subscription. Readers are only listened to — no commands are sent."
                : "Şirket içi bağımsız timing yazılımı. Tamamen yerelde, internetsiz çalışır; sunucu, lisans doğrulaması ya da abonelik yoktur. Reader'lar yalnızca dinlenir; komut gönderilmez.");
    }
}


