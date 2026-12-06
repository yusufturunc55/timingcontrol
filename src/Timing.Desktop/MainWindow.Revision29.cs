using Timing.App;
using Timing.App.Processing;
using Timing.Protocol;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 29: YBT Kontrol ekranı. Yarış açılınca veri bütünlüğü ARKA PLANDA denetlenir (yalnızca okur); pencere yalnızca dikkat gereken
/// durumda açılır (çözülemeyen hata, açılışta yapılan otomatik düzeltme ya da onay bekleyen düzeltme). Her şey yolundaysa gereksiz pencere yok.
/// Veri menüsünden her zaman açılabilir.
/// </summary>
public partial class MainWindow
{
    /// <summary>YBT Kontrol ekranını açar (açıksa öne getirir).</summary>
    internal ControlCenterWindow ShowControlCenter() => OpsWindows.ShowSingle(ControlCenterWindow.Key, () => new ControlCenterWindow(this));

    /// <summary>Tanılama / test: açılış denetiminin sonucu (yarış başına son).</summary>
    internal IntegrityReport? LastOpenIntegrity { get; private set; }

    private void ScheduleIntegrityCheck(EventRuntime runtime)
    {
        LastOpenIntegrity = null;
        if (runtime.DataClass != DataClass.Real) return;   // simülasyon yarışında açılış penceresi yok (menüden açılabilir)
        _ = Task.Run(() => RaceIntegrity.Run(runtime)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(runtime, Rt)) return;   // bu arada başka yarış açıldı
            if (t.Exception is { } ex)
            {
                runtime.LogError("Açılış veri denetimi tamamlanamadı (veri değişmedi)", ex.GetBaseException());
                return;
            }
            var report = t.Result;
            LastOpenIntegrity = report;
            runtime.LogInfo($"Açılış veri denetimi: {report.Problems} çözülemeyen hata, {report.Warnings} uyarı, otomatik düzeltme {report.AutoFixed}" +
                            (report.Processing is { Pending: true } ? ", onay bekleyen düzeltme var" : "") + ".");
            if (!report.NeedsAttention) return;
            ShowControlCenter().ShowReport(report);
        }), TaskScheduler.Default);
    }
}
