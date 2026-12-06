using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Timing.App;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 15-B: reader saatlerinin senkronizasyon durumu. Canlı okumalarda reader saati bu bilgisayarın saatiyle karşılaştırılır;
/// bağlantısı olmayan (dosyayla gelen) reader'lar için fark elle kaydedilir. Okuma zamanları hiçbir durumda değiştirilmez.
/// </summary>
public sealed class ClockSyncWindow : FormDialog
{
    public sealed record ClockRow(int ReaderId, string Reader, string Point, string Computer, string State, string Offset, string Source, string Checked);

    private readonly EventRuntime _rt;
    private readonly DataGrid _grid;
    private readonly List<ClockRow> _rows = [];

    private static bool En => Loc.Instance.Language == "en";
    private static string L(string tr, string en) => En ? en : tr;

    public ClockSyncWindow(EventRuntime rt, Window owner)
        : base(L("Saat Senkronizasyonu", "Clock Synchronization"), owner, 980, L("Kapat", "Close"), showCancel: false)
    {
        _rt = rt;
        AddNote(L($"Referans: bu bilgisayarın saati. Canlı bağlı reader'larda fark her chip okumasında ölçülür (en az {ClockSyncTracker.MinSamples} okuma); " +
                  $"±{ClockSyncTracker.Tolerance.TotalSeconds:0.0} sn içi \"Doğrulandı\" sayılır. Bağlantısı olmayan (Start / TP dosyası sonradan gelen) reader'ların farkı " +
                  "ölçülemez: sahada reader saati referans saatle karşılaştırılıp \"Elle Doğrula\" ile kaydedilmelidir. Okuma zamanları hiçbir durumda değiştirilmez.",
                  $"Reference: this computer's clock. Live readers are measured on every chip read; within ±{ClockSyncTracker.Tolerance.TotalSeconds:0.0} s counts as verified. " +
                  "Offline readers must be verified manually. Read times are never changed."));
        _grid = AddElement(MakeGrid(_rows,
            (L("READER", "READER"), nameof(ClockRow.Reader), 130, false),
            (L("NOKTA", "POINT"), nameof(ClockRow.Point), 90, false),
            (L("BİLGİSAYAR", "COMPUTER"), nameof(ClockRow.Computer), 120, false),
            (L("DURUM", "STATUS"), nameof(ClockRow.State), 130, false),
            (L("FARK", "OFFSET"), nameof(ClockRow.Offset), 80, true),
            (L("DAYANAK", "BASIS"), nameof(ClockRow.Source), double.NaN, false),
            (L("SON ELLE DOĞRULAMA", "LAST MANUAL CHECK"), nameof(ClockRow.Checked), 150, false)));
        _grid.SelectionMode = DataGridSelectionMode.Single;
        _grid.Margin = new Thickness(0, 10, 0, 0);
        AddExtraButton(L("Elle Doğrula…", "Verify Manually…"), () => VerifySelected());
        Refresh();
    }

    public static string StateText(ReaderClockStatus s) => s.State switch
    {
        ClockState.Verified => L("Doğrulandı", "Verified"),
        ClockState.Drift => L($"⚠ Saat farkı {ClockSyncTracker.OffsetText(s.Offset)}", $"⚠ Offset {ClockSyncTracker.OffsetText(s.Offset)}"),
        ClockState.Simulation => L("Simülasyon", "Simulation"),
        _ => L("⚠ Doğrulanmadı", "⚠ Not verified"),
    };

