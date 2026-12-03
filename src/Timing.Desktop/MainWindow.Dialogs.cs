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
    /// <summary>
    /// Yeni Yarış: yalnızca yarış adı ve Tag List dosyası. Yarış her zaman GERÇEK sınıfındadır;
    /// simülasyon ayrı test modülündedir (Ctrl+Shift+T). Reader'lar yarış oluşturulduktan sonra eklenir.
    /// </summary>
    private async void NewEvent_Click(object sender, RoutedEventArgs e)
    {
        var d = new FormDialog(Loc.T("New.Title"), this, 520, Loc.T("New.Create"));
        var name = d.AddText(Loc.T("New.Name"), "");

        d.AddElement(new TextBlock { Text = Loc.T("New.TagList"), Style = (Style)FindResource("Small"), Margin = new Thickness(0, 12, 0, 4) });
        var pathBox = new TextBox { IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
        var browse = new Button { Content = Loc.T("New.TagListBrowse"), Margin = new Thickness(6, 0, 0, 0) };
        var clear = new Button { Content = "✕", Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(9, 4, 9, 4), Visibility = Visibility.Collapsed };
        var row = new DockPanel();
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(clear);
        row.Children.Add(browse);
        row.Children.Add(pathBox);
        d.AddElement(row);
        var fileInfo = d.AddElement(new TextBlock { Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });

        browse.Click += (_, _) =>
        {
            var open = new OpenFileDialog { Title = Loc.T("New.TagList"), Filter = Loc.T("New.TagListFilter") };
            if (open.ShowDialog(d) != true) return;
            pathBox.Text = open.FileName;
            var info = new FileInfo(open.FileName);
            fileInfo.Text = $"{info.Name} · {info.Length:N0} " + (En ? "bytes" : "bayt");
            clear.Visibility = Visibility.Visible;
        };
        clear.Click += (_, _) =>
        {
            pathBox.Text = "";
            fileInfo.Text = "";
            clear.Visibility = Visibility.Collapsed;
        };

        d.Validate = () =>
        {
            if (name.Text.Trim().Length == 0) return Loc.T("New.NameRequired");
            string path = pathBox.Text;
            if (path.Length == 0)
            {
                return FormDialog.Confirm(d, Loc.T("New.NoTagListConfirm")) ? null : Loc.T("New.TagListRequired");
            }
            var info = new FileInfo(path);
            if (!info.Exists) return Loc.T("New.TagListMissing");
            if (info.Length == 0) return Loc.T("New.TagListEmpty");
            if (info.Length > TagListInspector.MaxSizeBytes) return Loc.T("New.TagListTooBig");
            try
            {
                using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            }
            catch (Exception ex)
            {
                return Loc.T("New.TagListUnreadable") + " " + ex.Message;
            }
            return null;
        };
        if (d.ShowDialog() != true) return;

        string raceName = name.Text.Trim();
        string? tagList = pathBox.Text.Length > 0 ? pathBox.Text : null;
        (TagListFile File, TagListInspection Inspection)? attached = null;
        bool created = false;
        await Guard(async () =>
        {
            try
            {
                attached = await Vm.NewRaceAsync(raceName, tagList);
            }
            finally
            {
                created = Rt?.Name == raceName;
            }
        });
        // Tag List yüklenir yüklenmez otomatik veri kontrolü; onaylanınca yarışın chip kayıt listesi oluşturulur.
        if (created && attached is { } a && Rt is { } rt) OpenTagListWindow(rt, a.File);
    }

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

    private async void OpenEvent_Click(object sender, RoutedEventArgs e)
    {
        var events = Vm.Paths.ListEvents();
        if (events.Count == 0)
        {
            FormDialog.Info(this, Loc.T("Open.Title"), Loc.T("Open.Empty"));
            return;
        }
        var d = new FormDialog(Loc.T("Open.Title"), this, 660, Loc.T("Dlg.Open"));
        var list = d.AddElement(new ListBox
        {
            Height = 320, Background = (Brush)FindResource("InputBrush"), ItemContainerStyle = (Style)FindResource("CardItem"), Padding = new Thickness(6),
        });
        foreach (var ev in events)
        {
            string cls = Loc.T(ev.DataClass == DataClass.Sim ? "Class.Sim" : "Class.Real");
            list.Items.Add(new ListBoxItem
            {
                Content = $"[{cls}]  {ev.Name}   —   {ev.CreatedUtc.ToLocalTime():dd.MM.yyyy HH:mm}   —   {Path.GetFileName(ev.Path)}",
                Tag = ev.Path, Style = (Style)FindResource("CardItem"),
            });
        }
        list.SelectedIndex = 0;
        list.MouseDoubleClick += (_, _) => d.DialogResult = true;
        if (d.ShowDialog() != true || list.SelectedItem is not ListBoxItem { Tag: string path }) return;
        await Guard(() => Vm.OpenEventAsync(path));
    }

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
        ("Tag List Yükle / Kontrol Et…", ShowTagListImportAsync),
        (Loc.T("Data.AddAthlete"), () => { ShowAthleteDialog(null); return Task.CompletedTask; }),
        (Loc.T("Data.AddPoint"), () => { AddCheckpoint(); return Task.CompletedTask; }),
        (Loc.T("Data.ExportRaw"), ExportRawAsync),
        (Loc.T("Data.OpenFolder"), () =>
        {
            Directory.CreateDirectory(Vm.Paths.DataRoot);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Vm.Paths.DataRoot}\"") { UseShellExecute = true });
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
        Directory.CreateDirectory(Vm.Paths.ExportDir);
        string cls = rt.DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK";
        var save = new SaveFileDialog
        {
            Filter = excel ? "Excel (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv" : "CSV (*.csv)|*.csv|Excel (*.xlsx)|*.xlsx",
            InitialDirectory = Vm.Paths.ExportDir,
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
        Directory.CreateDirectory(Vm.Paths.ExportDir);
        string cls = rt.DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK";
        var save = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv", InitialDirectory = Vm.Paths.ExportDir, FileName = $"ham_okumalar_{cls}_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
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
    private void ManualTimes_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedEvent()) return;
        ShowManualTime(AthleteGrid.SelectedItem is AthleteRow row ? row.Bib : "");
    }

    private void ShowManualTime(string presetBib)
    {
        var rt = Rt!;
        var d = new FormDialog(Loc.T("Manual.Title"), this, 440, Loc.T("Dlg.Save"));
        var bib = d.AddText(Loc.T("Manual.Bib"), presetBib);
        var points = rt.Engine.Points;
        var point = d.AddCombo(Loc.T("Manual.Point"), points.Select(p => (p.Name, (object?)p.Id)),
            points.LastOrDefault(p => p.Kind == PointKind.Finish)?.Id);
        var time = d.AddText(Loc.T("Manual.Time"), TimeFormat.Clock(rt.Now));
        var note = d.AddText(Loc.T("Manual.NoteField"), "");
        d.AddNote(Loc.T("Manual.Note"));
        d.Validate = () =>
        {
            if (!TimeFormat.TryParseClock(time.Text, EventDay, out var t)) return Loc.T("Time.Invalid");
            rt.AddManualTime(bib.Text, (int)point.SelectedValue!, t, note.Text.Trim());
            Vm.SetStatus(Loc.F("Manual.Saved", $"#{bib.Text.Trim()} {TimeFormat.Clock(t)}"));
            return null;
        };
        d.ShowDialog();
    }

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

    internal void EditReader(ReaderRuntime? existing, Window? owner = null)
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
        var pcName = new TextBox { Text = existing?.Config.ComputerName ?? "" };
        var pcIp = new TextBox { Text = existing?.Config.ComputerIp ?? "", FontFamily = new FontFamily("Consolas") };
        d.AddRow((En ? "Connected computer name" : "Bağlı bilgisayar adı", pcName), (En ? "Computer IP" : "Bilgisayar IP", pcIp));
        var point = d.AddCombo((En ? "Kilometre / checkpoint" : "Kilometre / kontrol noktası"), points.Select(p => (p.Name, (object?)p.Id)),
            existing?.Config.PointId ?? points.LastOrDefault(p => p.Kind == PointKind.Finish)?.Id);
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
            string ip = pcIp.Text.Trim();
            if (ip.Length > 0 && !System.Net.IPAddress.TryParse(ip, out _))
            {
                return En ? "Enter a valid computer IP address or leave it empty." : "Geçerli bir bilgisayar IP adresi girin ya da boş bırakın.";
            }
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
        d.ShowDialog();
    }

    private void ReaderAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ReaderRow row) _ = ToggleReaderAsync(row.Runtime);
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
                OpsWindows.ShowReaderDashboard(this, row.Runtime.Config.Id);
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

    // ================================================================== mesafeler
    private void AddRace_Click(object sender, RoutedEventArgs e)
    {
        if (NeedEvent()) EditRace(null);
    }

    private void EditRace_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedEvent()) return;
        if (!EditSelectedCard()) FormDialog.Error(this, Loc.T("Race.SelectFirst"));
    }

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
    /// Parkur mesafesi oluşturma/düzenleme: ad, uzunluk (km), tur, en kısa süre. Yeni kayıtta tür seçilebilir:
    /// "Yarış grubu" seçilirse ayrı bir yarış grubu (yalnızca ad) oluşturulur. Mevcut kaydın türü değiştirilemez.
    /// </summary>
    private void EditRace(Race? existing, Window? owner = null)
    {
        var rt = Rt!;
        var d = new FormDialog(existing is null ? (En ? "New course distance / race group" : "Yeni Parkur Mesafesi / Yarış Grubu") : (En ? "Course distance — " : "Parkur Mesafesi — ") + existing.Name,
            owner ?? this, 460, Loc.T("Dlg.Save"));
        var name = d.AddText(Loc.T("Race.Name"), existing?.Name ?? "");
        var kind = FormDialog.NewCombo(
            [(En ? "Course distance (e.g. Marathon, 10K)" : "Parkur mesafesi (ör. Marathon, 10K)", (object?)false),
             (En ? "Race group (e.g. General, Elite, Wheelchair)" : "Yarış grubu (ör. Genel, Elite, Wheelchair)", (object?)true)], false);
        if (existing is null) d.AddRow((En ? "TYPE" : "TÜR", kind));
        // Uzunluk km olarak girilir (42,195 ya da 42.195); boş = belirtilmedi. Varsayılan değer uydurulmaz.
        var km = new TextBox { Text = existing?.KmText ?? "" };
        var laps = new TextBox { Text = (existing?.Laps ?? 1).ToString(CultureInfo.InvariantCulture) };
        d.AddRow((En ? "LENGTH (km)" : "UZUNLUK (km)", km), (Loc.T("Race.Laps"), laps));
        var minLap = d.AddText(Loc.T("Race.MinLap"), (existing?.MinLapSeconds ?? 0).ToString(CultureInfo.InvariantCulture));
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
            if (!TryParseKm(km.Text, out int m)) return En ? "Length: enter km, e.g. 42.195 (or leave empty)" : "Uzunluk: km girin, ör. 42,195 (ya da boş bırakın)";
            if (!int.TryParse(laps.Text, out int l) || l is < 1 or > 500) return Loc.T("Race.Laps") + " ?";
            if (!int.TryParse(minLap.Text, out int s) || s < 0) return Loc.T("Race.MinLap") + " ?";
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
        d.ShowDialog();
    }

    /// <summary>"42,195", "42.195", "10" → metre. Boş = 0 (belirtilmedi).</summary>
    internal static bool TryParseKm(string text, out int meters)
    {
        meters = 0;
        string t = text.Trim().Replace(',', '.');
        if (t.Length == 0) return true;
        if (!double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double km) || km < 0 || km > 1000) return false;
        meters = (int)Math.Round(km * 1000);
        return true;
    }

    private void DeleteRace_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedEvent()) return;
        if (Vm.SelectedRace is { IsGroup: true } gcard)
        {
            string gm = En
                ? $"Delete race group \"{gcard.Name}\"?\n\nThe {gcard.Registered:N0} athletes in it are NOT deleted; their course distance, bib numbers, chips and raw reads stay. Only the group becomes empty."
                : $"\"{gcard.Name}\" yarış grubu silinsin mi?\n\nBu gruptaki {gcard.Registered:N0} sporcu SİLİNMEZ; parkur mesafesi, göğüs no, chip ve ham okumaları korunur. Yalnızca grupları boş kalır.";
            if (FormDialog.Confirm(this, gm)) DeleteGroupCore(gcard.GroupId, gcard.Name);
            return;
        }
        if (Vm.SelectedRace is not { IsRace: true } card)
        {
            FormDialog.Error(this, Loc.T("Race.SelectFirst"));
            return;
        }
        DeleteRace(card.Id, card.Name, this);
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

    private void AssignRace_Click(object sender, RoutedEventArgs e)
    {
        if (NeedEvent()) _ = AssignRaceAsync(TargetRows());
    }

    /// <summary>İşaretli (yoksa seçili) sporculara mesafe atar. Göğüs no, chip ve ham okumalar değişmez.</summary>
    internal async Task<int> AssignRaceAsync(IReadOnlyList<AthleteRow> targets, int? preselect = null)
    {
        var rt = Rt!;
        if (targets.Count == 0)
        {
            FormDialog.Error(this, En ? "Check or select athletes in the table first." : "Önce tabloda sporcuları işaretleyin ya da seçin.");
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
        var d = new FormDialog(En ? "Assign course distance / race group" : "Parkur Mesafesi / Yarış Grubu Ata", this, 460, En ? "Assign" : "Ata");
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

    /// <summary>Yarışlar: mesafe tablosu ve işlemler.</summary>
    private void ShowRaceManager()
    {
        if (!NeedEvent()) return;
        var rt = Rt!;
        var d = new FormDialog(Loc.T("Nav.Races"), this, 820, Loc.T("Dlg.Close"), showCancel: false);
        var grid = d.AddElement(new DataGrid { MaxHeight = 380, MinHeight = 160, SelectionMode = DataGridSelectionMode.Single });
        foreach (var (header, path, width) in new (string, string, double)[]
                 {
                     (Loc.T("Race.Name"), "Name", 170), (En ? "LENGTH (km)" : "UZUNLUK (km)", "Distance", 90), (Loc.T("Race.Laps"), "Laps", 60),
                     (En ? "GUN" : "START", "Gun", 100), (Loc.T("Left.Registered"), "Registered", 80), (Loc.T("Left.Started"), "Started", 70),
                     (Loc.T("Left.Finished"), "Finished", 70), (En ? "STATE" : "DURUM", "State", double.NaN),
                 })
        {
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = header, Binding = new System.Windows.Data.Binding(path),
                Width = double.IsNaN(width) ? new DataGridLength(1, DataGridLengthUnitType.Star) : width,
            });
        }
        void Refresh() => grid.ItemsSource = rt.Engine.Races.Select(r =>
        {
            var s = rt.Engine.GetSummary(r.Id);
            return new
            {
                r.Id, r.Name, Distance = r.KmText, r.Laps, Gun = TimeFormat.ShowClock(r.GunTime, withFraction: false),
                Registered = s.Registered.ToString("N0"), Started = s.Started.ToString("N0"), Finished = s.Finished.ToString("N0"),
                State = Loc.T(r.GunTime is null ? "RaceState.Waiting" : s.Started > 0 && s.Finished >= s.Started ? "RaceState.Done" : "RaceState.Running"),
            };
        }).ToList();
        Refresh();
        Race? Selected() => grid.SelectedItem?.GetType().GetProperty("Id")?.GetValue(grid.SelectedItem) is int id ? rt.Engine.Races.FirstOrDefault(r => r.Id == id) : null;
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        void Add(string text, Action click)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0) };
            b.Click += (_, _) =>
            {
                click();
                Refresh();
            };
            buttons.Children.Add(b);
        }
        Add(Loc.T("Left.Add"), () => EditRace(null, d));
        Add(Loc.T("Left.Edit"), () =>
        {
            if (Selected() is { } r) EditRace(r, d);
        });
        Add(Loc.T("Left.Delete"), () =>
        {
            if (Selected() is { } r) DeleteRace(r.Id, r.Name, d);
        });
        Add(Loc.T("Menu.ManualStart") + "…", () => ShowManualStart(Selected()?.Id ?? 0));
        grid.MouseDoubleClick += (_, _) =>
        {
            if (Selected() is { } r)
            {
                EditRace(r, d);
                Refresh();
            }
        };
        d.AddElement(buttons);
        d.ShowDialog();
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
    private void ShowAbout()
    {
        string exe = Environment.ProcessPath ?? "";
        string build = File.Exists(exe) ? File.GetLastWriteTime(exe).ToString("yyyyMMdd.HHmm", CultureInfo.InvariantCulture) : "?";
        string company = Vm.Settings.CompanyName.Length > 0 ? Vm.Settings.CompanyName + "\n" : "";
        FormDialog.Info(this, Loc.T("Nav.About"),
            $"Timing Control Center\n{Loc.T("App.Subtitle")}\n\n{company}" +
            (En ? "Version" : "Sürüm") + $": {MainViewModel.Version}   ·   Build: {build}\n" +
            (En ? "Installation ID" : "Kurulum kimliği") + $": {Vm.Settings.InstallationId}\n" +
            $".NET {Environment.Version} · {(Environment.Is64BitProcess ? "x64" : "x86")}\n\n" +
            (En
                ? "Standalone in-house timing software. Runs fully offline; no server, licence check or subscription. Readers are only listened to — no commands are sent."
                : "Şirket içi bağımsız timing yazılımı. Tamamen yerelde, internetsiz çalışır; sunucu, lisans doğrulaması ya da abonelik yoktur. Reader'lar yalnızca dinlenir; komut gönderilmez."));
    }
}


