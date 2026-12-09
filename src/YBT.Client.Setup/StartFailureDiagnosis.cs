using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Text;
using Ybt.Agent.Core.Security;
using Ybt.Agent.Core.Service;

namespace Ybt.Client.Setup;

/// <summary>Agent'ın servis dışında doğrudan çalıştırılması (<c>YBT.Agent.exe --version</c>) sonucu.</summary>
/// <param name="Started">Süreç oluşturulabildi mi (Windows yürütmeye izin verdi mi).</param>
/// <param name="Win32Error">Süreç oluşturulamadıysa Windows hata kodu (4551 = Uygulama Denetimi engeli).</param>
public sealed record DirectLaunchResult(bool Started, int? ExitCode, int? Win32Error, string Output, string? Problem);

/// <summary>Başlatma hatasının sınıfı (sertifika güveni servis başlangıcından AYRI değerlendirilir).</summary>
public enum StartFailureKind
{
    /// <summary>Windows Uygulama Denetimi (Smart App Control / App Control for Business) programı ya da DLL'ini engelledi.</summary>
    ApplicationControl,
    /// <summary>Program çalışabiliyor; servis olarak başlarken Agent'ın kendisi hata verdi (çıkış kodu / Agent kaydı).</summary>
    AgentError,
    /// <summary>Servis Windows'un bekleme süresi içinde "çalışıyor" durumuna geçmedi.</summary>
    Timeout,
    /// <summary>Servis çalışıyor ama IPC yanıtı yok / farklı sürüm.</summary>
    Ipc,
    /// <summary>Kanıt yetersiz: neden belirlenemedi (kayıt dosyasına bakılmalı).</summary>
    Unknown,
}

/// <summary>
/// Revizyon 69: Agent servisi başlatılamadığında gerçek nedeni kanıtla ayırır ve kalıcı tanılama dosyasına yazar. YALNIZCA OKUR — güvenlik
/// ayarı, politika, günlük, güven deposu DEĞİŞTİRİLMEZ. Kanıtlar: servisin Windows çıkış kodları (QueryServiceStatusEx), Agent'ın servis dışında
/// doğrudan çalıştırılması (<c>--version</c>; yan etkisi yok), Code Integrity olayları (3004 / 3033 / 3034 / 3076 / 3077 / 3089), Service Control
/// Manager olayları, .NET Runtime / Application Error olayları, Agent'ın kendi kaydı, dosyaların imza durumu. "İmzalayan sertifikaya güvenilmiyor"
/// (0x800B0109) TEK BAŞINA bir başlatma hatası değildir — bu bilgisayarda aynı imzalı Agent servis olarak çalışır (Revizyon 69 yükseltme testi).
/// </summary>
public static class StartFailureDiagnosis
{
    /// <summary>ERROR_SYSTEM_INTEGRITY_POLICY_VIOLATION: "Uygulama Denetimi ilkesi bu dosyayı engelledi".</summary>
    public const int ErrorIntegrityPolicyViolation = 4551;
    public const int ErrorServiceRequestTimeout = 1053;
    public const int ErrorProcessAborted = 1067;
    public const int ErrorServiceSpecific = 1066;
    public const int ErrorInvalidImageHash = 577;

    public static string Win32Text(int code) => code switch
    {
        0 => "0 (hata yok)",
        ErrorIntegrityPolicyViolation => "4551 — Windows Uygulama Denetimi (Smart App Control / App Control) bu dosyayı ENGELLEDİ",
        ErrorInvalidImageHash => "577 — Windows dosyanın dijital imzasını doğrulayamadı (görüntü özeti geçersiz)",
        ErrorServiceRequestTimeout => "1053 — servis Windows'un bekleme süresi içinde yanıt vermedi",
        ErrorProcessAborted => "1067 — servis süreci beklenmedik şekilde sonlandı",
        ErrorServiceSpecific => "1066 — servis kendi hata kodunu döndürdü",
        5 => "5 — erişim reddedildi",
        2 => "2 — dosya bulunamadı",
        _ => code.ToString(System.Globalization.CultureInfo.InvariantCulture) + " — " + new Win32Exception(code).Message,
    };

    /// <summary>
    /// Kanıtlardan sınıf çıkarır (saf işlev; testli). Önce Uygulama Denetimi (4551 / 3077 / 3033 / 577), sonra doğrudan çalışma ile servis
    /// çıkış kodları. Sertifika güveni (0x800B0109) sınıflandırmaya KATILMAZ.
    /// </summary>
    public static StartFailureKind Classify(DirectLaunchResult? direct, ServiceStatusInfo? status, IReadOnlyList<CodeIntegrityBlock> blocks, bool timedOut, bool ipcOnly)
    {
        if (blocks.Any(b => b.EventId is 3077 or 3033 or 3004)) return StartFailureKind.ApplicationControl;
        if (direct?.Win32Error is ErrorIntegrityPolicyViolation or ErrorInvalidImageHash) return StartFailureKind.ApplicationControl;
        if (status?.Win32ExitCode is ErrorIntegrityPolicyViolation or ErrorInvalidImageHash) return StartFailureKind.ApplicationControl;
        if (ipcOnly) return StartFailureKind.Ipc;
        if (direct is { Started: true, ExitCode: 0 } && status is { } s && (s.Win32ExitCode is ErrorServiceSpecific or ErrorProcessAborted || s.ServiceExitCode != 0))
            return StartFailureKind.AgentError;
        if (timedOut || status?.Win32ExitCode == ErrorServiceRequestTimeout) return StartFailureKind.Timeout;
        if (direct is { Started: true } && direct.ExitCode != 0) return StartFailureKind.AgentError;
        return StartFailureKind.Unknown;
    }

