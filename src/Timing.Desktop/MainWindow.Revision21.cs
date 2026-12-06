using System.IO;
using System.Text;
using System.Windows;
using Timing.App;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 21: yarış klasörü (YBT.db) — klasör açma ve bozuk veritabanı kurtarma, sonuç kesinleştirme, kesinleştirilmiş yarışta yeni
/// ReaderData dosyaları için onay. ReaderData klasörünün izlenmesi ve işlenmesi <see cref="EventRuntime"/> içindedir (elle yenileme yok).
/// </summary>
public partial class MainWindow
{
    /// <summary>Onayı sorulmuş (kabul ya da ret) bekleyen dosyalar: güvenlik taramasında aynı dosya için tekrar sorulmaz.</summary>
    private readonly HashSet<string> _pendingAsked = new(StringComparer.OrdinalIgnoreCase);
    private bool _pendingDialogOpen;

    /// <summary>Tanılama sırasında kalıcı pencere açılmaz.</summary>
    internal bool SuppressReaderDataPrompts { get; set; }

    private void OnRuntimeAttached(EventRuntime runtime)
    {
        _pendingAsked.Clear();
        runtime.ReaderDataPending += files => Dispatcher.BeginInvoke(() => OnReaderDataPending(runtime, files));
        runtime.FolderProblemChanged += problem => Dispatcher.BeginInvoke(() => OnFolderProblem(runtime, problem));
        ScheduleIntegrityCheck(runtime);   // Revizyon 29: arka planda veri denetimi; yalnızca dikkat gerekirse YBT Kontrol açılır
        ScheduleSetupWizard(runtime);      // Revizyon 41: kurulumu yarım kalmış yarışta sihirbaz kaldığı adımdan açılır
    }

    private bool _folderDialogOpen;

    /// <summary>
    /// Revizyon 21: açık yarışın klasörü silindi / taşındı. Veritabanı açık ve güvende; klasöre yazma durdurulur, canlı ham kayıtlar yarış arşivi
    /// dışındaki geçici klasöre yazılır. Kullanıcı klasörü geri getirip onarabilir ya da güvenli bir kopyasını başka yere kaydedebilir.
    /// Yeni boş klasör sessizce oluşturulmaz.
    /// </summary>
    private void OnFolderProblem(EventRuntime runtime, string? problem)
    {
        if (!ReferenceEquals(runtime, Rt)) return;
        if (problem is null)
        {
            Vm.SetStatus("Yarış klasörüne yeniden erişiliyor: " + runtime.RaceFolderPath);
            return;
        }
        Vm.SetStatus("YARIŞ KLASÖRÜ SORUNU: " + problem, isError: true);
        if (SuppressReaderDataPrompts || _folderDialogOpen) return;
        _folderDialogOpen = true;
        try
        {
            var d = new FormDialog("Yarış klasörü bulunamadı", this, 640, Loc.T("Dlg.Close"), showCancel: false);
            d.AddElement(new System.Windows.Controls.TextBlock
            {
                Text = problem + "\n\nYarış verileri açık veritabanında güvende; klasöre yazma durduruldu. Yeni gelen canlı ham kayıtlar kaybolmasın diye geçici olarak " +
                       $"şuraya yazılıyor (yarış arşivinin dışında):\n{runtime.FolderTempPath}\n\n" +
                       "• Klasörü geri getirdiyseniz (ör. Geri Dönüşüm Kutusu'ndan) \"Klasörü Onar\" ile eksikler veritabanından yeniden yazılır.\n" +
                       "• \"Güvenli Kopya Kaydet\" yarışın tutarlı bir kopyasını seçtiğiniz yere yeni bir yarış klasörü olarak kaydeder.\n" +
                       "Program kendiliğinden yeni / boş bir yarış klasörü oluşturmaz.",
                TextWrapping = TextWrapping.Wrap,
            });
            d.AddExtraButton("Klasörü Onar", () =>
            {
                try
                {
                    runtime.RepairRaceFolder();
                    FormDialog.Info(d, "Yarış klasörü", "Yarış klasörü onarıldı: " + runtime.RaceFolderPath);
                    d.DialogResult = true;
                }
                catch (Exception ex)
                {
                    Vm.Log.Error("Yarış klasörü onarılamadı", ex.ToString());
                    FormDialog.Error(d, ex.Message);
                }
            });
            d.AddExtraButton("Güvenli Kopya Kaydet…", () =>
            {
                var pick = new Microsoft.Win32.OpenFolderDialog { Title = "Yarışın güvenli kopyası için üst klasör", InitialDirectory = Vm.Paths.RacesRoot };
                if (pick.ShowDialog(d) != true) return;
                try
                {
                    string copy = runtime.SaveSafeCopy(pick.FolderName);
                    FormDialog.Info(d, "Güvenli kopya", $"Yarışın güvenli kopyası kaydedildi:\n{Path.GetDirectoryName(copy)}\n\nBu kopyayı Yarış Aç ile açabilirsiniz (açık yarış değişmedi).");
                }
                catch (Exception ex)
                {
                    Vm.Log.Error("Güvenli kopya kaydedilemedi", ex.ToString());
                    FormDialog.Error(d, ex.Message);
                }
            });
            d.ShowDialog();
        }
        finally
        {
            _folderDialogOpen = false;
        }
    }

