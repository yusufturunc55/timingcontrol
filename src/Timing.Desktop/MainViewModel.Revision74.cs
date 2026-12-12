using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 74: ana ekrandaki Geri Al düğmesinin durumu. Geçmiş yarışa özel ve kalıcıdır (YBT.db); düğme yalnızca geri alınabilir işlem varken etkin,
/// ipucu geri alınacak işlemi söyler.
/// </summary>
public sealed partial class MainViewModel
{
    private bool _canUndo;
    private string _undoTip = "";
    private DateTime _nextUndoUtc = DateTime.MinValue;
    private EventRuntime? _undoHooked;

    public bool CanUndo { get => _canUndo; private set => Set(ref _canUndo, value); }

    public string UndoTip { get => _undoTip; private set => Set(ref _undoTip, value); }

    private void UndoTick()
    {
        if (DateTime.UtcNow < _nextUndoUtc) return;
        RefreshUndo();
    }

    /// <summary>Geri Al düğmesini geçmişten günceller (her değişiklikte ve 2 sn'de bir; başka pencerede yapılan işlemler de görünür).</summary>
    public void RefreshUndo()
    {
        _nextUndoUtc = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        var rt = Runtime;
        if (!ReferenceEquals(rt, _undoHooked))
        {
            if (_undoHooked is { } old) old.UndoChanged -= OnUndoChanged;
            _undoHooked = rt;
            if (rt is not null) rt.UndoChanged += OnUndoChanged;
        }
        if (rt is null || rt.ReadOnly || rt.IsBulkUpdating)
        {
            CanUndo = false;
            UndoTip = Loc.T("Undo.None");
            return;
        }
        try
        {
            var next = rt.NextUndo();
            CanUndo = next is not null;
            UndoTip = next is null ? Loc.T("Undo.None") : Loc.F("Undo.Tip", next.Description);
        }
        catch (Exception ex)
        {
            CanUndo = false;
            UndoTip = Loc.T("Undo.None");
            Log.Error("Geri alma geçmişi okunamadı", ex);
        }
    }

    private void OnUndoChanged()
    {
        if (System.Windows.Application.Current?.Dispatcher is { } d && !d.CheckAccess()) d.BeginInvoke(RefreshUndo);
        else RefreshUndo();
    }
}
