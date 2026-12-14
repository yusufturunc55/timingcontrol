using System.Windows;
using System.Windows.Controls;
using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 87: ana YBT.exe'nin merkezi sunucuyla TEK SEFERLİK eşleştirmesi. Web Admin yönetici adı ve parolası yalnızca bu istekte kullanılır;
/// parola kaydedilmez, günlüğe yazılmaz. Program her açılışta yeniden sormaz: dönen kuruluma özgü kimlik Windows DPAPI ile saklanır.
/// Envanteri Güncelle / Yarışı Sunucuya Gönder kimlik yoksa bu pencereyi kendiliğinden açar. Tanılama <see cref="AutoAnswer"/> ile yanıt verir.
/// </summary>
internal static class CentralPairDialog
{
    /// <summary>Tanılama: pencere açmadan (kullanıcı adı, parola) verir; null = Vazgeç.</summary>
    internal static Func<(string User, string Password)?>? AutoAnswer { get; set; }

    /// <summary>Son eşleştirme sonucu (tanılama).</summary>
    internal static CentralPairResult? LastResult { get; private set; }

    internal static int ShownCount { get; private set; }

    /// <summary>
    /// Bu sunucu için gereken kimlik yoksa eşleştirmeyi sorar ve yapar. Kimlik zaten varsa hemen true. Kullanıcı vazgeçerse / eşleştirme başarısızsa
    /// false (hata koyu bildirimle gösterilir).
    /// </summary>
    internal static async Task<bool> EnsureAsync(Window owner, MainViewModel vm, bool forPublish)
    {
        string url = vm.CentralServerUrl;
        if (!CentralServer.TryParse(url, out var address, out string? problem) || address is null)
        {
            ThemedMessage.Show(owner, Title, problem ?? "Önce Ayarlar → Merkezi Sunucu'da sunucu adresini girin.", error: true);
            return false;
        }
        string server = CentralServer.Normalize(address);
        var secrets = vm.CentralSync.Secrets;
        if (forPublish ? CentralCredentials.HasPublish(secrets, server) : CentralCredentials.HasInventory(secrets, server)) return true;
        return await PairAsync(owner, vm);
    }

    private const string Title = "Merkezi Sunucuyla Eşleştir";

    /// <summary>Eşleştirme penceresi (yeniden eşleştirme de bu yoldan). Başarılıysa true.</summary>
    internal static async Task<bool> PairAsync(Window owner, MainViewModel vm)
    {
        string url = vm.CentralServerUrl;
        if (!CentralServer.TryParse(url, out var address, out string? problem) || address is null)
        {
            ThemedMessage.Show(owner, Title, problem ?? "Önce Ayarlar → Merkezi Sunucu'da sunucu adresini girin.", error: true);
            return false;
        }
        if (CentralCredentials.TransportProblem(address) is { } tp)
        {
            ThemedMessage.Show(owner, Title, tp, error: true);
            return false;
        }
        ShownCount++;
        (string User, string Password)? answer;
        if (AutoAnswer is { } auto)
        {
            answer = auto();
        }
        else
        {
            var dlg = new FormDialog(Title, owner, 460, "Eşleştir");
            dlg.AddNote($"Bu bilgisayar {address.Authority} merkezi sunucusuyla BİR KEZ eşleştirilir. Web Admin YÖNETİCİ adı ve parolası yalnızca bu "
                + "eşleştirmede kullanılır; kaydedilmez. Sunucu bu kuruluma özel bir kimlik üretir (Windows DPAPI ile şifreli saklanır) — envanter "
                + "güncelleme ve yarış gönderme için ayrıca API anahtarı gerekmez. Kimlik Web Admin → API Anahtarları'nda \"YBT Yönetim\" adıyla görünür ve iptal edilebilir.");
            var user = dlg.AddText("Web Admin yönetici adı", "");
            user.Tag = "pair:user";
            var pass = new PasswordBox { Tag = "pair:password", Margin = new Thickness(0, 4, 0, 0) };
            dlg.AddNote("Parola");
            dlg.AddElement(pass);
            dlg.Validate = () => user.Text.Trim().Length == 0 || pass.Password.Length == 0 ? "Yönetici adı ve parola gerekli." : null;
            dlg.Loaded += (_, _) => user.Focus();
            bool ok = dlg.ShowDialog() == true;
            answer = ok ? (user.Text, pass.Password) : null;
            pass.Clear();
        }
        if (answer is not { } a) return false;
        var result = await vm.PairCentralAsync(a.User, a.Password);
        LastResult = result;
        if (!result.Ok)
        {
            ThemedMessage.Show(owner, Title, result.Message, error: true);
            return false;
        }
        if (AutoAnswer is null) ThemedMessage.Show(owner, Title, result.Message);
        return true;
    }
}