    private async void OnReaderDataPending(EventRuntime runtime, IReadOnlyList<string> files)
    {
        if (SuppressReaderDataPrompts || _pendingDialogOpen || !ReferenceEquals(runtime, Rt)) return;
        var fresh = files.Where(f => !_pendingAsked.Contains(f)).ToList();
        if (fresh.Count == 0) return;
        foreach (string f in fresh) _pendingAsked.Add(f);
        _pendingDialogOpen = true;
        try
        {
            string names = string.Join("\n", files.Take(12).Select(f => "• " + f)) + (files.Count > 12 ? $"\n… (+{files.Count - 12})" : "");
            if (!FormDialog.Confirm(this, $"Sonuçlar kesinleştirilmiş, ancak ReaderData klasöründe yeni ya da değişmiş {files.Count} dosya bulundu:\n\n{names}\n\n" +
                                          "İşlensin mi? Sonuçlar değişebilir. (Aynı ham kayıtlar tekrar eklenmez; \"Hayır\" derseniz dosyalar olduğu gibi kalır.)")) return;
            var result = await OperationProgressWindow.RunAsync(this, "ReaderData işleniyor", runtime.ReaderDataPath ?? "", (p, _) => runtime.ScanReaderData(allowWhenFinal: true, progress: p));
            Vm.SetStatus(ReaderDataSummary(result, oneLine: true));
            FormDialog.Info(this, "ReaderData işlendi", ReaderDataSummary(result, oneLine: false));
        }
        catch (Exception ex)
        {
            Vm.Log.Error("ReaderData işlenemedi", ex.ToString());
            FormDialog.Error(this, "ReaderData işlenemedi:\n" + ex.Message);
        }
        finally
        {
            _pendingDialogOpen = false;
        }
    }

    private Task ToggleResultsFinalAsync()
    {
        if (Rt is not { ReadOnly: false } rt) return Task.CompletedTask;
        if (rt.RaceFolderPath is null)
        {
            FormDialog.Info(this, "Sonuçları Kesinleştir", "Bu yarış eski tek dosyalık biçimde (*.tcc); kesinleştirme yalnızca yarış klasöründeki (YBT.db) yarışlarda kullanılır.");
            return Task.CompletedTask;
        }
        if (rt.ResultsFinal)
        {
            if (!FormDialog.Confirm(this, "Sonuç kesinleştirmesi kaldırılsın mı?\n\nReaderData klasörüne gelen yeni dosyalar yeniden onaysız, kendiliğinden işlenir.")) return Task.CompletedTask;
            rt.SetResultsFinal(false);
            _pendingAsked.Clear();
            rt.RequestReaderDataScan(TimeSpan.Zero);
            Vm.SetStatus("Sonuç kesinleştirmesi kaldırıldı.");
        }
        else
        {
            if (!FormDialog.Confirm(this, "Sonuçlar kesinleştirilsin mi?\n\nBundan sonra ReaderData klasörüne gelen yeni dosyalar algılanır ama onayınız olmadan işlenmez " +
                                          "(sonuçlar değişmez). Canlı reader bağlantıları ve elle düzeltmeler etkilenmez. QuickExport.csv güncellenir.")) return Task.CompletedTask;
            rt.SetResultsFinal(true);
            Vm.SetStatus("Sonuçlar kesinleştirildi.");
        }
        return Task.CompletedTask;
    }