    private void Refresh()
    {
        var readers = _rt.Readers.Select(r => r.Config).ToDictionary(r => r.Id);
        var points = _rt.Engine.Points.ToDictionary(p => p.Id, p => p.Name);
        _rows.Clear();
        foreach (var s in _rt.GetClockStatuses())
        {
            var c = readers[s.ReaderId];
            _rows.Add(new ClockRow(s.ReaderId, s.ReaderName, points.GetValueOrDefault(c.PointId, "—"),
                OpsStatus.ComputerLabel(_rt, c) is { Length: > 0 } pc ? pc : L("tanımlanmadı", "not set"), StateText(s), ClockSyncTracker.OffsetText(s.Offset), s.Source,
                s.LastCheck is { } k ? k.CheckedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) + " · " + ClockSyncTracker.OffsetText(TimeSpan.FromMilliseconds(k.OffsetMs)) : "—"));
        }
        _grid.Items.Refresh();
    }

    internal IReadOnlyList<ClockRow> RowsForDiagnostics => _rows;

    private void VerifySelected()
    {
        if (_grid.SelectedItem is not ClockRow row)
        {
            Error(this, L("Önce tablodan bir reader seçin.", "Select a reader first."));
            return;
        }
        var d = new FormDialog(L($"Elle Saat Doğrulaması — {row.Reader}", $"Manual Clock Check — {row.Reader}"), this, 460);
        d.AddNote(L("Reader saati − referans saat (saniye; + = reader ileride). Ör. 0,00 ya da -1,25. Okuma zamanları değiştirilmez; yalnızca kayıt tutulur.",
                    "Reader clock − reference clock in seconds (+ = reader ahead). Read times are not changed."));
        var offset = d.AddText(L("FARK (sn)", "OFFSET (s)"), "0,00");
        var method = d.AddText(L("YÖNTEM", "METHOD"), L("Referans saatle karşılaştırma", "Compared with reference clock"));
        var note = d.AddText(L("NOT", "NOTE"), "");
        d.Validate = () =>
        {
            if (!double.TryParse(offset.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds))
            {
                return L("Fark saniye olarak yazılmalı (ör. 0,25).", "Offset must be seconds (e.g. 0.25).");
            }
            _rt.AddClockCheck(row.ReaderId, TimeSpan.FromSeconds(seconds), method.Text, note.Text);
            return null;
        };
        if (d.ShowDialog() == true) Refresh();
    }

    internal void VerifyForDiagnostics(int readerId, TimeSpan offset, string note)
    {
        _rt.AddClockCheck(readerId, offset, L("Referans saatle karşılaştırma", "Compared with reference clock"), note);
        Refresh();
    }
}

