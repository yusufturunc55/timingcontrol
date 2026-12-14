using System.Windows.Media;
using Timing.App;
using Timing.Protocol;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>Revizyon 73: açık yarışın merkezi sunucuya aktarım durumu (reader ve bilgisayar bağlantı renklerinden AYRI gösterge).</summary>
public enum RaceSendState
{
    /// <summary>Gri: henüz gönderilmedi (ya da gönderilemez yarış).</summary>
    NotSent,
    /// <summary>Turuncu: gönderildikten sonra yarış değişti / sunucudaki kayıt farklı / şu an doğrulanamıyor.</summary>
    NeedsUpdate,
    /// <summary>Yeşil: sunucudaki kayıt bu yarışla aynı (sunucudan doğrulandı).</summary>
    Synced,
    /// <summary>Kırmızı: son gönderme başarısız.</summary>
    Failed,
}

public sealed record RaceSendOutcome(bool Ok, string Message, IReadOnlyList<RaceSendProblem> Problems, int Revision = 0, bool Changed = false);

/// <summary>
/// Revizyon 73: "Yarışı Sunucuya Gönder" — ön kontrol, gönderme, görev dağıtım durumu. Sunucu yokken yarış zamanlaması, doğrudan bağlı reader'lar ve
/// yerel yarış yönetimi ETKİLENMEZ. "Alındı" yalnızca YBT Agent'ın gerçek onayıdır.
/// </summary>
public sealed partial class MainViewModel
{
    private CentralRaceStatus? _raceStatus;
    private EventRuntime? _raceStatusOf;
    private EventRuntime? _sendFailedOf;
    private string _sendFailedText = "";
    private DateTime _nextSendStateUtc = DateTime.MinValue;
    private Task? _raceStatusTask;
    private RaceSendState _raceSendState;
    private string _raceSendTip = "";
    private bool _raceSending;

    public RaceSendState RaceSendState
    {
        get => _raceSendState;
        private set
        {
            if (Set(ref _raceSendState, value)) Raise(nameof(RaceSendBrush));
        }
    }

    public string RaceSendTip { get => _raceSendTip; private set => Set(ref _raceSendTip, value); }

    public bool RaceSending { get => _raceSending; private set => Set(ref _raceSending, value); }

    public Brush RaceSendBrush => Theme.Brush(_raceSendState switch
    {
        RaceSendState.Synced => "GreenBrush",
        RaceSendState.NeedsUpdate => "AmberBrush",
        RaceSendState.Failed => "RedBrush",
        _ => "MutedBrush",
    });

    /// <summary>Açık yarışın sunucudaki son (30 sn'den yeni) dağıtım durumu; bilinmiyorsa null.</summary>
    public CentralRaceStatus? CentralRace =>
        _raceStatus is { } s && ReferenceEquals(_raceStatusOf, Runtime) && DateTime.UtcNow - s.CheckedUtc <= CentralStatusMaxAge ? s : null;

    private void RaceSendTick()
    {
        var now = DateTime.UtcNow;
        if (now < _nextSendStateUtc) return;
        _nextSendStateUtc = now + TimeSpan.FromSeconds(10);
        if (Runtime is { IsBulkUpdating: true }) return;
        UpdateRaceSendState();
        if (_raceStatusTask is { IsCompleted: false } || Runtime is not { DataClass: DataClass.Real, CentralRaceSent: not null } || !CentralRaceClient.HasSendKey(CentralSync, CentralServerUrl)) return;
        _raceStatusTask = RefreshRaceStatusAsync();
    }

    public async Task RefreshRaceStatusAsync()
    {
        try
        {
            if (Runtime is not { } rt || rt.CentralRaceUid is not { } uid) return;
            var s = await CentralRaceClient.RaceStatusAsync(CentralSync, CentralServerUrl, uid);
            if (!ReferenceEquals(rt, Runtime)) return;
            (_raceStatus, _raceStatusOf) = (s, rt);
            UpdateRaceSendState();
        }
        catch (Exception ex)
        {
            _log.Error("Yarış dağıtım durumu (yerel çalışma etkilenmez)", ex);
        }
    }

