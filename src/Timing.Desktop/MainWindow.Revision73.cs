using System.Windows;

namespace Timing.Desktop;

public partial class MainWindow
{
    private RaceSendWindow? _raceSend;

    private void SendRace_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ShowRaceSend();
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Yarışı Sunucuya Gönder penceresi açılamadı", ex);
            FormDialog.Error(this, "Pencere açılamadı: " + ex.Message);
        }
    }

    /// <summary>Revizyon 73: tek tıklama → ön kontrol, gönderme, görev dağıtma (pencere ilerlemeyi ve sonucu gösterir). Yarış kapanınca pencere de kapanır.</summary>
    internal RaceSendWindow? ShowRaceSend()
    {
        if (Vm.Runtime is null) return null;
        if (_raceSend is { } open)
        {
            open.Activate();
            open.Start();
            return open;
        }
        var w = new RaceSendWindow(this, Vm);
        _raceSend = w;
        void Close(Timing.App.EventRuntime _) => w.Close();
        Vm.RuntimeClosing += Close;
        w.Closed += (_, _) =>
        {
            Vm.RuntimeClosing -= Close;
            _raceSend = null;
        };
        w.Show();
        w.Start();
        return w;
    }
}