    /// <summary>Yarış klasörünü açar; veritabanı açılamazsa (bozuk) kurtarma önerir.</summary>
    internal async Task OpenRaceFolderAsync(string folder, string dbPath)
    {
        Exception? failure = null;
        try
        {
            await Vm.OpenEventAsync(dbPath);
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        if (failure is null)
        {
            // Revizyon 23: daha önce dönüştürülmüş eski yarış açılırken yeni kurallarla yeniden işlendiyse kısa özet.
            if (Rt?.LastLegacyUpgrade is { } upgrade) ShowLegacyUpgradeSummary(upgrade);
            await CheckLegacyUpdatesAsync();
            return;
        }
        Vm.Log.Error("Yarış klasörü açılamadı: " + folder, failure.ToString());
        if (failure is RaceLockedException || Vm.Settings.ReadOnly || !File.Exists(dbPath) && !File.Exists(Path.Combine(folder, RaceFolder.EventDataFile)))
        {
            FormDialog.Error(this, "Yarış açılamadı:\n" + folder + "\n\n" + failure.Message);
            return;
        }
        if (!FormDialog.Confirm(this, $"Yarış veritabanı açılamadı:\n{dbPath}\n\n{failure.Message}\n\nKurtarma yapılsın mı?\n\n" +
                                      "• Bozuk veritabanı SİLİNMEZ, Backup klasörüne taşınır.\n• Önce Backup'taki en yeni sağlam yedek kullanılır; yoksa yarış EventData / Contestants / TagMap " +
                                      "ve ReaderData dosyalarından yeniden kurulur.\n• Kurtarılamayan bilgiler raporlanır.")) return;
        RecoveryReport report;
        try
        {
            var options = Vm.Options;
            var log = Vm.Log;
            report = await OperationProgressWindow.RunAsync(this, "Yarış kurtarılıyor", folder, (p, _) => EventRuntime.RecoverFolder(folder, log, options, p));
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Kurtarma başarısız: " + folder, ex.ToString());
            FormDialog.Error(this, "Kurtarma başarısız:\n" + ex.Message + "\n\nBozuk veritabanı Backup klasöründe korunuyor. Ayrıntılar hata kayıtlarında.");
            return;
        }
        await Guard(() => Vm.OpenEventAsync(report.DbPath));
        FormDialog.Info(this, "Kurtarma raporu", RecoverySummary(report));
    }

    internal static string RecoverySummary(RecoveryReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Klasör: {r.Folder}");
        sb.AppendLine($"Kaynak: {(r.FromBackup is null ? "metin dosyaları (EventData / Contestants / TagMap) + ReaderData" : Path.GetFileName(r.FromBackup) + " + ReaderData")}");
        sb.AppendLine($"Bozuk veritabanı (silinmedi): {r.DamagedCopy}").AppendLine();
        sb.AppendLine($"Sporcu {r.Athletes:N0}, mesafe {r.Races}, ham kayıt {r.RawReads:N0}.");
        if (r.ReaderData is { } s) sb.AppendLine(ReaderDataSummary(s, oneLine: true));
        if (r.Lost.Count > 0)
        {
            sb.AppendLine().AppendLine("KURTARILAMAYAN:");
            foreach (string l in r.Lost) sb.AppendLine("• " + l);
        }
        if (r.Notes.Count > 0)
        {
            sb.AppendLine().AppendLine("Notlar:");
            foreach (string n in r.Notes.Take(12)) sb.AppendLine("• " + n);
        }
        return sb.ToString();
    }

    internal static string ReaderDataSummary(ReaderDataScanResult r, bool oneLine)
    {
        string head = $"ReaderData: {r.FileCount} dosya, {r.Reads:N0} okuma, {r.Added:N0} eklendi, {r.Duplicates:N0} mükerrer atlandı, {r.Unknown:N0} bilinmeyen chip" +
                      (r.Unassigned > 0 ? $", {r.Unassigned:N0} atanamayan" : "") + (r.SameContent.Count > 0 ? $", {r.SameContent.Count} aynı içerikli kopya okunmadı" : "") + ".";
        if (oneLine) return head;
        var sb = new StringBuilder(head).AppendLine().AppendLine();
        foreach (var f in r.Files.Take(20))
        {
            sb.AppendLine($"• {f.FileName} — {f.PointName}: {f.Reads:N0} okuma, {f.Added:N0} eklendi, {f.Duplicates:N0} mükerrer" + (f.Problem is null ? "" : $" — {f.Problem}"));
        }
        if (r.Files.Count > 20) sb.AppendLine($"… (+{r.Files.Count - 20})");
        if (r.Unsupported.Count > 0) sb.AppendLine().AppendLine("Ham reader verisi olmayan dosyalar: " + string.Join(", ", r.Unsupported.Take(10)));
        if (r.Warnings.Count > 0)
        {
            sb.AppendLine().AppendLine("Uyarılar:");
            foreach (string w in r.Warnings.Take(10)) sb.AppendLine("• " + w);
        }
        if (r.Unassigned > 0) sb.AppendLine().AppendLine("Atanamayan ham satırlar silinmedi; Sistem Uyarıları'nda ve hata kayıtlarında ayrıntılı.");
        return sb.ToString();
    }
}