    /// <summary>Göstergeyi gerçek bilgiden yeniden hesaplar (yerel yarış özeti + sunucunun bildirdiği revizyon).</summary>
    public void UpdateRaceSendState() => (RaceSendState, RaceSendTip) = ComputeRaceSendState();

    private (RaceSendState, string) ComputeRaceSendState()
    {
        static string L(string tr, string en) => Loc.Instance.Language == "en" ? en : tr;
        if (Runtime is not { } rt) return (RaceSendState.NotSent, L("Açık yarış yok.", "No race is open."));
        if (rt.DataClass != DataClass.Real) return (RaceSendState.NotSent, L("Simülasyon yarışı sunucuya gönderilmez.", "Simulation races are not sent."));
        if (ReferenceEquals(_sendFailedOf, rt)) return (RaceSendState.Failed, L("Gönderme başarısız: ", "Send failed: ") + _sendFailedText);
        if (rt.CentralRaceSent is not { } sent || rt.CentralRaceUid is null) return (RaceSendState.NotSent, L("Yarış henüz sunucuya gönderilmedi.", "Not sent yet."));
        if (!CentralInventoryCache.SameServer(sent.Server, CentralServerUrl)) return (RaceSendState.NotSent, L("Yarış şimdiki sunucuya gönderilmedi.", "Not sent to the current server."));
        if (rt.CentralConfigHash() != sent.Hash) return (RaceSendState.NeedsUpdate, L("Yarış değişti; güncellemek için yeniden gönderin.", "The race changed; send again."));
        if (CentralRace is not { } s || (!s.Ok && s.Code != 404))
            return (RaceSendState.NeedsUpdate, L("Sunucudaki kayıt şu an doğrulanamıyor: ", "Cannot verify right now: ") + (_raceStatus is { Ok: false } f ? f.Message : L("denetleniyor", "checking")));
        if (!s.Ok || !s.Published || s.Revision != sent.Revision) return (RaceSendState.NeedsUpdate, L("Sunucudaki yarış bu kayıttan farklı; yeniden gönderin.", "The server copy differs; send again."));
        return (RaceSendState.Synced, L($"Sunucuyla eşit (revizyon {s.Revision}). ", $"Synced (revision {s.Revision}). ") + TaskSummary(s));
    }

    /// <summary>"8 bilgisayara görev atandı. 6 bilgisayar görevi aldı. …" — yalnızca sunucunun bildirdiği gerçek durum.</summary>
    public static string TaskSummary(CentralRaceStatus s)
    {
        int n = s.Computers.Count, got = s.Computers.Count(c => c.Task == "received");
        int offline = s.Computers.Count(c => c.Task != "received" && c.Connection != "online"), pending = n - got - offline;
        if (n == 0) return "Saha bilgisayarı görevi yok (reader'lar ana makineye bağlı).";
        return $"{n} bilgisayara görev atandı. {got} bilgisayar görevi aldı."
            + (pending > 0 ? $" {pending} bilgisayarın onayı bekleniyor." : "") + (offline > 0 ? $" {offline} bilgisayarın bağlantısı bekleniyor." : "");
    }

