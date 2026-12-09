using System.Windows;
using System.Windows.Controls;
using Ybt.Agent.Core;
using static Ybt.Client.UiKit;

namespace Ybt.Client;

/// <summary>
/// Revizyon 62: Ayarlar — merkezi sunucu adresi (Agent'ta saklanır, yönetici izniyle), servis yönetimi (Windows izniyle), sihirbaz.
/// Yönetici parolası / API anahtarı alanı YOK.
/// </summary>
internal sealed class ClientSettingsView : ScrollViewer
{
    private readonly TextBox _url = new() { MinWidth = 420, Tag = "settings:url" };
    private readonly CheckBox _http = new() { Content = "Yerel geliştirme ortamı (HTTP) — yalnızca yerel ağdaki sunucu için; üretimde HTTPS", Tag = "settings:http", Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Tag = "settings:result" };
    private readonly TextBlock _service = new() { Tag = "settings:service" };

    public ClientSettingsView(ClientMainWindow owner)
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var page = new StackPanel { Margin = new Thickness(16, 14, 4, 8), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };

        var server = new StackPanel();
        server.Children.Add(new TextBlock { Text = "Merkezi sunucu adresi", Foreground = B("MutedBrush"), Margin = new Thickness(0, 0, 0, 4) });
        server.Children.Add(_url);
        server.Children.Add(_http);
        server.Children.Add(new TextBlock
        {
            Foreground = B("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
            Text = "Örnek geliştirme adresi http://127.0.0.1:8088 YALNIZCA Docker sunucusunun çalıştığı bilgisayarda geçerlidir. Saha bilgisayarlarında " +
                   "sunucunun yerel ağdaki adresi (ör. http://<sunucu-bilgisayar>:8088) ya da üretimde https:// adresi girilir. " +
                   "Adres Agent'a kaydedilir; kaydetmek Windows yönetici izni ister.",
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var test = Button("Bağlantıyı Sına", "settings:test", glyph: "");
        var save = Button("Kaydet", "settings:save", primary: true, glyph: "");
        row.Children.Add(test);
        row.Children.Add(save);
        server.Children.Add(row);
        server.Children.Add(_result);
        page.Children.Add(Panel("MERKEZİ SUNUCU", server, ""));

        var svc = new StackPanel();
        svc.Children.Add(_service);
        var svcRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (text, action, glyph) in new[] { ("Başlat", "start", ""), ("Durdur", "stop", ""), ("Yeniden Başlat", "restart", "") })
        {
            var b = Button(text, "service:" + action, glyph: glyph);
            b.Click += async (_, _) => await ServiceAsync(action);
            svcRow.Children.Add(b);
        }
        svc.Children.Add(svcRow);
        svc.Children.Add(new TextBlock
        {
            Foreground = B("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
            Text = "Servis işlemleri Windows yönetici izni ister. Client'ı kapatmak servisi durdurmaz. Servis Windows açılınca kendiliğinden başlar; " +
                   "hata ile kapanırsa Windows 5 sn / 30 sn / 60 sn sonra yeniden başlatır.",
        });
        page.Children.Add(Panel("YBT AGENT SERVİSİ", svc, ""));

        var wiz = Button("İlk Kurulum Sihirbazını Aç", "settings:wizard", glyph: "");
        wiz.Click += (_, _) => owner.OpenWizard();
        var other = new StackPanel();
        other.Children.Add(wiz);
        other.Children.Add(new TextBlock
        {
            Foreground = B("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
            Text = $"Agent veri klasörü: {App.Agent.Status?.DataFolder ?? AgentPaths.DefaultRoot}\nClient günlüğü: {App.Log.Folder}",
        });
        page.Children.Add(Panel("DİĞER", other, ""));
        Content = page;

        if (App.Agent.Status is { } st)
        {
            _url.Text = st.ServerUrl;
            _http.IsChecked = st.AllowDevelopmentHttp;
        }
        _service.Text = $"Windows servisi \"{App.Agent.ServiceName}\": {App.Agent.Service.Text}";

        test.Click += async (_, _) =>
        {
            test.IsEnabled = false;
            Set(_result, "Sınanıyor…", "MutedBrush");
            try
            {
                var r = await App.Agent.TestServerAsync(_url.Text, _http.IsChecked == true);
                if (!r.Ok) Set(_result, r.Error ?? "Sınanamadı.", "RedBrush");
                else
                {
                    var h = r.DataAs<ServerHealthResult>()!;
                    Set(_result, h.Message, ClientMainWindow.HealthBrush(h.State));
                }
            }
            catch (Exception ex)
            {
                App.Log.Error("Ayarlar: Bağlantıyı Sına", ex);
                Set(_result, "Sınanamadı: " + ex.Message, "RedBrush");
            }
            finally
            {
                test.IsEnabled = true;
            }
        };
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            try
            {
                var o = await ClientCommands.SetServerAsync(_url.Text, _http.IsChecked == true);
                Set(_result, o.Message, o.Ok ? "GreenBrush" : "RedBrush");
                await App.Agent.RefreshAsync();
            }
            catch (Exception ex)
            {
                App.Log.Error("Ayarlar: Kaydet", ex);
                Set(_result, "Kaydedilemedi: " + ex.Message, "RedBrush");
            }
            finally
            {
                save.IsEnabled = true;
            }
        };
    }

    private async Task ServiceAsync(string action)
    {
        try
        {
            var o = await ClientCommands.ServiceAsync(action);
            Set(_result, o.Message, o.Ok ? "GreenBrush" : "RedBrush");
            await App.Agent.RefreshAsync();
            _service.Text = $"Windows servisi \"{App.Agent.ServiceName}\": {App.Agent.Service.Text}";
        }
        catch (Exception ex)
        {
            App.Log.Error("Servis işlemi", ex);
            Set(_result, "Servis işlemi yapılamadı: " + ex.Message, "RedBrush");
        }
    }
}
