using System.IO;
using System.Windows;
using System.Windows.Controls;
using Timing.App;

namespace Timing.Desktop;

public sealed partial class SettingsWindow
{
    private delegate string ServerUrlOf(out string? problem);

    /// <summary>
    /// Revizyon 73: yarış gönderme anahtarı (<c>races:publish</c>) — envanter anahtarından AYRI, aynı şifreli depoda (Windows DPAPI). Envanter anahtarına
    /// kendiliğinden yarış yetkisi verilmez; Web Admin parolası istenmez; anahtar günlüğe yazılmaz.
    /// </summary>
    private void BuildSendKey(ServerUrlOf boxUrl, TextBox serverBox)
    {
        var sync = _vm.CentralSync;
        var box = new PasswordBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Tag = "central:sendkey" };
        var state = new TextBlock { Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        void Show()
        {
            string url = boxUrl(out _);
            bool has = url.Length > 0 && sync.Secrets.Has(CentralRaceClient.SendKeySlot(url));
            state.Text = has ? L("Kayıtlı (şifreli; açık metin gösterilmez).", "Stored (encrypted; never shown).") : L("Kayıtlı değil — yarış sunucuya gönderilemez.", "Not stored — races cannot be sent.");
            state.Foreground = Theme.Brush(has ? "GreenBrush" : "MutedBrush");
        }
        void Do(Action<string> action, string done)
        {
            try
            {
                string url = boxUrl(out string? problem);
                if (url.Length == 0) { ShowMessage(problem!, error: true); return; }
                action(url);
                box.Clear();
                _vm.CommitCentralServerUrl(url);
                _draft.CentralServerUrl = url;
                _vm.Log.Info(done + " (anahtar günlüğe yazılmaz).");
                Show();
                ShowMessage(done);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or PlatformNotSupportedException)
            {
                ShowMessage(L("İşlem yapılamadı: ", "Failed: ") + ex.Message, error: true);
            }
        }
        var save = new Button { Content = L("Anahtarı Kaydet", "Save key"), Style = (Style)FindResource("MiniButton"), Tag = "central:savesendkey" };
        var remove = new Button { Content = L("Anahtarı Sil", "Remove key"), Style = (Style)FindResource("MiniButton"), Margin = new Thickness(6, 0, 0, 0), Tag = "central:removesendkey" };
        save.Click += (_, _) => Do(u => sync.Secrets.Save(CentralRaceClient.SendKeySlot(u), box.Password), L("Yarış gönderme anahtarı şifreli kaydedildi.", "Race key saved encrypted."));
        remove.Click += (_, _) => Do(u => sync.Secrets.Remove(CentralRaceClient.SendKeySlot(u)), L("Yarış gönderme anahtarı silindi.", "Race key removed."));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(save);
        buttons.Children.Add(remove);
        var panel = new StackPanel();
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        panel.Children.Add(state);
        Row(L("Yarış gönderme anahtarı", "Race send key"), panel,
            L("Web Admin → Ayarlar → API Anahtarları'nda \"Yalnızca yarış gönderme ve görev dağıtma\" yetkisiyle oluşturulan anahtar (races:publish).",
              "The key created in Web Admin → Settings → API Keys with the race publishing permission (races:publish)."));
        serverBox.TextChanged += (_, _) => Show();
        Show();
    }
}
