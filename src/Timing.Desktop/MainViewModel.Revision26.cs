using Timing.App;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 26: YBT Asistan ile ana görünüm arasındaki bağ — etkin tahmini geçişleri Geçiş Süreleri'ne yükler, tahminler değişince
/// satırları yeniler, gerçek veri gelen tahminleri belirli aralıklarla "gerçek veriyle değiştirildi" yapar ve kullanıcıyı bilgilendirir.
/// Tahminler ham okuma / resmi süre değildir; sonuç motoruna verilmez.
/// </summary>
public sealed partial class MainViewModel
{
    private volatile bool _estimatesDirty;
    private volatile string? _assistantNotice;
    private DateTime _lastRealDataCheck;
    private DateTime _lastConflictCheck;

    /// <summary>Asistan bir bildirim yaptığında (ör. gerçek veri tahminin yerini aldı).</summary>
    public event Action<string>? AssistantNotice;

    private void AttachAssistant(EventRuntime runtime)
    {
        runtime.Assistant.EstimatesChanged += () => _estimatesDirty = true;
        runtime.Assistant.Notice += message => _assistantNotice = message;
        runtime.ManualPassesChanged += () => _estimatesDirty = true;   // Revizyon 34: manuel geçiş / düzeltme / geri alma
    }

    private static Dictionary<(int, int), EstimatedPass> LoadEstimates(EventRuntime runtime)
    {
        var map = new Dictionary<(int, int), EstimatedPass>();
        try
        {
            foreach (var e in runtime.Db.GetEstimates(activeOnly: true)) map[(e.AthleteId, e.PointId)] = e;
        }
        catch (Exception ex)
        {
            runtime.LogError("Tahmini geçişler okunamadı", ex);
        }
        return map;
    }

    /// <summary>
    /// Revizyon 34: etkin manuel geçiş / düzeltme bilgileri (sporcu, nokta) → son kayıt. Geçiş Süreleri ipucunda kaynak, neden, tarih ve
    /// onaylayan gösterilir. Revizyon 34 öncesi manuel zamanlar bilgi olmadan (yalnızca not) gösterilir.
    /// </summary>
    private static Dictionary<(int, int), ManualEntryRecord> LoadManualInfo(EventRuntime runtime)
    {
        var map = new Dictionary<(int, int), ManualEntryRecord>();
        try
        {
            foreach (var m in runtime.Db.GetManualEntries())
            {
                if (m.Cancelled || runtime.Engine.FindByBib(m.Bib) is not { } a) continue;
                map[(a.Id, m.PointId)] = m;
            }
        }
        catch (Exception ex)
        {
            runtime.LogError("Manuel geçiş bilgileri okunamadı", ex);
        }
        return map;
    }

    private void TickAssistant(EventRuntime runtime)
    {
        // Revizyon 34: manuel geçişin noktasına sonradan farklı gerçek okuma geldiyse kullanıcıya bildirilir (5 sn'de bir).
        if (AthleteRow.ManualInfo.Count > 0 && DateTime.UtcNow - _lastConflictCheck > TimeSpan.FromSeconds(5))
        {
            _lastConflictCheck = DateTime.UtcNow;
            try
            {
                if (runtime.CheckManualConflicts() is { } conflict) _assistantNotice = conflict;
            }
            catch (Exception ex)
            {
                runtime.LogError("Manuel / gerçek çakışma kontrolü başarısız", ex);
            }
        }
        // Gerçek veri kontrolü: yalnızca etkin tahmin varken, 5 sn'de bir.
        if (AthleteRow.Estimates.Count > 0 && DateTime.UtcNow - _lastRealDataCheck > TimeSpan.FromSeconds(5))
        {
            _lastRealDataCheck = DateTime.UtcNow;
            try
            {
                runtime.Assistant.CheckRealData();
            }
            catch (Exception ex)
            {
                runtime.LogError("Asistan gerçek veri kontrolü başarısız", ex);
            }
        }
        if (_estimatesDirty)
        {
            _estimatesDirty = false;
            var old = AthleteRow.Estimates;
            var now = LoadEstimates(runtime);
            AthleteRow.Estimates = now;
            var oldManual = AthleteRow.ManualInfo;
            var nowManual = LoadManualInfo(runtime);
            AthleteRow.ManualInfo = nowManual;
            var touched = old.Keys.Concat(now.Keys).Concat(oldManual.Keys).Concat(nowManual.Keys).Select(k => k.Item1).ToHashSet();
            foreach (int id in touched)
            {
                if (_rowsById.TryGetValue(id, out var row)) row.Update(row.R);
            }
        }
        if (_assistantNotice is { } note)
        {
            _assistantNotice = null;
            SetStatus(note);
            AssistantNotice?.Invoke(note);
        }
    }
}