public partial class MainWindow
{
    /// <summary>
    /// Revizyon 15-B: Veri → Geçiş dosyası içe aktar. Çevrimdışı Start / TP reader'ının (ya da saha bilgisayarının) kaydı
    /// sonradan yüklenir; reader seçimi okumaların hangi noktaya ait olduğunu belirler. Özgün zamanlar korunur, mükerrer satır eklenmez.
    /// </summary>
    private async Task ShowPassImportAsync()
    {
        var rt = Rt!;
        var points = rt.Engine.Points.ToDictionary(p => p.Id);
        var readers = ImportableReaders(rt);
        if (readers.Count == 0)
        {
            FormDialog.Error(this, En ? "No Start / TP reader is assigned. Add the field reader in Reader Management first. (Finish is the main PC and is read live.)"
                                      : "Start ya da TP noktasına atanmış reader yok. Önce Reader Yönetimi'nden saha reader'ını (ör. Start-Saha) ekleyip noktasını seçin. (Finish ana makinedir; canlı okunur.)");
            return;
        }
        var d = new FormDialog(En ? "Import Pass File (offline)" : "Geçiş Dosyası İçe Aktar (çevrimdışı)", this, 560, En ? "Import" : "İçe Aktar");
        d.AddNote(En
            ? "For Start / TP readers without a live connection (e.g. a Start without internet). Finish is the main PC and is not listed. Accepted: IPICO raw lines or this program's raw read CSV. Original reader times are kept; lines already stored for the reader are skipped."
            : "Canlı bağlantısı olmayan Start / TP reader'ları içindir (ör. internetsiz Start noktası). Finish ana makinedir ve listede yer almaz. Kabul edilen: IPICO ham satırları ya da bu programın \"Ham okumaları dışa aktar\" CSV dosyası. " +
              "Reader'ın özgün geçiş zamanları korunur; bu reader için zaten kayıtlı satırlar tekrar eklenmez. Mat Time, F.Lap ve ara süreler kendiliğinden hesaplanır.");
        var reader = d.AddCombo(En ? "READER (determines the point)" : "READER (noktayı belirler)",
            readers.Select(r => ($"{r.Name} — {points[r.PointId].Name} ({KindLabel(points[r.PointId].Kind)}) · {(OpsStatus.ComputerLabel(rt, r) is { Length: > 0 } pc ? pc : (En ? "computer not set" : "bilgisayar tanımlanmadı"))}", (object?)r.Id)),
            readers[0].Id);
        var file = d.AddText(En ? "FILE" : "DOSYA", "");
        d.AddExtraButton(En ? "Browse…" : "Gözat…", () =>
        {
            var open = new OpenFileDialog { Filter = (En ? "Reader files" : "Reader dosyaları") + " (*.txt;*.csv;*.log)|*.txt;*.csv;*.log|*.*|*.*" };
            if (open.ShowDialog(d) == true) file.Text = open.FileName;
        });
        d.Validate = () => File.Exists(file.Text.Trim()) ? null : (En ? "Choose an existing file." : "Var olan bir dosya seçin.");
        if (d.ShowDialog() != true || reader.SelectedValue is not int readerId) return;
        string path = file.Text.Trim();
        var result = await OperationProgressWindow.RunAsync(this, En ? "Import Pass File" : "Geçiş Dosyası İçe Aktar", Path.GetFileName(path),
            (p, _) => rt.ImportPassFile(path, readerId, p));
        Vm.SetStatus(PassImportSummary(result, oneLine: true));
        FormDialog.Info(this, En ? "Pass file imported" : "Geçiş dosyası içe aktarıldı", PassImportSummary(result, oneLine: false));
    }

    /// <summary>
    /// Çevrimdışı dosya içe aktarılabilecek reader'lar: Start / TP noktalarına atanmış olanlar. Ana Finish ana makinedir (canlı okunur),
    /// listelenmez. Revizyon 31: diğer Finish ölçüm noktalarının reader'ları saha bilgisayarına bağlı olabilir; listelenir.
    /// </summary>
    internal static List<ReaderConfig> ImportableReaders(EventRuntime rt)
    {
        var points = rt.Engine.Points.ToDictionary(p => p.Id);
        int mainFinish = rt.MainFinish?.Id ?? 0;
        return [.. rt.Readers.Select(r => r.Config).Where(r => points.TryGetValue(r.PointId, out var p) && p.Id != mainFinish)
            .OrderBy(r => points[r.PointId].SortOrder).ThenBy(r => r.Name)];
    }

    private static string KindLabel(PointKind kind) => kind switch { PointKind.Start => "Start", PointKind.Finish => "Finish", _ => "TP" };

    internal static string PassImportSummary(PassFileImportResult r, bool oneLine)
    {
        string head = $"{r.Record.FileName}: {r.Added:N0} yeni okuma eklendi, {r.Duplicates:N0} mükerrer atlandı, {r.Skipped:N0} satır chip okuması değil.";
        if (oneLine) return head;
        string range = r.FirstTime is DateTime f && r.LastTime is DateTime l ? $"\nZaman aralığı (reader saati): {TimeFormat.DateClock(f)} – {TimeFormat.DateClock(l)}" : "";
        return head + range + (r.Warnings.Count > 0 ? "\n\n" + string.Join("\n", r.Warnings.Select(w => "• " + w)) : "")
            + "\n\nHam satırlar ve özgün reader zamanları olduğu gibi saklandı; sonuçlar yeniden hesaplandı.";
    }
}