    public static string KindText(StartFailureKind kind) => kind switch
    {
        StartFailureKind.ApplicationControl =>
            "WINDOWS UYGULAMA DENETİMİ ENGELİ (Smart App Control / App Control). Kurum içi (kendinden imzalı) sertifika Smart App Control tarafından " +
            "kabul edilmez; sertifikanın Güvenilen Kök / Güvenilen Yayımcı deposuna eklenmesi SAC için YETMEZ. Çözüm bilgi işlem kararıdır: " +
            "App Control for Business ilkesinde YBT yayıncı / özet kuralı ya da Microsoft güvenilen kök programındaki bir sağlayıcıdan sertifika " +
            "(docs\\CLIENT_KURULUM.md 5). Windows güvenlik ayarlarını KAPATMAYIN.",
        StartFailureKind.AgentError => "Program çalışabiliyor; Agent servis olarak başlarken KENDİ hatasını verdi (çıkış kodu ve Agent kaydı aşağıda).",
        StartFailureKind.Timeout => "Servis Windows'un bekleme süresi içinde başlamadı (zaman aşımı). Kayıtlar aşağıda.",
        StartFailureKind.Ipc => "Servis çalışıyor ama YBT Agent IPC yanıtı alınamadı (boru / sürüm). Kayıtlar aşağıda.",
        _ => "Neden kanıtla belirlenemedi; tanılama dosyasındaki Windows kayıtlarına bakın.",
    };

