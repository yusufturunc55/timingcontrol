using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Timing.App;
using Timing.Protocol;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 20-B / 21: tüm yarış açma işlemleri üst menüdeki "Yarış Aç" altında. Liste, yarış klasörünün (varsayılan C:\YBT) FİZİKSEL içeriğinden
/// her açılışta ve pencere açıkken klasör değiştikçe yeniden kurulur (ayrı yetkili liste yok; klasörü olmayan yarış görünmez):
/// YBT yarış klasörleri (YBT.db), eski program yarış klasörleri (EventData.txt) ve önceki sürümün tek dosyalık yarışları (.tcc). Biçim kendiliğinden
/// tanınır: eski program klasörü yerinde YBT yarış klasörüne dönüştürülür; önceki sürüm dosyası yeni yarış klasörüne KOPYALANARAK geçirilir.
/// </summary>
public partial class MainWindow
{
    /// <summary>Listedeki seçim: YBT yarışı (klasör ya da önceki sürüm dosyası) veya henüz dönüştürülmemiş eski program klasörü.</summary>
    /// <param name="UnconfiguredFolder">Revizyon 41: boş / yapılandırılmamış yarış klasörü (açılınca yerinde YBT.db oluşturulur, kurulum sihirbazı başlar).</param>
    internal sealed record OpenChoice(string? EventPath, string? LegacyFolder, string Text, string? UnconfiguredFolder = null)
    {
        public string? Key => EventPath ?? LegacyFolder ?? UnconfiguredFolder;
    }

