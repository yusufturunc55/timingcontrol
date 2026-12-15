using System.Text;
using System.Text.Json;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 96 (2. aşama): Web Admin "Uzaktan Yönetim" komutları.
/// <list type="bullet">
/// <item>Yalnızca <see cref="RemoteCommands.All"/> listesindeki önceden tanımlı YBT komutları; serbest komut / betik / PowerShell YOK.</item>
/// <item>Teslim: mevcut güvenli heartbeat bağlantısı (Agent sunucuya bağlanır; saha bilgisayarında yeni port AÇILMAZ).</item>
/// <item>Durumlar: Bekliyor → Cihaza ulaştı → Uygulanıyor → Başarılı / Başarısız; ayrıca Zaman aşımı ve İptal edildi. "Başarılı" YALNIZCA Agent işlemi
/// tamamlayıp sonucu bildirdiğinde yazılır.</item>
/// <item>Eski komut: geçerlilik süresi dolan komut cihaza verilmez; Agent "alındı" bildirdiğinde sunucu yeniden denetler, süresi dolmuşsa uygulatmaz.</item>
/// <item>Mükerrer: aynı istek kimliği tek komut; aynı bilgisayar + reader + komut için etkin komut varken yenisi açılmaz.</item>
/// <item>Yarış güvenliği: yarış sürerken (resmi start verilmiş) yasak komutlar onayla da açılmaz; riskli komutlar ayrıntılı uyarı + açık onay ister.</item>
/// <item>Her komut ve sonucu işlem kaydına (Log Kayıtları) yazılır: kullanıcı, zaman, bilgisayar, reader, komut, sonuç, hata.</item>
/// </list>
/// </summary>
public sealed class RemoteCommandService(IAdminStore store, TimeProvider time, DeviceOptions options, ILogger<RemoteCommandService> log)
{
    public const int MaxResultChars = 64 * 1024;
    public const int MaxMessageChars = 1000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed record Target(Computer Computer, Reader? Reader, CommandSpec Spec, DeviceConnection Connection, CentralRace? Race);

    // ===================================================================== Web Admin

    /// <summary>Komut öncesi denetim (onay penceresi için). Hiçbir şey yazmaz.</summary>
    public async Task<CommandCheck> CheckAsync(CommandRequest req, CancellationToken ct)
    {
        await SweepAsync(ct).ConfigureAwait(false);
        var (t, blocker) = await ResolveAsync(req, ct).ConfigureAwait(false);
        return Describe(t, blocker, req);
    }

