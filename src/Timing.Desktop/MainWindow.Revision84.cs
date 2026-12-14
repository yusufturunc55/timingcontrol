using System.Windows;
using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 84: YARIŞ START düğmesinin sağındaki küçük kırmızı "Yarışı Sıfırla" düğmesi (başlamış yarış yokken pasif) ve fiziksel START
/// (reader zaman damgası) kabul edilince arayüzün fare ile START ile aynı şekilde yenilenmesi.
/// </summary>
public partial class MainWindow
{
    private bool _resetBusy;

    /// <summary>Son sıfırlama sonucu ve son fiziksel START (tanılama).</summary>
    internal RaceResetResult? LastRaceReset { get; private set; }
    internal PhysicalStartEvent? LastPhysicalStartShown { get; private set; }

    private void InitRevision84()
    {
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old) old.PhysicalStartHandled -= OnPhysicalStartHandled;
            if (e.NewValue is MainViewModel vm) vm.PhysicalStartHandled += OnPhysicalStartHandled;
        };
    }

    private void OnPhysicalStartHandled(PhysicalStartEvent ev)
    {
        LastPhysicalStartShown = ev;
        RefreshStartSelection();
        RefreshReaderCards();
        if (!ev.Accepted && !_skipReaderQuestions && ev.Reason.Length > 0 && !ev.Reason.StartsWith("Bu reader'ın START görevi yok", StringComparison.Ordinal))
        {
            // Operatör fiziksel düğmeye bastı ama START verilmedi: nedeni görmeli (yalnızca durum çubuğunda kalmasın).
            ThemedMessage.Show(this, "Fiziksel START verilmedi", $"{ev.Reader}: {ev.Reason}.\n\nResmi start yazılmadı; ham paket kaydedildi.", true);
        }
    }

    /// <summary>Sıfırla düğmesi: başlamış (resmi startı olan) mesafe varsa etkin.</summary>
    private void UpdateRaceResetButton(EventRuntime? rt)
    {
        var b = RaceResetButton;
        if (rt is null)
        {
            b.Visibility = Visibility.Collapsed;
            return;
        }
        b.Visibility = Visibility.Visible;
        b.IsEnabled = !_resetBusy && rt.CanResetAnyRace;
        b.Opacity = b.IsEnabled ? 1 : 0.45;
    }

    private void RaceReset_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ResetRaceFromToolbar();
    }

    internal RaceResetResult? ResetRaceFromToolbar()
    {
        if (Rt is not { } rt || _resetBusy || !rt.CanResetAnyRace) return null;
        _resetBusy = true;
        RaceResetButton.IsEnabled = false;
        try
        {
            var r = RaceResetConfirm.Run(this, rt, _skipReaderQuestions);
            LastRaceReset = r;
            if (r is { Done: true }) Vm.SetStatus(r.Message);
            return r;
        }
        finally
        {
            _resetBusy = false;
            RefreshStartSelection();
            RefreshReaderCards();
        }
    }
}
