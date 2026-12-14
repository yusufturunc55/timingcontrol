using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 87: ana YBT.exe'nin merkezi sunucuyla tek seferlik yönetim eşleştirmesi. Yönetici bilgileri yalnızca bu çağrıda kullanılır; kimlik
/// DPAPI ile saklanır (<see cref="CentralCredentials"/>). Başarılı eşleştirmeden sonra envanter hemen yeni kimlikle güncellenir.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Eşleştirme sürüyor (aynı anda tek eşleştirme).</summary>
    public bool CentralPairing { get; private set; }

    /// <summary>Bu sunucu için yetkilendirme durumu (ağ isteği yok).</summary>
    public CentralAuthKind CentralAuth =>
        CentralServer.TryParse(CentralServerUrl, out var a, out _) && a is not null ? CentralCredentials.KindOf(CentralSync.Secrets, CentralServer.Normalize(a)) : CentralAuthKind.None;

    public async Task<CentralPairResult> PairCentralAsync(string userName, string password)
    {
        if (CentralPairing) return new(false, 0, "Eşleştirme zaten sürüyor.", null, false);
        CentralPairing = true;
        try
        {
            var r = await CentralManagementPairing.PairAsync(CentralSync, CentralServerUrl, userName, password, Settings.InstallationId, Environment.MachineName, _log);
            if (r.Ok)
            {
                await SyncCentralAsync("eşleştirme sonrası");
                UpdateRaceSendState();
            }
            return r;
        }
        catch (Exception ex)
        {
            _log.Error("Merkezi sunucu eşleştirmesi yapılamadı", ex);
            return new(false, 0, "Eşleştirme yapılamadı: " + ex.Message, null, false);
        }
        finally
        {
            CentralPairing = false;
        }
    }
}
