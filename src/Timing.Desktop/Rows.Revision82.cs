using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 82: mesafe kartındaki START seçimi. Reader bağlantı göstergesinden (<see cref="RaceCard.LinkBrush"/>, fiziksel cihaz) BAĞIMSIZDIR:
/// çerçeve ve durum satırı mesafenin yarış durumunu (seçili / hazır / uyarı / START verildi) gösterir. Sonuç tablosu süzgecini değiştirmez.
/// </summary>
public sealed partial class RaceCard
{
    private bool _startSelected;
    /// <summary>Seçim kutusu (iki yönlü bağ; gerçek durum her yenilemede servisten yazılır).</summary>
    public bool StartSelected { get => _startSelected; set => Set(ref _startSelected, value); }

    private bool _startSelectEnabled;
    /// <summary>Başlamış / salt okunur / kesinleşmiş yarışta pasif.</summary>
    public bool StartSelectEnabled { get => _startSelectEnabled; set => Set(ref _startSelectEnabled, value); }

    private Brush _startFrameBrush = Brushes.Transparent;
    /// <summary>Kart çerçevesi: turuncu = START için seçili, yeşil = START verildi, saydam = seçili değil.</summary>
    public Brush StartFrameBrush { get => _startFrameBrush; set => Set(ref _startFrameBrush, value); }

    private string _startStateText = "";
    public string StartStateText
    {
        get => _startStateText;
        set
        {
            if (!Set(ref _startStateText, value)) return;
            Raise(nameof(StartStateVisibility));
        }
    }

    public Visibility StartStateVisibility => IsRace && _startStateText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    private Brush _startStateBrush = Brushes.Gray;
    public Brush StartStateBrush { get => _startStateBrush; set => Set(ref _startStateBrush, value); }

    private string _startStateTip = "";
    public string StartStateTip { get => _startStateTip; set => Set(ref _startStateTip, value); }

    /// <summary>Mesafedeki yarış grupları (grup bazında bağımsız START seçimi).</summary>
    public ObservableCollection<StartGroupRow> StartGroups { get; } = [];

    private Visibility _startGroupsVisibility = Visibility.Collapsed;
    public Visibility StartGroupsVisibility { get => _startGroupsVisibility; set => Set(ref _startGroupsVisibility, value); }
}

/// <summary>Revizyon 82: mesafe kartındaki yarış grubu satırı (seçim kutusu + durum).</summary>
public sealed class StartGroupRow : ObservableObject
{
    public int GroupId { get; init; }

    private string _name = "";
    public string Name { get => _name; set => Set(ref _name, value); }

    private bool _isChecked;
    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }

    private bool _isEnabled;
    public bool IsEnabled { get => _isEnabled; set => Set(ref _isEnabled, value); }

    private string _stateText = "";
    public string StateText { get => _stateText; set => Set(ref _stateText, value); }

    private Brush _stateBrush = Brushes.Gray;
    public Brush StateBrush { get => _stateBrush; set => Set(ref _stateBrush, value); }
}