    /// <summary>
    /// Ön kontrol + gönderme + görev dağıtma. <paramref name="sameRace"/>: sunucudaki aynı kimlikli kaydın TARİHİ farklıysa sorulur
    /// (true = aynı yarış, güncelle; false = ayrı yarış, yeni kimlik; null = vazgeç).
    /// </summary>
    public async Task<RaceSendOutcome> SendRaceAsync(Action<int>? stage = null, Func<CentralExistingRace, string, bool?>? sameRace = null)
    {
        if (RaceSending) return new(false, "Yarış zaten gönderiliyor.", []);
        if (Runtime is not { } rt) return new(false, "Açık yarış yok.", []);
        RaceSending = true;
        try
        {
            var result = await SendCoreAsync(rt, stage, sameRace);
            if (ReferenceEquals(rt, Runtime))
            {
                _sendFailedOf = result.Ok ? null : rt;
                _sendFailedText = result.Problems.Count > 0 ? result.Problems[0].Where + " — " + result.Problems[0].Text : result.Message;
                if (result.Ok) rt.LogInfo($"Yarış merkezi sunucuya gönderildi (revizyon {result.Revision}{(result.Changed ? "" : ", değişiklik yok")}).");
                else rt.LogWarn("Yarış merkezi sunucuya gönderilemedi: " + _sendFailedText);
            }
            return result;
        }
        catch (Exception ex)
        {
            _log.Error("Yarış merkezi sunucuya gönderilemedi", ex);
            if (ReferenceEquals(rt, Runtime)) (_sendFailedOf, _sendFailedText) = (rt, ex.Message);
            return new(false, "Yarış gönderilemedi: " + ex.Message, []);
        }
        finally
        {
            RaceSending = false;
            UpdateRaceSendState();
        }
    }

    private async Task<RaceSendOutcome> SendCoreAsync(EventRuntime rt, Action<int>? stage, Func<CentralExistingRace, string, bool?>? sameRace)
    {
        const string Refused = "Yarış gönderilmedi; önce aşağıdaki sorunları giderin.";
        stage?.Invoke(0);   // yarış yapılandırması
        var (uid, body, problems) = rt.BuildCentralPublish(check: true);
        if (problems.Count > 0 || uid is null || body is null) return new(false, Refused, problems);
        stage?.Invoke(1);   // sunucu, yetki ve cihazlar (sunucuda hiçbir şey yazılmaz)
        var check = await CentralRaceClient.PublishAsync(CentralSync, CentralServerUrl, uid, body);
        if (!ReferenceEquals(rt, Runtime)) return new(false, "Yarış kapatıldı; gönderilmedi.", []);
        if (check.Existing is { } old && old.Date.Length > 0 && old.Date != body.Date)
        {
            switch (sameRace?.Invoke(old, body.Date))
            {
                case true:
                    break;
                case false:
                    rt.ResetCentralIdentity();
                    (uid, body, problems) = rt.BuildCentralPublish(check: true);
                    if (uid is null || body is null) return new(false, Refused, problems);
                    check = await CentralRaceClient.PublishAsync(CentralSync, CentralServerUrl, uid, body);
                    break;
                default:
                    return new(false, "Gönderme iptal edildi; sunucudaki kayıt değişmedi.", []);
            }
        }
        if (check.Problems.Count > 0) return new(false, Refused, check.Problems);
        if (!check.Ok) return new(false, check.Message, []);
        stage?.Invoke(2);   // gönderme ve görev dağıtma
        var r = await CentralRaceClient.PublishAsync(CentralSync, CentralServerUrl, uid, body with { CheckOnly = false });
        if (!ReferenceEquals(rt, Runtime)) return new(false, "Gönderme sırasında yarış kapatıldı; yarışı yeniden açıp durumu denetleyin.", []);
        if (r.Problems.Count > 0) return new(false, Refused, r.Problems);
        if (!r.Ok) return new(false, r.Message, []);
        rt.MarkCentralSent(new(CentralServerUrl, EventRuntime.HashOf(body), r.Revision, DateTime.UtcNow));
        await SendWebResultsAfterPublishAsync(rt);   // Revizyon 91: StartList + geçerli sonuçlar (başarısızlık yarış gönderimini geri almaz)
        stage?.Invoke(3);   // saha onayları
        _sendFailedOf = null;
        await RefreshRaceStatusAsync();
        return new(true, r.Changed ? "Yarış sunucuya başarıyla gönderildi." : "Yarış sunucuda zaten güncel.", [], r.Revision, r.Changed);
    }
}
