using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Timing.App;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 82: mesafe seçimli YARIŞ START. Sol paneldeki mesafe kartlarında küçük seçim kutusu (çoklu seçim, varsayılan seçili değil) ve yarış grubu
/// kutuları; seçili kart turuncu çerçeve + "START VERMEYE HAZIR" (cihaz koşulu yoksa uyarı), START verilen kart yeşil çerçeve. Üst araç çubuğunun
/// sağındaki "YARIŞ START (n)" düğmesi yalnızca seçili ve koşulu sağlanmış hedefleri tek Master Clock zamanıyla başlatır (kısmi start yok, onay
/// penceresi yok, ikinci tıklama etkisiz). Reader kartı START'ı (Revizyon 81) ile aynı servis yolu (<see cref="EventRuntime.GiveRaceStart"/>).
/// </summary>
public partial class MainWindow
{
    private bool _raceStartBusy;
    private bool _startRefreshQueued;

    /// <summary>Son YARIŞ START sonucu / hatası (tanılama).</summary>
    internal StartGiven? LastRaceStart { get; private set; }
    internal string? LastRaceStartError { get; private set; }
    internal string? LastStartSelectError { get; private set; }

    /// <summary>Kart listesi yeniden kurulunca (StructureChanged) seçim durumunu hemen yeniden yazar.</summary>
    private void InitRaceStart()
    {
        // Kurucuda DataContext henüz yok: görünüm modeli bağlanınca kart listesine abone olunur.
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old) old.Races.CollectionChanged -= OnRacesChangedForStart;
            if (e.NewValue is MainViewModel vm) vm.Races.CollectionChanged += OnRacesChangedForStart;
            RefreshStartSelection();
        };
    }

    private void OnRacesChangedForStart(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_startRefreshQueued) return;
        _startRefreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _startRefreshQueued = false;
            RefreshStartSelection();
        });
    }

    /// <summary>Mesafe kartlarının START durumu ve YARIŞ START düğmesi (1 sn'lik kart yenilemesinde ve her işlemden sonra).</summary>
    internal void RefreshStartSelection()
    {
        if (DataContext is not MainViewModel) return;   // görünüm modeli henüz bağlanmadı
        try
        {
            var rt = Rt;
            foreach (var card in Vm.Races.Where(c => c.IsRace)) ApplyStartState(card, rt);
            UpdateRaceStartButton(rt);
            UpdateRaceResetButton(rt);   // Revizyon 84
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Rt?.LogWarn("START seçimi gösterimi", ex.Message);
        }
    }

    private static void ApplyStartState(RaceCard card, EventRuntime? rt)
    {
        var race = rt?.Engine.Races.FirstOrDefault(r => r.Id == card.Id);
        if (rt is null || race is null)
        {
            card.StartSelected = false;
            card.StartSelectEnabled = false;
            card.StartFrameBrush = Brushes.Transparent;
            card.StartStateText = "";
            card.StartGroups.Clear();
            card.StartGroupsVisibility = Visibility.Collapsed;
            return;
        }
        var target = new StartPrepTarget(race.Id, 0, race.Name);
        bool prepared = rt.IsStartPrepared(target);
        card.StartSelected = prepared;
        card.StartSelectEnabled = prepared || rt.CanSelectStart(target);
        if (race.GunTime is { } gun)
        {
            card.StartFrameBrush = Theme.Brush("GreenBrush");
            card.StartStateText = "START VERİLDİ  " + TimeFormat.ShowClock(gun, withFraction: false);
            card.StartStateBrush = Theme.Brush("GreenBrush");
            card.StartStateTip = "Resmi Gun Start: " + TimeFormat.DateClock(gun) + ". Yeniden seçilemez.";
        }
        else if (prepared)
        {
            var ready = rt.GetStartReadiness(target);
            card.StartFrameBrush = Theme.Brush("AccentBrush");
            card.StartStateText = ready.Text;
            card.StartStateBrush = ready.Ready ? Theme.Brush("AccentBrush") : Theme.Brush("RedBrush");
            card.StartStateTip = ready.Ready ? "YARIŞ START ile başlatılacak. Yarış henüz başlamadı." : "YARIŞ START bu mesafe için verilemez: " + ready.Text;
        }
        else
        {
            card.StartFrameBrush = Brushes.Transparent;
            card.StartStateText = "";
            card.StartStateTip = "";
        }

        var groups = rt.GroupTargetsOf(race.Id);
        if (card.StartGroups.Select(g => g.GroupId).SequenceEqual(groups.Select(g => g.GroupId)) is false)
        {
            card.StartGroups.Clear();
            foreach (var g in groups) card.StartGroups.Add(new StartGroupRow { GroupId = g.GroupId });
        }
        foreach (var row in card.StartGroups)
        {
            var g = groups.First(x => x.GroupId == row.GroupId);
            var group = rt.Groups.FirstOrDefault(x => x.Id == g.GroupId);
            bool on = rt.IsStartPrepared(g);
            row.Name = group?.Name ?? g.Name;
            row.IsChecked = on;
            row.IsEnabled = on || rt.CanSelectStart(g);
            if (group?.GunTime is { } gg)
            {
                row.StateText = "START " + TimeFormat.ShowClock(gg, withFraction: false);
                row.StateBrush = Theme.Brush("GreenBrush");
            }
            else if (on)
            {
                var ready = rt.GetStartReadiness(g);
                row.StateText = ready.Ready ? "HAZIR" : ready.Text;
                row.StateBrush = ready.Ready ? Theme.Brush("AccentBrush") : Theme.Brush("RedBrush");
            }
            else
            {
                row.StateText = rt.IsStartPending(g) ? "" : "START VERİLDİ";
                row.StateBrush = Theme.Brush("MutedBrush");
            }
        }
        card.StartGroupsVisibility = card.StartGroups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>YARIŞ START düğmesinin görünümü: turuncu "YARIŞ START (n)" (koşul sağlanmadıysa soluk, pasif), yeşil "YARIŞ BAŞLADI" (pasif), gri pasif.</summary>
    private void UpdateRaceStartButton(EventRuntime? rt)
    {
        var b = RaceStartButton;
        if (rt is null)
        {
            b.Visibility = Visibility.Collapsed;
            return;
        }
        b.Visibility = Visibility.Visible;
        var (count, ready, problems) = rt.RaceStartState();
        var started = rt.Engine.Races.Where(r => r.GunTime is not null).ToList();
        if (count > 0)
        {
            var names = rt.PreparedStartTargets().Select(e => e.Target.Name);
            b.Content = $"YARIŞ START ({count})";
            b.Background = Theme.Brush("AccentBrush");
            b.Foreground = Brushes.White;
            b.Opacity = ready ? 1 : 0.55;
            b.IsEnabled = ready && !_raceStartBusy && !rt.ReadOnly;
            b.ToolTip = ready
                ? "Başlatılacak: " + string.Join(", ", names) + "\nResmi Gun Start Master Clock'tan, hepsine aynı zaman."
                : "START verilemez (kısmi start yapılmaz):\n" + string.Join("\n", problems);
        }
        else if (started.Count > 0)
        {
            b.Content = "YARIŞ BAŞLADI";
            b.Background = Theme.Brush("GreenBrush");
            b.Foreground = Brushes.White;
            b.Opacity = 1;
            b.IsEnabled = false;
            b.ToolTip = string.Join("\n", started.Select(r => $"{r.Name}: {TimeFormat.DateClock(r.GunTime)}"))
                        + "\nBaşka mesafe başlatmak için Mesafeler panelinde işaretleyin.";
        }
        else
        {
            b.Content = "YARIŞ START";
            b.Background = Theme.Brush("Panel2Brush");
            b.Foreground = Theme.Brush("MutedBrush");
            b.Opacity = 1;
            b.IsEnabled = false;
            b.ToolTip = "START verilecek mesafeleri Mesafeler panelindeki kutulardan işaretleyin (ya da reader kartında \"Start Vermeye Hazır\").";
        }
    }

    private void RaceStart_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        GiveRaceStartFromToolbar();
    }

    /// <summary>YARIŞ START: zaman / onay sorulmaz. Hazırlık yoksa (çift tıklamanın ikincisi) hiçbir şey yapmaz.</summary>
    internal StartGiven? GiveRaceStartFromToolbar()
    {
        if (Rt is not { } rt || _raceStartBusy || rt.RaceStartState().Count == 0) return null;
        _raceStartBusy = true;
        RaceStartButton.IsEnabled = false;
        try
        {
            var given = rt.GiveRaceStart(Environment.UserName);
            LastRaceStart = given;
            LastStartGiven = given;
            LastRaceStartError = null;
            Vm.SetStatus(given.Message);
            Vm.OfficialStartGivenNow();
            return given;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            LastRaceStartError = ex.Message;
            rt.LogWarn("YARIŞ START verilemedi", ex.Message);
            if (!_skipReaderQuestions) ThemedMessage.Show(this, "START verilmedi", ex.Message, true);
            return null;
        }
        finally
        {
            _raceStartBusy = false;
            RefreshStartSelection();
            RefreshReaderCards();
        }
    }

    private void RaceStartCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: RaceCard card } box) return;
        e.Handled = true;
        ToggleStartTarget(card.Id, 0, box.IsChecked == true);
    }

    private void GroupStartCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: StartGroupRow row } box) return;
        e.Handled = true;
        ToggleStartTarget(0, row.GroupId, box.IsChecked == true);
    }

    /// <summary>Seçim kutusu: hedefi START hazırlığına alır / çıkarır (yarış başlamaz, kayıt değişmez).</summary>
    internal bool ToggleStartTarget(int raceId, int groupId, bool on)
    {
        if (Rt is not { } rt) return false;
        StartPrepTarget? target = groupId > 0
            ? rt.Groups.FirstOrDefault(g => g.Id == groupId) is { } g ? new StartPrepTarget(0, g.Id, "Grup: " + g.Name) : null
            : rt.Engine.Races.FirstOrDefault(r => r.Id == raceId) is { } r ? new StartPrepTarget(r.Id, 0, r.Name) : null;
        bool ok = false;
        try
        {
            if (target is null) throw new InvalidOperationException("Mesafe / grup bulunamadı.");
            if (on) rt.SelectStartTarget(target, Environment.UserName);
            else rt.DeselectStartTarget(target, Environment.UserName);
            LastStartSelectError = null;
            ok = true;
        }
        catch (InvalidOperationException ex)
        {
            LastStartSelectError = ex.Message;
            if (!_skipReaderQuestions) ThemedMessage.Show(this, "START seçimi", ex.Message, true);
        }
        RefreshStartSelection();
        RefreshReaderCards();
        return ok;
    }
}
