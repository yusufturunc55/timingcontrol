using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;

namespace Ybt.Client;

/// <summary>
/// Revizyon 62: Agent yapılandırmasını değiştiren işlemler. Agent yalnızca YÜKSELTİLMİŞ yöneticiden kabul eder; Client yükseltilmemişse
/// kendisini Windows izin istemiyle yardımcı kipte (<c>--set-server</c> / <c>--complete-setup</c>) çalıştırır. Parola istenmez / saklanmaz.
/// </summary>
public static class ClientCommands
{
    public sealed record Outcome(bool Ok, string Message);

    public static async Task<Outcome> SetServerAsync(string url, bool allowHttp)
    {
        var check = ServerAddressPolicy.Check(url, allowHttp);
        if (!check.Valid) return new(false, check.Problem!);
        // Önce doğrudan: yükseltilmiş Client ya da konsol (geliştirme) kipindeki Agent'ın sahibi izin istemi olmadan kaydeder.
        var r = await App.Agent.SetServerAsync(check.Normalized, allowHttp);
        if (r.Ok) return new(true, "Sunucu adresi Agent'a kaydedildi.");
        if (!NeedsElevation(r)) return new(false, r.Error ?? "Kaydedilemedi.");
        string args = $"--set-server \"{check.Normalized}\"{(allowHttp ? " --allow-http" : "")} --pipe \"{App.Options.PipeName}\"";
        return Interpret(await Task.Run(() => Elevation.RunElevated(args, wait: true)), "Sunucu adresi Agent'a kaydedildi.");
    }

    public static async Task<Outcome> CompleteSetupAsync()
    {
        var r = await App.Agent.CompleteSetupAsync();
        if (r.Ok) return new(true, "Kurulum tamamlandı.");
        if (!NeedsElevation(r)) return new(false, r.Error ?? "Kaydedilemedi.");
        return Interpret(await Task.Run(() => Elevation.RunElevated($"--complete-setup --pipe \"{App.Options.PipeName}\"", wait: true)), "Kurulum tamamlandı.");
    }

    /// <summary>
    /// Revizyon 70: güvenli cihaz eşleştirme. Kod Agent'a IPC ile gider; Agent merkezi sunucuya gönderir, cihaz anahtarını DPAPI ile saklar.
    /// Yükseltilmemiş Client'ta Windows izniyle yardımcı kip (<c>--pair</c>) — kod tek kullanımlık ve 10 dk geçerli; günlüğe yazılmaz.
    /// Yardımcı yalnızca çıkış kodu döndüğünden hata nedeni Agent durumundan (<see cref="AgentStatus.LastPairingError"/>) okunur.
    /// </summary>
    public static async Task<Outcome> PairAsync(string code)
    {
        if (Ybt.Agent.Core.Pairing.CentralDeviceClient.CodeProblem(code) is { } problem) return new(false, problem);
        string clean = code.Trim().ToUpperInvariant();
        var r = await App.Agent.PairAsync(clean);
        if (r.Ok)
        {
            await App.Agent.RefreshAsync();
            return new(true, Paired());
        }
        if (!NeedsElevation(r)) return new(false, r.Error ?? "Eşleştirilemedi.");
        var exit = await Task.Run(() => Elevation.RunElevated($"--pair \"{clean}\" --pipe \"{App.Options.PipeName}\"", wait: true));
        await App.Agent.RefreshAsync();
        return exit switch
        {
            null => new(false, "Windows izni verilmedi; eşleştirme yapılmadı."),
            0 => new(true, Paired()),
            _ => new(false, App.Agent.Status?.LastPairingError ?? $"Eşleştirilemedi (kod {exit}). Ayrıntı: Log Kayıtları."),
        };

        static string Paired() => $"Eşleştirildi: merkezi bilgisayar \"{App.Agent.Status?.CentralComputerName}\".";
    }

    public static async Task<Outcome> ServiceAsync(string action)
    {
        var code = await Task.Run(() => Elevation.RunElevated($"--service {action} --service-name \"{App.Options.ServiceName}\"", wait: true));
        return code switch
        {
            null => new(false, "Windows izni verilmedi; işlem yapılmadı."),
            0 => new(true, "Servis işlemi tamamlandı."),
            _ => new(false, $"Servis işlemi başarısız (kod {code}). Ayrıntı: Client günlüğü."),
        };
    }

    /// <summary>Yalnızca Agent yetki nedeniyle reddettiyse ve Client yükseltilmemişse Windows izni istenir.</summary>
    private static bool NeedsElevation(AgentResponse r) => r.Error == AgentOps.AdminRequired && !Elevation.IsElevated && !App.Options.NoElevation;

    private static Outcome Interpret(int? code, string ok) => code switch
    {
        null => new(false, "Windows izni verilmedi; ayar değiştirilmedi."),
        0 => new(true, ok),
        _ => new(false, $"Agent ayarı kabul etmedi (kod {code}). Ayrıntı: Log Kayıtları."),
    };

    /// <summary>Yardımcı kip (yükseltilmiş süreçte): Agent'a isteği gönderir, sonucu günlüğe yazar, çıkış kodu döner.</summary>
    public static int RunHelper(ClientOptions o, AgentLog log)
    {
        var pipe = new AgentPipeClient(o.PipeName);
        AgentResponse r = o.SetServer is { } url
            ? pipe.SendAsync(AgentOps.SetServer, new ServerArgs(url, o.AllowHttp)).GetAwaiter().GetResult()
            : o.Pair is { } code
                ? pipe.SendAsync(AgentOps.Pair, new PairArgs(code)).GetAwaiter().GetResult()
                : pipe.SendAsync(AgentOps.CompleteSetup).GetAwaiter().GetResult();
        if (r.Ok) return 0;
        log.Warn("Yönetici yardımcı işlemi reddedildi: " + r.Error);
        return 1;
    }
}
