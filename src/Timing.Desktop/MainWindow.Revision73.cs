using System.Windows;
using Timing.App;

namespace Timing.Desktop;

public partial class MainWindow
{
    private RaceSendWindow? _raceSend;

    internal async void SendRace_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ShowRaceSendWithPairingAsync();
        }
        catch (Exception ex)
        {
            Vm.Log.Error("Yarışı Sunucuya Gönder penceresi açılamadı", ex);
            FormDialog.Error(this, "Pencere açılamadı: " + ex.Message);
        }
    }

    /// <summary>
    /// Revizyon 87: sunucu adresi tanımlı ve yayımlama kimliği yoksa önce tek seferlik eşleştirme penceresi (vazgeçilirse gönderme açılmaz).
    /// Kimlik varsa hiçbir şey sormadan (eşzamanlı) gönderme penceresi açılır.
    /// </summary>
    internal async Task<RaceSendWindow?> ShowRaceSendWithPairingAsync()
    {
        if (Vm.Runtime is null) return null;
        if (Vm.CentralServerUrl.Trim().Length > 0 && !CentralRaceClient.HasSendKey(Vm.CentralSync, Vm.CentralServerUrl)
            && !await CentralPairDialog.EnsureAsync(this, Vm, forPublish: true)) return null;
        return ShowRaceSend();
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