    /// <summary>Agent'ı servis DIŞINDA <c>--version</c> ile çalıştırır (yan etkisi yok: veri / boru / servis açmaz).</summary>
    public static DirectLaunchResult LaunchDirect(string agentExe, TimeSpan timeout)
    {
        try
        {
            var psi = new ProcessStartInfo(agentExe, "--version")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(agentExe)!,
            };
            using var p = Process.Start(psi);
            if (p is null) return new(false, null, null, "", "süreç oluşturulamadı");
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeout))
            {
                try
                {
                    p.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Süreç bu arada kendiliğinden kapandı; sonlandıracak bir şey kalmadı.
                }
                return new(true, null, null, "", $"{timeout.TotalSeconds:0} sn içinde bitmedi");
            }
            string output = (stdout.Result + " " + stderr.Result).Trim();
            return new(true, p.ExitCode, null, output.Length > 400 ? output[..400] : output, null);
        }
        catch (Win32Exception ex)
        {
            return new(false, null, ex.NativeErrorCode, "", ex.Message);
        }
    }

    /// <summary>Kanıtları toplar, sınıflandırır ve kalıcı tanılama dosyasına yazar. Dönüş: (sınıf, özet satırı, dosya yolu).</summary>
    public static (StartFailureKind Kind, string Summary, string? File) Collect(
        string serviceName, string installDir, string agentExe, string logsDir, DateTime startedUtc, bool timedOut, bool ipcOnly, string startProblem)
    {
        var sb = new StringBuilder();
        void L(string s) => sb.AppendLine(s);
        L($"YBT Agent başlatma tanılaması — {DateTime.Now:yyyy-MM-dd HH:mm:ss} — bilgisayar {Environment.MachineName}");
        L("Sorun: " + startProblem);
        L("");

        ServiceStatusInfo? status = null;
        try
        {
            status = ServiceControl.Query(serviceName);
            L($"Servis durumu: {status.State}; Win32 çıkış kodu {Win32Text(status.Win32ExitCode)}; servise özgü çıkış kodu {status.ServiceExitCode}");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            L("Servis durumu okunamadı: " + ex.Message);
        }

        var direct = File.Exists(agentExe) ? LaunchDirect(agentExe, TimeSpan.FromSeconds(30)) : null;
        L(direct is null ? "Doğrudan çalıştırma: Agent dosyası yok."
            : direct.Started
                ? $"Doğrudan çalıştırma (YBT.Agent.exe --version, servis dışı): süreç OLUŞTU, çıkış {direct.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—"}, çıktı \"{direct.Output}\"{(direct.Problem is null ? "" : " — " + direct.Problem)}"
                : $"Doğrudan çalıştırma (YBT.Agent.exe --version, servis dışı): süreç OLUŞTURULAMADI — Windows hata {Win32Text(direct.Win32Error ?? 0)} ({direct.Problem})");

        var blocks = CodeIntegrityLog.BlocksSince(startedUtc.AddSeconds(-5), installDir);
        L($"Code Integrity olayları (bu klasör, {startedUtc.ToLocalTime():HH:mm:ss} sonrası): {(blocks.Count == 0 ? "yok" : string.Join(" | ", blocks.Select(b => b.Describe())))}");

        L("");
        L("Dosyaların imza durumu (Windows doğrulaması; 'güvenmiyor' tek başına başlatma hatası DEĞİLDİR):");
        foreach (string f in Directory.Exists(installDir)
                     ? Directory.EnumerateFiles(installDir, "*.*", SearchOption.AllDirectories)
                         .Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                     : [])
        {
            L($"  {Path.GetRelativePath(installDir, f)}: {Authenticode.Describe(f)}");
        }

        L("");
        ReadEvents(sb, "System", "Provider[@Name='Service Control Manager']", startedUtc, e => e.Contains(serviceName, StringComparison.OrdinalIgnoreCase));
        ReadEvents(sb, "Application", "Provider[@Name='.NET Runtime'] or Provider[@Name='Application Error']", startedUtc,
            e => e.Contains("YBT.Agent", StringComparison.OrdinalIgnoreCase));
        ReadEvents(sb, CodeIntegrityLog.LogName, "EventID=3004 or EventID=3033 or EventID=3034 or EventID=3076 or EventID=3077 or EventID=3089", startedUtc,
            e => e.Contains("YBT", StringComparison.OrdinalIgnoreCase));

        L("");
        L("Agent kaydı (son satırlar):");
        try
        {
            var last = Directory.Exists(logsDir)
                ? new DirectoryInfo(logsDir).GetFiles("agent-*.log").OrderBy(f => f.LastWriteTimeUtc).LastOrDefault()
                : null;
            // Yalnızca bu denemenin satırları (satır başı "yyyy-MM-dd HH:mm:ss" yerel saat).
            var since = startedUtc.ToLocalTime().AddSeconds(-2);
            var lines = last is null ? [] : File.ReadLines(last.FullName)
                .Where(l => l.Length >= 19 && DateTime.TryParseExact(l[..19], "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var t) && t >= since)
                .TakeLast(40).ToList();
            if (lines.Count == 0) L("  (bu denemede Agent kayıt yazmadı — süreç Agent koduna ulaşmadan durmuş olabilir: Uygulama Denetimi / yükleme hatası)");
            else foreach (string line in lines) L("  " + line);
        }
        catch (IOException ex)
        {
            L("  okunamadı: " + ex.Message);
        }

        var kind = Classify(direct, status, blocks, timedOut, ipcOnly);
        string summary = $"Neden: {KindText(kind)}" +
                         (status is null ? "" : $" Servis Win32 kodu: {Win32Text(status.Win32ExitCode)}; servise özgü kod {status.ServiceExitCode}.") +
                         (direct is null ? "" : direct.Started ? $" Doğrudan çalıştırma: çıkış {direct.ExitCode}." : $" Doğrudan çalıştırma OLMADI: {Win32Text(direct.Win32Error ?? 0)}.");
        sb.Insert(0, "SINIF: " + kind + Environment.NewLine + summary + Environment.NewLine + Environment.NewLine);

        string? file = null;
        try
        {
            Directory.CreateDirectory(logsDir);
            file = Path.Combine(logsDir, $"kurulum-tanilama-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            file = null;   // Yazılamadıysa özet kurulum kaydında ve pencerede kalır.
        }
        return (kind, summary, file);
    }

    /// <param name="condition">System[...] içindeki koşul (ör. "EventID=3077 or EventID=3033"); zaman süzgeci burada eklenir.</param>
    private static void ReadEvents(StringBuilder sb, string log, string condition, DateTime sinceUtc, Func<string, bool> relevant)
    {
        sb.AppendLine($"Windows kaydı: {log}");
        try
        {
            long ms = Math.Max(1000, (long)(DateTime.UtcNow - sinceUtc).TotalMilliseconds + 5000);
            string q = $"*[System[({condition}) and TimeCreated[timediff(@SystemTime) <= {ms}]]]";
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, q));
            int n = 0;
            for (var e = reader.ReadEvent(); e is not null && n < 40; e = reader.ReadEvent())
            {
                using (e)
                {
                    string text;
                    try
                    {
                        text = e.FormatDescription() ?? e.ToXml();
                    }
                    catch (EventLogException)
                    {
                        text = e.ToXml();
                    }
                    if (!relevant(text)) continue;
                    text = text.ReplaceLineEndings(" ");
                    sb.AppendLine($"  {e.TimeCreated:HH:mm:ss} olay {e.Id}: {(text.Length > 700 ? text[..700] : text)}");
                    n++;
                }
            }
            if (n == 0) sb.AppendLine("  (ilgili kayıt yok)");
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or InvalidOperationException)
        {
            sb.AppendLine("  okunamadı: " + ex.Message);
        }
    }
}