    public async Task<DeviceCommand> CreateAsync(Actor actor, CommandRequest req, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        string requestId = (req.RequestId ?? "").Trim();
        if (requestId.Length > 64 || requestId.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch == '-')))
            throw new AdminValidationException("İstek kimliği geçersiz.");
        await SweepAsync(ct).ConfigureAwait(false);
        // Aynı istek (tarayıcının yinelemesi / çift tıklama) yeni komut açmaz ve "aynı işlem sürüyor" diye reddedilmez: var olan komut döner.
        if (requestId.Length > 0 && (await store.ListCommandsAsync(req.ComputerId, 500, ct).ConfigureAwait(false))
                .FirstOrDefault(c => c.RequestId == requestId) is { } same)
            return same;
        var (t, blocker) = await ResolveAsync(req, ct).ConfigureAwait(false);
        var check = Describe(t, blocker, req);
        if (!check.Allowed)
        {
            if (blocker is not null && blocker.StartsWith("Aynı işlem", StringComparison.Ordinal)) throw new StoreConflictException(blocker);
            throw new AdminValidationException(check.Blocker ?? "Komut uygulanamaz.");
        }
        if (check.NeedsConfirm && !req.Confirm)
            throw new AdminValidationException($"\"{check.CommandName}\" riskli bir işlemdir; uyarıları okuyup açıkça onaylayın.");
        var now = Now;
        string reason = Clean(req.Reason, 200);
        string args = JsonSerializer.Serialize(new { by = actor.UserName, reason }, Json);
        var cmd = new DeviceCommand(0, Guid.NewGuid().ToString("D"), requestId, t!.Computer.Id, t.Reader?.DeviceUid.ToLowerInvariant() ?? "", t.Spec.Code, args,
            CommandStates.Pending, now, actor.UserName, actor.ClientIp, now.AddSeconds(check.ExpiresSeconds), null, null, null,
            t.Connection == DeviceConnection.Online ? "" : "Bilgisayar çevrimdışı; bağlanınca alınacak (süresi içinde).", "", RaceService.Code(t.Race?.State ?? RaceState.Stored),
            req.Confirm && check.NeedsConfirm);
        var audit = new AuditEntry(0, now, actor.UserName, "uzaktan-komut", check.Target,
            $"Komut: {t.Spec.Name} ({t.Spec.Code}); geçerlilik {check.ExpiresSeconds} sn; yarış durumu: {RaceService.Name(t.Race?.State ?? RaceState.Stored)}"
            + (check.NeedsConfirm ? "; riskli işlem onaylandı" : "") + (reason.Length > 0 ? $"; neden: {reason}" : "") + ".", actor.ClientIp, true);
        var saved = await store.CreateCommandAsync(cmd, audit, ct).ConfigureAwait(false);
        if (saved.Uid != cmd.Uid) log.LogInformation("Uzaktan komut isteği yinelendi; var olan komut döndü ({Uid}).", saved.Uid);
        return saved;
    }

    /// <summary>Yalnızca henüz cihaza ulaşmamış (Bekliyor) komut iptal edilebilir — cihaza ulaşan komut uygulanıyor olabilir.</summary>
    public async Task<DeviceCommand> CancelAsync(Actor actor, string uid, CancellationToken ct)
    {
        AuthService.RequireAdmin(actor);
        await SweepAsync(ct).ConfigureAwait(false);
        var cmd = await store.GetCommandAsync(uid, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Komut bulunamadı.");
        if (cmd.State != CommandStates.Pending)
            throw new StoreConflictException($"Komut \"{CommandStates.Name(cmd.State)}\" durumunda; yalnızca henüz cihaza ulaşmamış komut iptal edilebilir.");
        var now = Now;
        var next = cmd with { State = CommandStates.Cancelled, CompletedUtc = now, Message = $"{actor.UserName} tarafından iptal edildi." };
        var audit = new AuditEntry(0, now, actor.UserName, "uzaktan-komut-iptal", await TargetTextAsync(cmd, ct).ConfigureAwait(false),
            $"Komut: {SpecName(cmd.Command)} — cihaza ulaşmadan iptal edildi.", actor.ClientIp, true);
        if (!await store.UpdateCommandAsync(next, CommandStates.Pending, audit, ct).ConfigureAwait(false))
            throw new StoreConflictException("Komut bu arada cihaza ulaştı; iptal edilemedi.");
        return next;
    }

    public async Task<IReadOnlyList<DeviceCommand>> ListAsync(long? computerId, int limit, CancellationToken ct)
    {
        await SweepAsync(ct).ConfigureAwait(false);
        return await store.ListCommandsAsync(computerId, limit, ct).ConfigureAwait(false);
    }

    public async Task<DeviceCommand?> GetAsync(string uid, CancellationToken ct)
    {
        await SweepAsync(ct).ConfigureAwait(false);
        return await store.GetCommandAsync(uid, ct).ConfigureAwait(false);
    }

    private CommandCheck Describe(Target? t, string? blocker, CommandRequest req)
    {
        var spec = t?.Spec ?? RemoteCommands.Find(req.Command);
        string name = spec?.Name ?? (req.Command ?? "");
        string target = t is null ? "" : t.Computer.Name + (t.Reader is { } r ? " / " + r.Name : "");
        int max = (int)(spec?.MaxExpiry ?? TimeSpan.FromMinutes(2)).TotalSeconds;
        int expires = Math.Clamp(req.ExpiresSeconds ?? (spec?.Risk == CommandRisk.Risky ? 120 : 300), 30, max);
        string race = RaceService.Code(t?.Race?.State ?? RaceState.Stored);
        var warnings = new List<string>();
        if (t is not null)
        {
            if (t.Spec.Warning.Length > 0) warnings.Add(t.Spec.Warning);
            if (t.Race is { State: RaceState.Running } running && t.Spec.Risk == CommandRisk.Risky)
                warnings.Add($"YARIŞ SÜRÜYOR: \"{running.Name}\" yarışında bu bilgisayar görevli. Bu işlem yarış sırasında veri kaybına yol açabilir.");
            if (t.Connection != DeviceConnection.Online)
                warnings.Add($"Bilgisayar şu an çevrimdışı. Komut yalnızca {expires / 60.0:0.#} dk içinde bağlanırsa uygulanır; sonra zaman aşımına uğrar ve SONRADAN UYGULANMAZ.");
        }
        return new CommandCheck(blocker is null && t is not null, spec?.Risk == CommandRisk.Risky, blocker, warnings, name, target, race, expires);
    }

    private async Task<(Target?, string?)> ResolveAsync(CommandRequest req, CancellationToken ct)
    {
        var spec = RemoteCommands.Find(req.Command) ?? throw new AdminValidationException("Bilinmeyen komut. Yalnızca tanımlı YBT komutları gönderilebilir.");
        var pc = await store.GetComputerAsync(req.ComputerId, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Bilgisayar bulunamadı.");
        var creds = await store.ListActiveCredentialsAsync(ct).ConfigureAwait(false);
        var cred = creds.Where(c => c.ComputerId == pc.Id).OrderByDescending(c => c.LastHeartbeatUtc).FirstOrDefault();
        var connection = DeviceService.ConnectionOf(cred, Now, options.OnlineWindow);
        var race = await RaceService.LiveRaceOfAsync(store, pc.Id, ct).ConfigureAwait(false);
        Reader? reader = null;
        string readerUid = (req.ReaderUid ?? "").Trim();
        if (spec.NeedsReader)
        {
            if (readerUid.Length == 0) return (null, "Bu işlem için reader seçin.");
            reader = (await store.ListReadersAsync(ct).ConfigureAwait(false)).FirstOrDefault(r => string.Equals(r.DeviceUid, readerUid, StringComparison.OrdinalIgnoreCase));
            if (reader is null) return (null, "Reader bulunamadı.");
        }
        else if (readerUid.Length > 0)
        {
            return (null, "Bu işlem bilgisayara uygulanır; reader seçilmez.");
        }
        var t = new Target(pc, reader, spec, connection, race);
        if (!pc.Enabled) return (t, "Bilgisayar devre dışı; komut gönderilemez.");
        if (cred is null) return (t, "Bilgisayar eşleştirilmemiş; komut gönderilemez (Bilgisayarlar → Eşleştir).");
        if (reader is not null)
        {
            if (reader.ComputerId != pc.Id) return (t, $"\"{reader.Name}\" bu bilgisayara atanmamış.");
            if (!reader.Enabled) return (t, $"\"{reader.Name}\" devre dışı.");
        }
        if (spec.ForbiddenWhileRunning && race is { State: RaceState.Running })
            return (t, $"\"{race.Name}\" yarışı sürüyor. \"{spec.Name}\" yarış sırasında onay alınsa bile uygulanmaz (yarış güvenliği). Yarış öncesi ya da sonrası yapın.");
        var active = (await store.ListActiveCommandsAsync(ct).ConfigureAwait(false)).FirstOrDefault(c => c.ComputerId == pc.Id && c.Command == spec.Code
            && string.Equals(c.ReaderUid, reader?.DeviceUid ?? "", StringComparison.OrdinalIgnoreCase));
        if (active is not null)
            return (t, $"Aynı işlem zaten \"{CommandStates.Name(active.State)}\" durumunda (komut {Short(active.Uid)}); bitmesini bekleyin.");
        return (t, null);
    }

    // ===================================================================== cihaz (Agent)

    /// <summary>Heartbeat yanıtına eklenen komutlar: bu bilgisayarın süresi dolmamış, henüz uygulanmaya başlamamış komutları.</summary>
    public async Task<IReadOnlyList<object>> ForDeviceAsync(long computerId, CancellationToken ct)
    {
        await SweepAsync(ct).ConfigureAwait(false);
        var now = Now;
        return [.. (await store.ListActiveCommandsAsync(ct).ConfigureAwait(false))
            .Where(c => c.ComputerId == computerId && c.State is CommandStates.Pending or CommandStates.Delivered && c.ExpiresUtc > now)
            .Take(20)
            .Select(c => (object)new
            {
                uid = c.Uid,
                command = c.Command,
                readerUid = c.ReaderUid,
                issuedUtc = c.CreatedUtc,
                expiresUtc = c.ExpiresUtc,
                confirmed = c.Confirmed,
                requestedBy = c.CreatedBy,
            })];
    }

    /// <summary>Agent'ın durum bildirimi. "received" yanıtındaki <c>execute</c> false ise Agent komutu UYGULAMAZ (süresi dolmuş / iptal / bitmiş).</summary>
    public async Task<object> ReportAsync(DeviceCredential cred, string uid, CommandReport rep, CancellationToken ct)
    {
        var cmd = await store.GetCommandAsync(uid, ct).ConfigureAwait(false);
        if (cmd is null || cmd.ComputerId != cred.ComputerId) throw new StoreNotFoundException("Komut bulunamadı.");
        var now = Now;
        string state = (rep.State ?? "").Trim();
        string message = Clean(rep.Message, MaxMessageChars);
        switch (state)
        {
            case "received":
                if (cmd.State == CommandStates.Pending)
                {
                    if (now > cmd.ExpiresUtc)
                    {
                        var late = cmd with { State = CommandStates.Timeout, CompletedUtc = now, Message = "Cihaz komutu geçerlilik süresi dolduktan sonra aldı; UYGULANMADI." };
                        await store.UpdateCommandAsync(late, CommandStates.Pending, await ResultAuditAsync(late, now, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
                        return new { execute = false, state = late.State };
                    }
                    var delivered = cmd with { State = CommandStates.Delivered, DeliveredUtc = now, Message = "" };
                    bool ok = await store.UpdateCommandAsync(delivered, CommandStates.Pending, null, ct).ConfigureAwait(false);
                    return new { execute = ok, state = ok ? delivered.State : (await store.GetCommandAsync(uid, ct).ConfigureAwait(false))?.State };
                }
                return new { execute = cmd.State == CommandStates.Delivered, state = cmd.State };
            case "running":
                if (cmd.State == CommandStates.Delivered)
                {
                    var running = cmd with { State = CommandStates.Running, StartedUtc = now };
                    bool ok = await store.UpdateCommandAsync(running, CommandStates.Delivered, null, ct).ConfigureAwait(false);
                    return new { ok, state = ok ? running.State : cmd.State };
                }
                return new { ok = cmd.State == CommandStates.Running, state = cmd.State };
            case "succeeded":
            case "failed":
            {
                bool lateResult = cmd.State == CommandStates.Timeout && cmd.DeliveredUtc is not null;
                if (cmd.State is not (CommandStates.Delivered or CommandStates.Running) && !lateResult) return new { ok = false, state = cmd.State };
                string result = rep.Result is { ValueKind: not JsonValueKind.Undefined and not JsonValueKind.Null } r ? r.GetRawText() : "";
                if (result.Length > MaxResultChars) result = JsonSerializer.Serialize(new { kesildi = true, uzunluk = result.Length }, Json);
                if (message.Length == 0) message = state == "succeeded" ? "Tamamlandı." : "Başarısız (neden bildirilmedi).";
                if (lateResult) message = "(Süre aşımından sonra bildirildi) " + message;
                var final = cmd with
                {
                    State = state == "succeeded" ? CommandStates.Succeeded : CommandStates.Failed,
                    StartedUtc = cmd.StartedUtc ?? now,
                    CompletedUtc = now,
                    Message = message,
                    Result = result,
                };
                bool ok = await store.UpdateCommandAsync(final, cmd.State, await ResultAuditAsync(final, now, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
                return new { ok, state = ok ? final.State : cmd.State };
            }
            default:
                throw new AdminValidationException("Komut durumu geçersiz (received / running / succeeded / failed).");
        }
    }

    /// <summary>Süresi dolan komutları zaman aşımına düşürür (yalnızca etkin komutlar; işlem kaydına yazılır).</summary>
    public async Task SweepAsync(CancellationToken ct)
    {
        var now = Now;
        foreach (var c in await store.ListActiveCommandsAsync(ct).ConfigureAwait(false))
        {
            var spec = RemoteCommands.Find(c.Command);
            var grace = spec?.ExecutionGrace ?? TimeSpan.FromMinutes(3);
            DeviceCommand? next = c.State switch
            {
                CommandStates.Pending when now > c.ExpiresUtc => c with
                {
                    State = CommandStates.Timeout, CompletedUtc = now,
                    Message = "Cihaz komutu süresi içinde almadı (çevrimdışı ya da Agent sürümü uzaktan komutu desteklemiyor). Komut SONRADAN UYGULANMAZ.",
                },
                CommandStates.Delivered or CommandStates.Running when now > c.ExpiresUtc + grace => c with
                {
                    State = CommandStates.Timeout, CompletedUtc = now,
                    Message = "Cihaz komutu aldı ama süresi içinde sonuç bildirmedi. Gerçekleşip gerçekleşmediği doğrulanamadı.",
                },
                _ => null,
            };
            if (next is null) continue;
            await store.UpdateCommandAsync(next, c.State, await ResultAuditAsync(next, now, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        }
    }

    private async Task<AuditEntry> ResultAuditAsync(DeviceCommand c, DateTime now, CancellationToken ct) =>
        new(0, now, c.CreatedBy, "uzaktan-komut-sonuc", await TargetTextAsync(c, ct).ConfigureAwait(false),
            $"Komut: {SpecName(c.Command)} — {CommandStates.Name(c.State)}: {c.Message}", c.ClientIp, c.State == CommandStates.Succeeded);

    private async Task<string> TargetTextAsync(DeviceCommand c, CancellationToken ct)
    {
        string pc = (await store.GetComputerAsync(c.ComputerId, ct).ConfigureAwait(false))?.Name ?? $"#{c.ComputerId}";
        if (c.ReaderUid.Length == 0) return pc;
        string reader = (await store.ListReadersAsync(ct).ConfigureAwait(false))
            .FirstOrDefault(r => string.Equals(r.DeviceUid, c.ReaderUid, StringComparison.OrdinalIgnoreCase))?.Name ?? c.ReaderUid;
        return pc + " / " + reader;
    }

    // ===================================================================== görünüm

    public static string SpecName(string code) => RemoteCommands.Find(code)?.Name ?? code;

    public static object Dto(DeviceCommand c, IReadOnlyDictionary<long, string> computers, IReadOnlyDictionary<string, string> readers)
    {
        JsonElement? result = null;
        if (c.Result.Length > 0)
        {
            try
            {
                using var doc = JsonDocument.Parse(c.Result);
                result = doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                // Bozuk sonuç metni gösterilmez (yalnızca ileti).
            }
        }
        return new
        {
            uid = c.Uid,
            computerId = c.ComputerId,
            computer = computers.GetValueOrDefault(c.ComputerId, $"#{c.ComputerId}"),
            readerUid = c.ReaderUid,
            reader = c.ReaderUid.Length == 0 ? "" : readers.GetValueOrDefault(c.ReaderUid, c.ReaderUid),
            command = c.Command,
            commandName = SpecName(c.Command),
            state = c.State,
            stateName = CommandStates.Name(c.State),
            final = CommandStates.IsFinal(c.State),
            createdUtc = c.CreatedUtc,
            createdBy = c.CreatedBy,
            expiresUtc = c.ExpiresUtc,
            deliveredUtc = c.DeliveredUtc,
            startedUtc = c.StartedUtc,
            completedUtc = c.CompletedUtc,
            message = c.Message,
            raceState = c.RaceState,
            confirmed = c.Confirmed,
            result,
        };
    }

    private static string Short(string uid) => uid.Length > 8 ? uid[..8] : uid;

    private static string Clean(string? text, int max)
    {
        var sb = new StringBuilder();
        foreach (char ch in (text ?? "").Trim())
        {
            if (sb.Length >= max) break;
            if (ch == '\n' || !char.IsControl(ch)) sb.Append(ch);
        }
        return sb.ToString();
    }
}