    /// <summary>Yarış Aç listesinin içeriği (tanılama da kullanır). Sıra: yarış klasörleri, eski program klasörleri, önceki sürüm dosyaları.</summary>
    internal List<OpenChoice> OpenChoices(IEnumerable<string>? extraFolders = null)
    {
        // Revizyon 22: listenin TEK kaynağı yarış klasörünün (C:\YBT) fiziksel içeriği — YBT yarış klasörleri (YBT.db; okunamayan da görünür)
        // ve eski program yarış klasörleri (EventData.txt). Önceki sürümlerin başka dizinlerdeki tek dosyalık yarışları (.tcc) ve simülasyon
        // yarışları burada listelenmez (silinmez; "Başka Klasör Seç" ile açılabilir). C:\YBT boşsa liste boştur.
        string root = Vm.Paths.RacesRoot;
        var folders = new List<OpenChoice>();
        var inRoot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in RaceFolder.FindRaceFolders(root))
        {
            string db = RaceFolder.DbPathIn(dir)!;
            var ev = EventDatabase.Peek(db);
            string cls = ev is null ? "?" : Loc.T(ev.DataClass == DataClass.Sim ? "Class.Sim" : "Class.Real");
            string damaged = ev is null ? "[AÇILAMIYOR — kurtarma önerilir]  " : "";
            string kind = ev is not null && LegacyConvertedFrom(ev) ? "[Eski program — YBT'ye dönüştürüldü]  " : "";
            var created = ev?.CreatedUtc ?? File.GetCreationTimeUtc(db);
            inRoot.Add(Full(dir));
            folders.Add(new OpenChoice(db, null, $"{damaged}{kind}[{cls}]  {ev?.Name ?? Path.GetFileName(dir)}   —   {created.ToLocalTime():dd.MM.yyyy HH:mm}   —   {dir}"));
        }
        var legacy = LegacyRaceFolder.FindRaceFolders(root).Concat(extraFolders ?? []).Select(Full).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(f => !inRoot.Contains(f))
            .Select(f => new OpenChoice(null, f, $"[Eski program]  {Path.GetFileName(f)}   —   açılınca bu klasörde YBT.db oluşturulur (özgün dosyalar değiştirilmez)   —   {f}"));
        // Revizyon 41: boş / yapılandırılmamış yarış klasörleri (yalnızca kökün doğrudan altı; açılınca kurulum sihirbazı).
        var empty = RaceFolder.FindUnconfiguredFolders(root).Select(Full).Where(f => !inRoot.Contains(f))
            .Select(f => new OpenChoice(null, null, $"[Kurulmamış]  {Path.GetFileName(f)}   —   açılınca bu klasörde YBT.db oluşturulur ve Yarış Kurulum Sihirbazı başlar   —   {f}", f));
        return [.. folders.OrderBy(c => c.Text, StringComparer.CurrentCultureIgnoreCase), .. legacy, .. empty];
    }

    /// <summary>Yarış eski program klasöründen (yerinde) oluşturulmuş mu — yalnızca liste etiketi için.</summary>
    private static bool LegacyConvertedFrom(EventInfo ev)
    {
        try
        {
            string? folder = RaceFolder.FolderOf(ev.Path);
            return folder is not null && Directory.Exists(Path.Combine(folder, RaceFolder.ImportDir, "Eski program"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsUnder(string path, string root) =>
        Full(path).StartsWith(Full(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private async Task ShowOpenEventAsync()
    {
        var extra = new List<string>();
        var d = new FormDialog(Loc.T("Open.Title"), this, 860, "Yarışı Aç");
        d.AddElement(new TextBlock
        {
            Text = $"Yarışlar: {Vm.Paths.RacesRoot}. Liste bu klasördeki yarış klasörlerinden kendiliğinden oluşur; klasör eklenince, silinince ya da " +
                   "adı değişince güncellenir. Eski programın yarış klasörünü bu klasöre kopyalayabilir ya da \"Başka Klasör Seç\" ile açabilirsiniz.",
            TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 0, 0, 8),
        });
        var list = d.AddElement(new ListBox
        {
            Height = 360, Background = (Brush)FindResource("InputBrush"), ItemContainerStyle = (Style)FindResource("CardItem"), Padding = new Thickness(6),
        });
        void Fill(OpenChoice? select = null)
        {
            string? keep = select is null ? (list.SelectedItem as ListBoxItem)?.Tag is OpenChoice cur ? cur.Key : null
                                          : select.Key;
            list.Items.Clear();
            foreach (var c in OpenChoices(extra))
            {
                var item = new ListBoxItem { Content = c.Text, Tag = c, Style = (Style)FindResource("CardItem") };
                list.Items.Add(item);
                if (keep is not null && string.Equals(c.Key, keep, StringComparison.OrdinalIgnoreCase)) list.SelectedItem = item;
            }
            if (list.SelectedItem is null && list.Items.Count > 0) list.SelectedIndex = 0;
        }
        Fill();

        // Pencere açıkken yarış klasöründeki değişiklikler (kopyalama, silme, taşıma, ad değiştirme) kendiliğinden listeye yansır.
        using var watch = RaceListWatcher(() => Dispatcher.BeginInvoke(() => Fill()));

        d.AddExtraButton("Başka Klasör Seç…", () =>
        {
            var pick = new OpenFolderDialog
            {
                Title = "Yarış klasörü (YBT yarışı ya da eski program yarışı)",
                InitialDirectory = Directory.Exists(Vm.Paths.RacesRoot) ? Vm.Paths.RacesRoot : Vm.Paths.Root,
            };
            if (pick.ShowDialog(d) != true) return;
            string folder = Full(pick.FolderName);
            // YBT yarış klasörü (YBT.db) — taşınmış / USB'den kopyalanmış / yedekten geri alınmış olabilir; olduğu yerde açılır.
            if (RaceFolder.DbPathIn(folder) is { } ybtDb)
            {
                var info = EventDatabase.Peek(ybtDb);
                string cls = info is null ? "?" : Loc.T(info.DataClass == DataClass.Sim ? "Class.Sim" : "Class.Real");
                var c = new OpenChoice(ybtDb, null, $"{(info is null ? "[AÇILAMIYOR — kurtarma önerilir]  " : "")}[{cls}]  {info?.Name ?? Path.GetFileName(folder)}   —   {folder}");
                var item = new ListBoxItem { Content = c.Text, Tag = c, Style = (Style)FindResource("CardItem") };
                list.Items.Insert(0, item);
                list.SelectedItem = item;
                d.DialogResult = true;
                return;
            }
            var subFolders = RaceFolder.FindRaceFolders(folder);
            if (subFolders.Count > 0)
            {
                foreach (string sub in subFolders)
                {
                    string db = RaceFolder.DbPathIn(sub)!;
                    var info = EventDatabase.Peek(db);
                    string cls = info is null ? "?" : Loc.T(info.DataClass == DataClass.Sim ? "Class.Sim" : "Class.Real");
                    var c = new OpenChoice(db, null, $"{(info is null ? "[AÇILAMIYOR — kurtarma önerilir]  " : "")}[{cls}]  {info?.Name ?? Path.GetFileName(sub)}   —   {sub}");
                    list.Items.Insert(0, new ListBoxItem { Content = c.Text, Tag = c, Style = (Style)FindResource("CardItem") });
                }
                list.SelectedIndex = 0;
                return;
            }
            if (LegacyRaceFolder.IsRaceFolder(folder))
            {
                extra.Add(folder);
                var linkedEvent = Vm.Paths.ListEvents().FirstOrDefault(e => e.SourceFolder is not null && string.Equals(Full(e.SourceFolder), folder, StringComparison.OrdinalIgnoreCase));
                Fill(linkedEvent is null ? new OpenChoice(null, folder, "") : new OpenChoice(linkedEvent.Path, null, ""));
                d.DialogResult = true;
                return;
            }
            var tcc = Directory.EnumerateFiles(folder, "*" + EventDatabase.Extension, SearchOption.AllDirectories).Take(200).ToList();
            var infos = tcc.Select(EventDatabase.Peek).OfType<EventInfo>().ToList();
            if (infos.Count == 0)
            {
                FormDialog.Info(d, Loc.T("Open.Title"), $"Bu klasörde YBT yarış klasörü ({RaceFolder.DbFileName}), YBT yarış dosyası (*.tcc) ya da eski program yarışı ({LegacyRaceFolder.EventDataFile}) bulunamadı:\n{folder}");
                return;
            }
            foreach (var info in infos)
            {
                string cls = Loc.T(info.DataClass == DataClass.Sim ? "Class.Sim" : "Class.Real");
                var c = new OpenChoice(info.Path, null, $"[Önceki sürüm]  [{cls}]  {info.Name}   —   {info.Path}");
                list.Items.Insert(0, new ListBoxItem { Content = c.Text, Tag = c, Style = (Style)FindResource("CardItem") });
            }
            list.SelectedIndex = 0;
        });
        list.MouseDoubleClick += (_, _) => d.DialogResult = true;
        if (d.ShowDialog() != true || list.SelectedItem is not ListBoxItem { Tag: OpenChoice choice }) return;
        await OpenChoiceAsync(choice);
    }

    /// <summary>
    /// Yarış klasörünü (varsayılan C:\YBT) izler; klasör / YBT.db / EventData.txt eklenince, silinince ya da adı değişince (0,6 sn birleştirerek)
    /// <paramref name="changed"/> çağrılır. İzlenemiyorsa null (liste yine her açılışta yeniden taranır).
    /// </summary>
    internal IDisposable? RaceListWatcher(Action changed)
    {
        string root = Vm.Paths.RacesRoot;
        if (!Directory.Exists(root)) return null;
        try
        {
            var timer = new System.Threading.Timer(_ => changed(), null, Timeout.Infinite, Timeout.Infinite);
            var w = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName,
            };
            void Kick(string path)
            {
                // Yarış klasörlerinin içindeki ReaderData / Backup gibi alt klasörlerde olan değişiklikler listeyi etkilemez.
                string rel = Path.GetRelativePath(root, path);
                string name = Path.GetFileName(path);
                bool relevant = !rel.Contains(Path.DirectorySeparatorChar) || name.Equals(RaceFolder.DbFileName, StringComparison.OrdinalIgnoreCase)
                                || name.Equals(LegacyRaceFolder.EventDataFile, StringComparison.OrdinalIgnoreCase) || rel.Split(Path.DirectorySeparatorChar).Length <= 3 && !name.Contains('.');
                if (relevant) timer.Change(600, Timeout.Infinite);
            }
            w.Created += (_, e) => Kick(e.FullPath);
            w.Deleted += (_, e) => Kick(e.FullPath);
            w.Renamed += (_, e) => Kick(e.FullPath);
            w.Error += (_, _) => timer.Change(600, Timeout.Infinite);
            w.EnableRaisingEvents = true;
            return new WatchHandle(w, timer);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Vm.Log.Warn("Yarış klasörü izlenemiyor; liste yalnızca Yarış Aç açılışında taranır.", ex.Message);
            return null;
        }
    }

    private sealed class WatchHandle(FileSystemWatcher watcher, System.Threading.Timer timer) : IDisposable
    {
        public void Dispose()
        {
            watcher.Dispose();
            timer.Dispose();
        }
    }

    /// <summary>Seçimi açar: yarış klasörü doğrudan; önceki sürüm dosyası klasöre geçirilerek; eski program klasörü dönüştürülerek.</summary>
    internal async Task OpenChoiceAsync(OpenChoice choice)
    {
        if (choice.EventPath is { } path)
        {
            if (RaceFolder.FolderOf(path) is { } raceFolder)
            {
                await OpenRaceFolderAsync(raceFolder, path);
                return;
            }
            await OpenOldVersionEventAsync(path);
            return;
        }
        if (choice.LegacyFolder is { } folder)
        {
            await OpenLegacyFolderAsync(folder);
            return;
        }
        if (choice.UnconfiguredFolder is { } empty)
        {
            if (Vm.Settings.ReadOnly)
            {
                FormDialog.Error(this, "Salt okunur mod açık; boş klasörde yarış oluşturulamaz (Ayarlar → Genel).");
                return;
            }
            if (!FormDialog.Confirm(this, $"Bu klasör boş / yapılandırılmamış:\n{empty}\n\nKlasörde (yerinde) YBT.db oluşturulsun ve Yarış Kurulum Sihirbazı başlatılsın mı?\nKlasördeki mevcut alt klasörler silinmez.")) return;
            await Guard(() => Vm.CreateInFolderAsync(empty));
        }
    }

    /// <summary>
    /// Revizyon 21: önceki sürümün tek dosyalık yarışını yeni yarış klasörüne geçirir (KOPYA; özgün dosya değişmez, silinmez) ve açar.
    /// Salt okunur modda geçirilmez, dosya yerinde açılır.
    /// </summary>
    internal async Task OpenOldVersionEventAsync(string path, bool ask = true)
    {
        if (Vm.Settings.ReadOnly)
        {
            await Guard(() => Vm.OpenEventAsync(path));
            return;
        }
        if (ask && !FormDialog.Confirm(this, $"Bu yarış önceki sürümün tek dosyalık biçiminde:\n{path}\n\nAçılması için {Vm.Paths.RacesRoot} içinde kendi yarış klasörüne " +
                                             "KOPYALANARAK geçirilecek (YBT.db, ReaderData, Export, Import, Backup). Özgün dosya değiştirilmez ve silinmez.\n\nDevam edilsin mi?")) return;
        string target;
        try
        {
            await Vm.CloseEventAsync();
            target = await Task.Run(() => Vm.Paths.MigrateOldEvent(path));
            Vm.Log.Info($"Önceki sürüm yarışı yarış klasörüne geçirildi: {path} → {target} (özgün dosya yerinde).");
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Önceki sürüm yarışı geçirilemedi: " + path, ex.ToString());
            FormDialog.Error(this, "Yarış yeni klasör yapısına geçirilemedi:\n" + path + "\n\n" + ex.Message + "\n\nÖzgün dosya değiştirilmedi.");
            return;
        }
        await OpenRaceFolderAsync(RaceFolder.FolderOf(target)!, target);
    }

    /// <summary>
    /// Revizyon 21: eski program yarış klasörünü açar. Yarış klasörünün (C:\YBT) içindeyse YERİNDE YBT yarış klasörüne dönüştürülür; dışındaysa
    /// önce bütünüyle C:\YBT içine kopyalanır (kaynak değişmez) ve kopya dönüştürülür. Özgün metin dosyalarının kopyası Import\Eski program'da.
    /// Önceki sürümün bu klasöre bağlı tek dosyalık yarışı varsa o açılır (klasöre geçirilerek).
    /// </summary>
    internal async Task<LegacyImportReport?> OpenLegacyFolderAsync(string folder, bool showSummary = true)
    {
        folder = Full(folder);
        // Daha önce aktarılmış klasör (eski yerinde bağlı ya da Revizyon 21: arşive kopyalanarak dönüştürülmüş): kayıtlı YBT yarışı açılır, yeniden kopyalanmaz.
        var linked = Vm.Paths.ListEvents().FirstOrDefault(e => (e.SourceFolder is { Length: > 0 } s && string.Equals(Full(s), folder, StringComparison.OrdinalIgnoreCase)) ||
                                                               (e.Folder is not null && e.MigratedFrom is { } m && string.Equals(Full(m), folder, StringComparison.OrdinalIgnoreCase)));
        if (linked is not null)
        {
            if (linked.Folder is { } lf) await OpenRaceFolderAsync(lf, linked.Path);
            else await OpenOldVersionEventAsync(linked.Path, ask: showSummary);
            await CheckLegacyUpdatesAsync();
            return null;
        }
        var options = Vm.Options;
        var log = Vm.Log;
        var racesRoot = Vm.Paths.RacesRoot;
        LegacyImportReport? report;
        string target = "";
        try
        {
            await Vm.CloseEventAsync();
            report = await OperationProgressWindow.RunAsync(this, "Eski yarış açılıyor", $"{folder}\nTag List, sporcular, mesafeler, parkurlar ve reader verileri YBT'ye aktarılıyor…",
                (p, _) =>
                {
                    string work = folder;
                    if (!IsUnder(folder, racesRoot))
                    {
                        // Yarış klasörü dışındaki eski yarış (ör. Masaüstü, USB): kaynak değişmesin diye önce C:\YBT içine kopyalanır.
                        work = RaceFolder.NewFolder(racesRoot, Path.GetFileName(folder));
                        RaceFolder.CopyTree(folder, work);
                        log.Info($"Eski yarış klasörü yarış klasörüne kopyalandı: {folder} → {work} (kaynak değiştirilmedi).");
                    }
                    target = Path.Combine(work, RaceFolder.DbFileName);
                    var imported = EventRuntime.CreateFromLegacyFolder(work, target, log, options, p);
                    if (!string.Equals(work, folder, StringComparison.OrdinalIgnoreCase))
                    {
                        using var db = EventDatabase.Open(target);
                        db.SetSetting(EventDatabase.MigratedFromKey, folder);   // aynı kaynak yeniden seçilirse bu yarış açılır
                    }
                    return imported;
                });
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Eski yarış aktarılamadı: " + folder, ex.ToString());
            FormDialog.Error(this, "Eski yarış açılamadı:\n" + folder + "\n\n" + ex.Message + "\n\nEski dosyalar silinmedi; yarım kalan veritabanı (varsa) yarışın Backup klasöründe. Ayrıntılar hata kayıtlarında.");
            return null;
        }
        await Guard(() => Vm.OpenEventAsync(target));
        Vm.SetStatus($"Eski yarış açıldı: {report.Athletes:N0} sporcu, {report.Races} mesafe, {report.Passes?.Added ?? 0:N0} geçiş.");
        if (showSummary) ShowLegacyImportSummary(report);
        return report;
    }


    /// <summary>Açık yarış eski klasörden oluşturulduysa klasördeki yeni / değişmiş ham reader dosyalarını sorar ve onayla işler.</summary>
    internal async Task CheckLegacyUpdatesAsync()
    {
        if (Rt is not { ReadOnly: false } rt || rt.LegacySource is null) return;
        List<string> files;
        try
        {
            files = await Task.Run(rt.FindNewLegacyReaderFiles);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Vm.Log.Warn("Eski yarış klasörü taranamadı: " + rt.LegacySource, ex.Message);
            return;
        }
        if (files.Count == 0) return;
        string names = string.Join("\n", files.Take(12).Select(f => "• " + Path.GetRelativePath(rt.LegacySource, f))) + (files.Count > 12 ? $"\n… (+{files.Count - 12})" : "");
        if (!FormDialog.Confirm(this, $"Yarış klasöründe yeni ya da değişmiş {files.Count} ham reader dosyası bulundu:\n\n{names}\n\nBu yarışa işlensin mi? (Aynı ham kayıtlar tekrar eklenmez.)")) return;
        var result = await OperationProgressWindow.RunAsync(this, "Yeni reader dosyaları", rt.LegacySource, (p, _) => rt.ImportNewLegacyReaderFiles(files, p));
        Vm.SetStatus(FslsSummary(result, oneLine: true));
        FormDialog.Info(this, "Yeni reader dosyaları işlendi", FslsSummary(result, oneLine: false));
    }

    internal static string LegacySummary(LegacyImportReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Klasör: {r.Folder}").AppendLine();
        sb.AppendLine($"Mesafe {r.Races}, nokta {r.Points}, sporcu {r.Athletes:N0}, Tag List chip {r.Chips:N0}, durum (DNS / DNF / DQ) {r.StatusSet:N0}.");
        if (r.Passes is { } p) sb.AppendLine($"Ham reader verisi: {p.Files.Select(f => f.FileName).Distinct().Count()} dosya, {p.Reads:N0} okuma, {p.Added:N0} eklendi, {p.Duplicates:N0} mükerrer atlandı, {p.Unknown:N0} bilinmeyen chip.");
        sb.AppendLine().AppendLine("Bulunan: " + string.Join(", ", r.Found));
        if (r.Missing.Count > 0) sb.AppendLine("EKSİK: " + string.Join(", ", r.Missing));
        if (r.Skipped.Count > 0) sb.AppendLine("Ham veri olarak işlenmeyen: " + string.Join(", ", r.Skipped));
        if (r.Other.Count > 0) sb.AppendLine("Tanınmayan (dokunulmadı): " + string.Join(", ", r.Other.Take(10)) + (r.Other.Count > 10 ? " …" : ""));
        if (r.Passes is { UnmatchedPoints.Count: > 0 } pp) sb.AppendLine("Eşleşmeyen noktalar: " + string.Join("; ", pp.UnmatchedPoints.Take(6)));
        if (r.Passes is { Unsupported.Count: > 0 } pu) sb.AppendLine("FSLS olmayan dosyalar: " + string.Join(", ", pu.Unsupported.Take(10)));
        if (r.Comparison is { } c)
        {
            sb.AppendLine().AppendLine($"Eski sonuçlarla karşılaştırma (QuickExport.csv, {c.OldRows:N0} satır): Gun Time {c.GunSame:N0} / {c.Compared:N0} aynı (±1 sn), {c.GunDifferent} farklı; " +
                                       $"Mat Time {c.MatSame:N0} aynı, {c.MatDifferent:N0} farklı; eski listede olup YBT'de süresi olmayan {c.MissingHere}.");
            foreach (string e in c.Examples.Take(6)) sb.AppendLine("  " + e);
        }
        if (r.Notes.Count > 0)
        {
            sb.AppendLine().AppendLine("Notlar:");
            foreach (string n in r.Notes.Take(12)) sb.AppendLine("• " + n);
        }
        if (r.Passes is { Unassigned: > 0 } pa) sb.AppendLine($"Hiçbir noktaya güvenle atanamayan {pa.Unassigned:N0} ham okuma saklandı (sonuca girmedi; Sistem Uyarıları / hata kayıtları).");
        return sb.AppendLine().Append("Hiçbir dosya silinmedi; eski programın özgün dosyaları değiştirilmedi (ayrıca kopyaları yarışın Import\\Eski program klasöründe). " +
                                      "Sonraki açılışlarda YBT.db kullanılır; ReaderData'ya eklenen dosyalar kendiliğinden işlenir.").ToString();
    }
}
