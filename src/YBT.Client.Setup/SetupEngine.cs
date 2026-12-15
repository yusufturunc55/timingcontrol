using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;
using Ybt.Agent.Core;
using Ybt.Agent.Core.Ipc;
using Ybt.Agent.Core.Security;
using Ybt.Agent.Core.Service;

namespace Ybt.Client.Setup;

/// <summary>Kurulum seçenekleri. Varsayılanlar saha kurulumudur; diğerleri yalıtılmış test kurulumu içindir.</summary>
public sealed record SetupOptions
{
    public static string DefaultInstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "YBT Client");

    public string InstallDir { get; init; } = DefaultInstallDir;
    public string DataRoot { get; init; } = AgentPaths.DefaultRoot;
    public string ServiceName { get; init; } = ServiceControl.DefaultName;
    public string PipeName { get; init; } = AgentOps.DefaultPipeName;
    public bool Shortcuts { get; init; } = true;
    public bool Launch { get; init; } = true;
    public bool Quiet { get; init; }

    public bool IsDefaultService => ServiceName == ServiceControl.DefaultName;

    /// <summary>Program Ekle / Kaldır anahtarı (test kurulumu ayrı anahtar kullanır, saha kurulumunu etkilemez).</summary>
    public string UninstallKey => IsDefaultService ? "YBTClient" : "YBTClient." + ServiceName;

    public string ShortcutName => IsDefaultService ? "YBT Client.lnk" : $"YBT Client ({ServiceName}).lnk";

    public string ClientExe => Path.Combine(InstallDir, "YBT.Client.exe");
    public string AgentExe => Path.Combine(InstallDir, "Agent", "YBT.Agent.exe");
    public string SetupExe => Path.Combine(InstallDir, "YBT-Client-Setup.exe");
    public string StateFile => Path.Combine(InstallDir, "kurulum.json");

    /// <summary>Client'a verilecek ortak bağımsız değişkenler (varsayılan kurulumda boş).</summary>
    public string ClientArgs => IsDefaultService ? "" : $"--pipe \"{PipeName}\" --service-name \"{ServiceName}\"";

    public string AgentServiceCommand => $"\"{AgentExe}\" --service" +
        (DataRoot == AgentPaths.DefaultRoot ? "" : $" --root \"{DataRoot}\"") +
        (PipeName == AgentOps.DefaultPipeName ? "" : $" --pipe \"{PipeName}\"") +
        (IsDefaultService ? "" : $" --service-name \"{ServiceName}\"");

    /// <summary>Bütün kullanıcıların masaüstü kısayolu (Ortak Masaüstü).</summary>
    public string DesktopShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), ShortcutName);

    /// <summary>Bütün kullanıcıların Başlat menüsü kısayolu (doğrudan Programlar altında; alt klasörsüz, kolay bulunur).</summary>
    public string StartMenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), ShortcutName);

    /// <summary>Oturum açılışında Client'ı bildirim alanında başlatan kısayol.</summary>
    public string StartupShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), ShortcutName);

    /// <summary>0.12.0'da Başlat menüsü kısayolunun yeri (YBT alt klasörü); yükseltmede / kaldırmada temizlenir.</summary>
    public string LegacyStartMenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "YBT", ShortcutName);

    public IEnumerable<string> ShortcutFiles()
    {
        yield return DesktopShortcut;
        yield return StartMenuShortcut;
        yield return StartupShortcut;
        yield return LegacyStartMenuShortcut;
    }
}

/// <summary>Kurulu durumun kaydı (<c>kurulum.json</c>, program klasöründe; kaldırma ve yükseltme bunu okur). Gizli bilgi İÇERMEZ.</summary>
public sealed record InstallState(string Version, string InstallDir, string DataRoot, string ServiceName, string PipeName, bool Shortcuts, DateTime InstalledUtc);

/// <summary>Kurulum hatası (kullanıcıya gösterilen metin).</summary>
public sealed class SetupException(string message) : Exception(message);

/// <summary>
/// Revizyon 62: YBT Client + YBT Agent kurulum motoru. Kurulum / yükseltme:
/// yük doğrulanır → servis durdurulur → eski program dosyaları ".eski" olarak saklanır, yenileri kopyalanır (hata olursa geri konur)
/// → servis kaydı (otomatik başlangıç, LocalService, yeniden başlatma) → veri klasörü izinleri → servis başlatılır ve IPC ile sürüm
/// doğrulanır → kısayollar, Program Ekle / Kaldır kaydı. Veri klasörü (Agent ID, yapılandırma, yerel veritabanı) yükseltmede ve
/// kaldırmada KORUNUR. Kaldırma yalnızca bilinen program dosyalarını siler.
/// </summary>
public sealed class SetupEngine(SetupOptions options, Action<string> output)
{
    private readonly SetupOptions _o = options;
    private AgentLog? _log;

    public static string Version => AgentVersion.Text;

    private void Say(string text)
    {
        output(text);
        _log?.Info(text);
    }

    public static bool IsElevated
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public static Stream? OpenPayload() => Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip");

    /// <summary>Revizyon 64: paketleme sırasında yazılan yük özetleri ("sha256  yol" satırları; tools\client-paketle.ps1).</summary>
    public static Stream? OpenPayloadManifest() => Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.sha256");

    /// <summary>Yükte bulunması ZORUNLU dosyalar (zip içi yol, '/' ayraçlı).</summary>
    public static readonly string[] RequiredPayloadFiles = ["YBT.Client.exe", "Agent/YBT.Agent.exe"];

    /// <summary>
    /// Revizyon 66: yük = program klasörü ağacı (kök: Client + DLL'leri, Agent/: Agent + DLL'leri). Yalnızca bu iki klasörde, yalnızca
    /// .exe / .dll, alt yol / ".." YOK — yük program klasörü dışına dosya yazdıramaz.
    /// </summary>
    public static bool IsAllowedPayloadPath(string rel)
    {
        string name = rel.StartsWith("Agent/", StringComparison.Ordinal) ? rel["Agent/".Length..] : rel;
        if (name.Length == 0 || name.Contains('/') || name.Contains('\\') || name.Contains("..", StringComparison.Ordinal)) return false;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        string ext = Path.GetExtension(name);
        return ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Kurulu program dosyalarının listesi (kaldırma bunu okur; yükteki DLL'ler sürümden sürüme değişebilir).</summary>
    public string InstalledListFile => Path.Combine(_o.InstallDir, "kurulu-dosyalar.txt");

    /// <summary>Revizyon 69: servisin "çalışıyor" durumuna geçmesi için beklenen en uzun süre (ilk çalıştırmada Windows dosya denetimi gecikmesi).</summary>
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Revizyon 69: servis "çalışıyor" olana dek bekler; servis hata koduyla DURURSA hemen döner (Windows'un 5 / 30 / 60 sn yeniden başlatma
    /// denemeleri başarısızlığı gizlemesin, kurulum boşuna 90 sn beklemesin). Zaman aşımında son durum döner.
    /// </summary>
    private static ServiceStatusInfo WaitForStart(string name, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            var st = ServiceControl.Query(name);
            if (st.State == ServiceRunState.Running) return st;
            if (st.State == ServiceRunState.Stopped && (st.Win32ExitCode != 0 || st.ServiceExitCode != 0)) return st;
            if (DateTime.UtcNow >= until) return st;
            Thread.Sleep(250);
        }
    }

    /// <summary>
    /// Revizyon 64: yük bütünlüğü — gömülü özet listesi ile zip içindeki her dosyanın SHA-256'sı karşılaştırılır (diske yazılmadan).
    /// Beklenmeyen / eksik dosya ya da özet farkı → kurulum başlamadan durur.
    /// </summary>
    public static IReadOnlyDictionary<string, string> VerifyPayload()
    {
        using var manifestStream = OpenPayloadManifest() ?? throw new SetupException("Bu derlemede yük özet listesi (payload.sha256) yok; paket tools\\client-paketle.ps1 ile üretilmeli.");
        using var reader = new StreamReader(manifestStream);
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            if (line.Trim().Length == 0) continue;
            var parts = line.Split("  ", 2);
            if (parts.Length != 2 || parts[0].Length != 64) throw new SetupException("Yük özet listesi bozuk.");
            expected[parts[1].Trim()] = parts[0].ToLowerInvariant();
        }
        using var payload = OpenPayload() ?? throw new SetupException("Bu derlemede kurulum yükü yok (yalnızca tools\\client-paketle.ps1 ile üretilen YBT-Client-Setup.exe kurulum yapar).");
        using var zip = new ZipArchive(payload, ZipArchiveMode.Read);
        var names = zip.Entries.Where(e => e.Length > 0 || !e.FullName.EndsWith('/')).Select(e => e.FullName.Replace('\\', '/')).ToList();
        var bad = names.Where(n => !IsAllowedPayloadPath(n)).ToList();
        if (bad.Count > 0) throw new SetupException("Kurulum yükünde izin verilmeyen dosya yolu: " + string.Join(", ", bad));
        if (RequiredPayloadFiles.Any(r => !names.Contains(r, StringComparer.Ordinal)))
            throw new SetupException("Kurulum yükünde zorunlu dosya eksik: " + string.Join(", ", RequiredPayloadFiles.Where(r => !names.Contains(r, StringComparer.Ordinal))));
        if (!names.OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(expected.Keys.OrderBy(n => n, StringComparer.Ordinal)))
            throw new SetupException("Kurulum yükünün içeriği özet listesiyle aynı değil: " + string.Join(", ", names));
        foreach (var e in zip.Entries)
        {
            using var es = e.Open();
            string hash = Convert.ToHexString(SHA256.HashData(es)).ToLowerInvariant();
            if (hash != expected[e.FullName.Replace('\\', '/')]) throw new SetupException($"Kurulum yükü bozuk: {e.FullName} SHA-256 özeti paketlemedekiyle aynı değil.");
        }
        return expected;
    }

    public static string SelfSha256()
    {
        using var fs = File.OpenRead(Environment.ProcessPath!);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    private void CheckSafeLocations()
    {
        string install = Path.GetFullPath(_o.InstallDir).TrimEnd('\\');
        string data = Path.GetFullPath(_o.DataRoot).TrimEnd('\\');
        if (Path.GetPathRoot(install)!.TrimEnd('\\').Equals(install, StringComparison.OrdinalIgnoreCase)) throw new SetupException("Program klasörü sürücü kökü olamaz.");
        // C:\YBT gerçek yarış klasörüdür: program ya da Agent verisi oraya kurulmaz.
        string races = Path.GetFullPath(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "YBT")).TrimEnd('\\');
        foreach (var (what, p) in new[] { ("Program klasörü", install), ("Veri klasörü", data) })
        {
            if (p.Equals(races, StringComparison.OrdinalIgnoreCase) || p.StartsWith(races + "\\", StringComparison.OrdinalIgnoreCase))
                throw new SetupException($"{what} yarış klasörü ({races}) içinde olamaz.");
        }
        if (data.StartsWith(install + "\\", StringComparison.OrdinalIgnoreCase) || install.StartsWith(data + "\\", StringComparison.OrdinalIgnoreCase) || data.Equals(install, StringComparison.OrdinalIgnoreCase))
            throw new SetupException("Program klasörü ile veri klasörü ayrı olmalı (kaldırmada veri korunur).");
    }

    // ===================================================================== kurulum / yükseltme

    public int Install()
    {
        if (!IsElevated) throw new SetupException("Kurulum yönetici yetkisi ister (Windows izin penceresinde Evet deyin).");
        CheckSafeLocations();
        var paths = new AgentPaths(_o.DataRoot);
        paths.EnsureFolders();
        _log = new AgentLog(paths.Logs, "kurulum");
        Say($"YBT Client kurulumu başladı (sürüm {Version}, paket SHA-256 {SelfSha256()}).");
        Say($"Program klasörü: {_o.InstallDir} · Veri klasörü: {_o.DataRoot} · Servis: {_o.ServiceName}");

        // Revizyon 64: yük önce bellekte doğrulanır; geçici klasöre (%TEMP%) dosya AÇILMAZ, oradan program ÇALIŞTIRILMAZ.
        var hashes = VerifyPayload();
        Say("Kurulum yükü doğrulandı (SHA-256): " + string.Join(", ", hashes.Select(h => $"{h.Key} {h.Value[..12]}…")));
        var staged = new List<string>();
        var stagedPairs = new List<(string Stage, string Target)>();
        var startedUtc = DateTime.UtcNow;
        var previous = ReadState(_o.InstallDir);
        if (previous is not null && !previous.ServiceName.Equals(_o.ServiceName, StringComparison.OrdinalIgnoreCase))
            throw new SetupException($"Bu klasörde başka servis adıyla kurulum var ({previous.ServiceName}). Önce onu kaldırın.");
        var existing = ServiceControl.QueryConfig(_o.ServiceName);
        if (existing is not null && !existing.BinaryPath.Contains(_o.AgentExe, StringComparison.OrdinalIgnoreCase))
            throw new SetupException($"\"{_o.ServiceName}\" servisi başka bir konumdan kurulu ({existing.BinaryPath}). Önce o kurulumu kaldırın.");
        Say(previous is null && existing is null ? "Yeni kurulum." : $"Yükseltme / onarım (önceki sürüm {previous?.Version ?? "bilinmiyor"}). Agent ID, ayarlar ve yerel veri korunur.");

        try
        {
            // 1) Yeni dosyalar korumalı program klasörüne ".yeni" adıyla açılır (yalnızca yöneticiler / SYSTEM yazabilir), özetleri yeniden denetlenir.
            //    Sürüm, dosya çalıştırılmadan Windows sürüm bilgisinden okunur.
            Directory.CreateDirectory(Path.Combine(_o.InstallDir, "Agent"));
            ProtectProgramFolder(_o.InstallDir);
            using (var payload = OpenPayload()!)
            using (var zip = new ZipArchive(payload, ZipArchiveMode.Read))
            {
                foreach (var e in zip.Entries)
                {
                    string rel = e.FullName.Replace('\\', '/');
                    if (!IsAllowedPayloadPath(rel)) throw new SetupException("Kurulum yükünde izin verilmeyen dosya yolu: " + rel);
                    string target = Path.Combine(_o.InstallDir, rel.Replace('/', Path.DirectorySeparatorChar));
                    string stage = target + ".yeni";
                    staged.Add(stage);
                    stagedPairs.Add((stage, target));
                    e.ExtractToFile(stage, overwrite: true);
                    using var fs = File.OpenRead(stage);
                    if (Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant() != hashes[rel]) throw new SetupException($"Açılan dosyanın özeti uyuşmuyor: {rel}");
                }
            }
            string agentVersion = (FileVersionInfo.GetVersionInfo(_o.AgentExe + ".yeni").ProductVersion ?? "").Split('+')[0];
            if (agentVersion != Version) throw new SetupException($"Kurulum yükündeki Agent sürümü ({agentVersion}) paket sürümüyle ({Version}) aynı değil.");

            // 2) Servisi durdur, bu klasörden çalışan Client'ları kapat (Client yalnızca arayüzdür; veri Agent'tadır).
            bool wasRunning = ServiceControl.Query(_o.ServiceName).State == ServiceRunState.Running;
            StopService();
            CloseClients();
            EnsureOldAgentStopped();

            // 3) Program dosyaları (eski dosyalar ".eski" olarak saklanır; hata olursa geri konur).
            var copies = new List<(string Source, string Target)>(stagedPairs);
            if (!string.Equals(Path.GetFullPath(Environment.ProcessPath!), Path.GetFullPath(_o.SetupExe), StringComparison.OrdinalIgnoreCase))
                copies.Add((Environment.ProcessPath!, _o.SetupExe));
            var backups = new List<(string Backup, string Target)>();
            var createdFiles = new List<string>();
            try
            {
                foreach (var (source, target) in copies)
                {
                    if (File.Exists(target))
                    {
                        string bak = target + ".eski";
                        File.Copy(target, bak, overwrite: true);
                        backups.Add((bak, target));
                    }
                    else createdFiles.Add(target);
                    CopyWhenReleased(source, target);
                }
                File.WriteAllLines(InstalledListFile, stagedPairs.Select(p => Path.GetRelativePath(_o.InstallDir, p.Target)));
                // Revizyon 66: kurulan BÜTÜN program dosyalarının imza durumu (Windows doğrulaması) — Smart App Control yüklenen her DLL'i denetler.
                var sigLines = new List<string> { $"Setup {Authenticode.Describe(Environment.ProcessPath!)}" };
                sigLines.AddRange(stagedPairs.Select(p => $"{Path.GetRelativePath(_o.InstallDir, p.Target)} {Authenticode.Describe(p.Target)}"));
                File.WriteAllText(Path.Combine(_o.InstallDir, "SURUM.txt"),
                    $"YBT Client {Version}{Environment.NewLine}Kurulum: {DateTime.Now:dd.MM.yyyy HH:mm}{Environment.NewLine}" +
                    $"Dijital imza (Windows doğrulaması):{Environment.NewLine}  " + string.Join(Environment.NewLine + "  ", sigLines) + Environment.NewLine);
                Say("Dijital imza (Windows doğrulaması): " + string.Join(" · ", sigLines));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Say("Program dosyaları kopyalanamadı, önceki dosyalar geri konuyor: " + ex.Message);
                RestoreFiles(backups, createdFiles);
                if (wasRunning) TryStartService();
                throw new SetupException("Program dosyaları kopyalanamadı: " + ex.Message);
            }

            // 4) Servis kaydı + veri klasörü izinleri (yalnızca SYSTEM, Yöneticiler ve bu servis yazabilir).
            bool created = ServiceControl.InstallOrUpdate(new ServiceDefinition(_o.ServiceName,
                _o.IsDefaultService ? ServiceControl.DefaultDisplayName : $"{ServiceControl.DefaultDisplayName} ({_o.ServiceName})",
                ServiceControl.DefaultDescription, _o.AgentServiceCommand));
            Say(created ? $"Windows servisi oluşturuldu: {_o.ServiceName} (otomatik başlangıç, NT AUTHORITY\\LocalService)." : $"Windows servisi güncellendi: {_o.ServiceName}.");
            FolderAcl.Apply(paths, FolderAcl.ServiceSid(_o.ServiceName));
            Say("Veri klasörü izinleri uygulandı: " + _o.DataRoot);

            // 5) Başlat ve doğrula (IPC ile gerçek sürüm). Revizyon 66: Agent başlamazsa kurulum BAŞARILI GÖSTERİLMEZ — Windows Uygulama
            //    Denetimi (Smart App Control) kayıtları okunur (yalnızca okur), önceki program dosyaları geri konur, yeni kurulumda servis silinir.
            // Revizyon 69: başlatma hatasının GERÇEK nedeni (Windows hata kodu, doğrudan çalıştırma, Code Integrity / SCM / .NET olayları,
            //    Agent kaydı) geri almadan ÖNCE toplanır ve kalıcı tanılama dosyasına yazılır (StartFailureDiagnosis; yalnızca okur).
            //    Sertifika güveni (0x800B0109) ayrı satırdır, tek başına başlatma hatası sayılmaz. Bekleme 30 → 90 sn: ilk çalıştırmada
            //    Windows'un yeni dosya denetimi (Defender / Smart App Control) başlangıcı geciktirebilir; ölçülen süre kayda yazılır.
            string? startProblem = null;
            bool timedOut = false;
            var startWatch = Stopwatch.StartNew();
            try
            {
                ServiceControl.Start(_o.ServiceName);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                startProblem = $"Servis başlatılamadı: Windows hata {StartFailureDiagnosis.Win32Text(ex.NativeErrorCode)} ({ex.Message})";
            }
            if (startProblem is null)
            {
                var st = WaitForStart(_o.ServiceName, StartTimeout);
                if (st.State != ServiceRunState.Running)
                {
                    timedOut = st.State is ServiceRunState.StartPending;
                    startProblem = (timedOut ? $"Servis {StartTimeout.TotalSeconds:0} sn içinde başlamadı" : $"Servis {startWatch.Elapsed.TotalSeconds:0.0} sn sonra hatayla durdu") +
                                   $": {st.Text}; Win32 kodu {StartFailureDiagnosis.Win32Text(st.Win32ExitCode)}, servise özgü kod {st.ServiceExitCode}.";
                }
                else Say($"YBT Agent servisi {startWatch.Elapsed.TotalSeconds:0.0} sn'de başladı.");
            }
            string? agentReply = startProblem is null ? PingAgent(TimeSpan.FromSeconds(20)) : null;
            bool ipcOnly = false;
            if (startProblem is null && agentReply != Version)
            {
                ipcOnly = true;
                startProblem = $"Agent servisi çalışıyor ama IPC doğrulaması başarısız ({agentReply ?? "yanıt yok"}).";
            }
            if (startProblem is not null)
            {
                var (kind, summary, file) = StartFailureDiagnosis.Collect(_o.ServiceName, _o.InstallDir, _o.AgentExe, paths.Logs, startedUtc, timedOut, ipcOnly, startProblem);
                Say("KURULUM BAŞARISIZ — " + startProblem);
                Say(summary);
                Say(file is null ? "Tanılama dosyası yazılamadı." : "Ayrıntılı tanılama (Windows kayıtları, hata kodları): " + file);
                bool fresh = previous is null && existing is null;
                RollBack(backups, createdFiles, fresh, wasRunning);
                throw new SetupException($"KURULUM BAŞARISIZ ({kind}): {startProblem} {summary} Ayrıntı: {file ?? paths.Logs}");
            }
            Say($"YBT Agent servisi çalışıyor ve IPC ile yanıt verdi (sürüm {agentReply}).");
            foreach (var (bak, _) in backups) File.Delete(bak);

            // 6) Kısayollar, Program Ekle / Kaldır, kurulum kaydı.
            if (_o.Shortcuts) CreateShortcuts();
            WriteUninstallEntry();
            AtomicFile.WriteJson(_o.StateFile, new InstallState(Version, _o.InstallDir, _o.DataRoot, _o.ServiceName, _o.PipeName, _o.Shortcuts, DateTime.UtcNow));
            Say("Kurulum tamamlandı.");

            if (_o.Launch) LaunchClient();
            return 0;
        }
        finally
        {
            foreach (var f in staged)
            {
                try
                {
                    if (File.Exists(f)) File.Delete(f);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log?.Warn("Ara kurulum dosyası silinemedi: " + f + " — " + ex.Message);
                }
            }
        }
    }

    private static void RestoreFiles(List<(string Backup, string Target)> backups, List<string> createdFiles)
    {
        foreach (var (bak, target) in backups) File.Copy(bak, target, overwrite: true);
        foreach (var f in createdFiles)
        {
            if (File.Exists(f)) File.Delete(f);
        }
    }

    /// <summary>
    /// Revizyon 66: Agent başlatılamadı → servis durdurulur, önceki program dosyaları geri konur (yeni eklenenler silinir); yeni kurulumda
    /// servis kaydı da silinir (yarım kurulum bırakılmaz), yükseltmede önceki sürüm çalışıyorsa yeniden başlatılır. Veri klasörü DEĞİŞMEZ.
    /// </summary>
    private void RollBack(List<(string Backup, string Target)> backups, List<string> createdFiles, bool fresh, bool wasRunning)
    {
        try
        {
            StopService();
        }
        catch (SetupException ex)
        {
            Say("Geri alma: servis durdurulamadı: " + ex.Message);
        }
        try
        {
            RestoreFiles(backups, createdFiles);
            if (fresh)
            {
                if (ServiceControl.Delete(_o.ServiceName)) Say("Geri alma: yeni oluşturulan servis kaydı silindi: " + _o.ServiceName);
                foreach (var f in new[] { InstalledListFile, Path.Combine(_o.InstallDir, "SURUM.txt") })
                {
                    if (File.Exists(f)) File.Delete(f);
                }
                Say("Geri alma: program dosyaları kaldırıldı; kurulum YAPILMADI. Veri klasörü korundu.");
            }
            else
            {
                Say("Geri alma: önceki program dosyaları geri kondu.");
                if (wasRunning) TryStartService();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Say("Geri alma TAMAMLANAMADI: " + ex.Message);
        }
    }

    private string? PingAgent(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        var client = new AgentPipeClient(_o.PipeName) { ConnectTimeout = TimeSpan.FromSeconds(1) };
        while (DateTime.UtcNow < until)
        {
            var r = client.SendAsync(AgentOps.Ping).GetAwaiter().GetResult();
            if (r.Ok) return r.Data?["version"]?.GetValue<string>();
            Thread.Sleep(500);
        }
        return null;
    }

    private void StopService()
    {
        var st = ServiceControl.Query(_o.ServiceName);
        if (st.State is ServiceRunState.NotInstalled or ServiceRunState.Stopped) return;
        Say("YBT Agent servisi durduruluyor…");
        ServiceControl.Stop(_o.ServiceName);
        st = ServiceControl.WaitFor(_o.ServiceName, ServiceRunState.Stopped, TimeSpan.FromSeconds(30));
        if (st.State != ServiceRunState.Stopped) throw new SetupException("Servis 30 sn içinde durmadı: " + st.Text);
    }

    /// <summary>
    /// Revizyon 99: servis durduktan sonra BU kurulum klasöründen çalışan eski bir YBT.Agent süreci (asılı kalmış servis süreci, elle açılmış
    /// konsol Agent) kalırsa yeni sürüm kurulmaz / eski süreç boruyu tutmaya devam ederdi. Önce 20 sn kendiliğinden kapanması beklenir, sonra
    /// yalnızca bu klasördeki Agent süreçleri sonlandırılır; yine kapanmazsa kurulum DURUR (eski Agent yeni sürüm gibi çalışmaz). Başka
    /// klasördeki / başka servis adındaki Agent'lara (ör. YBTAgentTest) dokunulmaz.
    /// </summary>
    private void EnsureOldAgentStopped()
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        bool killed = false;
        while (true)
        {
            var left = OwnAgentProcesses();
            if (left.Count == 0) return;
            if (DateTime.UtcNow >= until)
            {
                if (killed) throw new SetupException($"Eski YBT Agent süreci kapanmadı (PID {string.Join(", ", left.Select(p => p.Id))}); yeni sürüm kurulmadı.");
                foreach (var p in left)
                {
                    using (p)
                    {
                        Say($"Eski YBT Agent süreci (PID {p.Id}) servis durduktan sonra kapanmadı; sonlandırılıyor.");
                        try
                        {
                            p.Kill();
                        }
                        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                        {
                            Say("Süreç sonlandırılamadı: " + ex.Message);
                        }
                    }
                }
                killed = true;
                until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            }
            else foreach (var p in left) p.Dispose();
            Thread.Sleep(500);
        }
    }

    private List<Process> OwnAgentProcesses()
    {
        string dir = Path.GetFullPath(_o.InstallDir).TrimEnd('\\') + "\\";
        var own = new List<Process>();
        foreach (var p in Process.GetProcessesByName("YBT.Agent"))
        {
            string? path;
            try
            {
                path = p.MainModule?.FileName;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                p.Dispose();   // erişilemeyen / çıkmış süreç: bu kurulumun olduğu kanıtlanamaz, dokunulmaz
                continue;
            }
            if (path is not null && path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) own.Add(p);
            else p.Dispose();
        }
        return own;
    }

    private void TryStartService()
    {
        try
        {
            ServiceControl.Start(_o.ServiceName);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Say("Önceki servis yeniden başlatılamadı: " + ex.Message);
        }
    }

    /// <summary>
    /// Kopyalar; hedef kilitliyse (az önce kapatılan Client'ın tutamacı henüz bırakılmamış, virüs tarayıcısı) açık Client'ları yeniden
    /// kapatıp en çok ~20 sn bekler. Kilit sürerse hata — önceki dosyalar geri konur (çağıran).
    /// </summary>
    private void CopyWhenReleased(string source, string target)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Copy(source, target, overwrite: true);
                return;
            }
            catch (IOException ex) when (attempt < 40 && IsSharingViolation(ex))
            {
                if (attempt == 1) Say($"{Path.GetFileName(target)} kullanımda; açık YBT Client kapatılıp bekleniyor…");
                CloseClients();
                Thread.Sleep(500);
            }
        }
    }

    private static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33;

    private void CloseClients()
    {
        foreach (var p in Process.GetProcessesByName("YBT.Client"))
        {
            using (p)
            {
                string? path;
                try
                {
                    path = p.MainModule?.FileName;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    continue; // Başka oturumun / erişilemeyen süreç: bu kurulumun dosyası değilse dokunulmaz.
                }
                if (path is null || !path.StartsWith(Path.GetFullPath(_o.InstallDir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                Say($"Açık YBT Client kapatılıyor (süreç {p.Id}); Agent ve veriler etkilenmez.");
                p.Kill();
                p.WaitForExit(10_000);
            }
        }
    }

    /// <summary>Program klasörü: kalıtım kesilir; yalnızca SYSTEM / Yöneticiler / TrustedInstaller yazar, kullanıcılar okur ve çalıştırır
    /// (servis ikili dosyası standart kullanıcı tarafından değiştirilemez — kök dışı özel klasörde de).</summary>
    internal static DirectorySecurity ProgramFolderSecurity()
    {
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        sec.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        return sec;
    }

    private void ProtectProgramFolder(string dir)
    {
        new DirectoryInfo(dir).SetAccessControl(ProgramFolderSecurity());
        foreach (var sub in Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories))
        {
            FileSystemSecurity s = Directory.Exists(sub) ? new DirectoryInfo(sub).GetAccessControl() : new FileInfo(sub).GetAccessControl();
            s.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
            foreach (FileSystemAccessRule rule in s.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))) s.RemoveAccessRuleSpecific(rule);
            if (s is DirectorySecurity ds) new DirectoryInfo(sub).SetAccessControl(ds);
            else new FileInfo(sub).SetAccessControl((FileSecurity)s);
        }
    }

    /// <summary>
    /// Kısayollar (bütün kullanıcılar): masaüstü ve Başlat menüsü "YBT Client" → doğrudan YBT.Client.exe arayüzü; oturum açılışı →
    /// bildirim alanı. Simge YBT.Client.exe'nin içindeki özgün YBT logosu (Assets\YBT.ico). Doğru kısayol zaten varsa DOKUNULMAZ
    /// (güncellemede korunur); hedefi / bağımsız değişkeni farklıysa düzeltilir. Ortak masaüstü / Başlat menüsünde bu Client'a giden
    /// başka adlı kısayollar (mükerrer) ve eski yerdeki (YBT alt klasörü) kısayol kaldırılır. Kullanıcıların kendi masaüstlerine dokunulmaz.
    /// </summary>
    private void CreateShortcuts()
    {
        const string description = "YBT Client — saha bilgisayarı durum ekranı";
        var wanted = new[]
        {
            (File: _o.DesktopShortcut, Args: _o.ClientArgs, Text: description),
            (File: _o.StartMenuShortcut, Args: _o.ClientArgs, Text: description),
            (File: _o.StartupShortcut, Args: ("--tray " + _o.ClientArgs).Trim(), Text: "YBT Client (oturum açılınca bildirim alanında)"),
        };
        int created = 0, kept = 0;
        foreach (var (file, args, text) in wanted)
        {
            var info = Shortcut.Read(file);
            if (info is not null && info.Target.Equals(_o.ClientExe, StringComparison.OrdinalIgnoreCase) && info.Arguments == args
                && info.IconPath.Equals(_o.ClientExe, StringComparison.OrdinalIgnoreCase))
            {
                kept++;
                continue;
            }
            Shortcut.Create(file, _o.ClientExe, args, text);
            created++;
        }
        int removed = RemoveShortcuts(duplicatesOnly: true);
        Say($"Kısayollar (bütün kullanıcılar): masaüstü \"{Path.GetFileNameWithoutExtension(_o.ShortcutName)}\", Başlat menüsü, oturum açılışı — " +
            $"{created} oluşturuldu / düzeltildi, {kept} korundu" + (removed > 0 ? $", {removed} mükerrer / eski kısayol kaldırıldı." : "."));
    }

    /// <summary>
    /// Bu kurulumun Client'ına giden kısayolları kaldırır (hedefi bu Client olmayan kısayola DOKUNULMAZ).
    /// <paramref name="duplicatesOnly"/>: yalnızca istenen üç kısayol dışındakiler (başka adlı kopyalar, eski YBT alt klasörü).
    /// </summary>
    private int RemoveShortcuts(bool duplicatesOnly)
    {
        var keep = duplicatesOnly ? new HashSet<string>([_o.DesktopShortcut, _o.StartMenuShortcut, _o.StartupShortcut], StringComparer.OrdinalIgnoreCase) : [];
        var candidates = new List<string>();
        foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) })
        {
            if (Directory.Exists(dir)) candidates.AddRange(Directory.EnumerateFiles(dir, "*.lnk", SearchOption.TopDirectoryOnly));
        }
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        if (Directory.Exists(programs))
        {
            candidates.AddRange(Directory.EnumerateFiles(programs, "*.lnk", SearchOption.TopDirectoryOnly));
            string ybt = Path.Combine(programs, "YBT");
            if (Directory.Exists(ybt)) candidates.AddRange(Directory.EnumerateFiles(ybt, "*.lnk", SearchOption.TopDirectoryOnly));
        }
        int removed = 0;
        foreach (var lnk in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (keep.Contains(lnk)) continue;
            Shortcut.Info? info;
            try
            {
                info = Shortcut.Read(lnk);
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
            {
                continue; // Okunamayan kısayol başka programındır; dokunulmaz.
            }
            if (info is null || !info.Target.Equals(_o.ClientExe, StringComparison.OrdinalIgnoreCase)) continue;
            File.Delete(lnk);
            removed++;
            _log?.Info("Kısayol kaldırıldı: " + lnk);
        }
        string legacyDir = Path.GetDirectoryName(_o.LegacyStartMenuShortcut)!;
        if (Directory.Exists(legacyDir) && !Directory.EnumerateFileSystemEntries(legacyDir).Any()) Directory.Delete(legacyDir);
        return removed;
    }

    /// <summary>
    /// Kurulumdan sonra YBT Client arayüzünü açar — YÖNETİCİ olarak değil, oturumdaki kullanıcı olarak (Windows Gezgini kısayolu açar;
    /// Client bildirim alanında kalıcı çalıştığı için yükseltilmiş bırakılmaz). Agent'ta kurulum tamamlanmamışsa Client ilk kurulum
    /// sihirbazını kendisi açar.
    /// </summary>
    private void LaunchClient()
    {
        string target = File.Exists(_o.StartMenuShortcut) ? _o.StartMenuShortcut : _o.ClientExe;
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, $"\"{target}\"") { UseShellExecute = false })?.Dispose();
        Say("YBT Client arayüzü açıldı (ilk kurulumda sihirbaz kendiliğinden açılır).");
    }

    private void WriteUninstallEntry()
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + _o.UninstallKey);
        key.SetValue("DisplayName", _o.IsDefaultService ? "YBT Client" : $"YBT Client ({_o.ServiceName})");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "YBT");
        key.SetValue("InstallLocation", _o.InstallDir);
        key.SetValue("DisplayIcon", _o.ClientExe);
        key.SetValue("UninstallString", $"\"{_o.SetupExe}\" --uninstall --install-dir \"{_o.InstallDir}\"");
        key.SetValue("QuietUninstallString", $"\"{_o.SetupExe}\" --uninstall --quiet --install-dir \"{_o.InstallDir}\"");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        long kb = new[] { _o.ClientExe, _o.AgentExe, _o.SetupExe }.Where(File.Exists).Sum(f => new FileInfo(f).Length) / 1024;
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, kb), RegistryValueKind.DWord);
    }

    public static InstallState? ReadState(string installDir)
    {
        string file = Path.Combine(installDir, "kurulum.json");
        if (!File.Exists(file)) return null;
        try
        {
            return JsonSerializer.Deserialize<InstallState>(File.ReadAllText(file), AtomicFile.Json);
        }
        catch (JsonException)
        {
            return null; // Bozuk kayıt: kurulum / kaldırma komut satırı seçenekleriyle sürer.
        }
    }

    // ===================================================================== kaldırma

    public int Uninstall()
    {
        if (!IsElevated) throw new SetupException("Kaldırma yönetici yetkisi ister.");
        var state = ReadState(_o.InstallDir);
        var o = state is null ? _o : _o with { DataRoot = state.DataRoot, ServiceName = state.ServiceName, PipeName = state.PipeName };
        var engine = new SetupEngine(o, output);
        return engine.UninstallCore();
    }

    private int UninstallCore()
    {
        var paths = new AgentPaths(_o.DataRoot);
        if (Directory.Exists(paths.Logs)) _log = new AgentLog(paths.Logs, "kurulum");
        Say($"YBT Client kaldırılıyor (program klasörü {_o.InstallDir}, servis {_o.ServiceName}).");
        StopService();
        if (ServiceControl.Delete(_o.ServiceName))
        {
            Say("Windows servisi silindi: " + _o.ServiceName);
            for (int i = 0; i < 40 && ServiceControl.Query(_o.ServiceName).State != ServiceRunState.NotInstalled; i++) Thread.Sleep(250);
        }
        CloseClients();
        int removedLinks = RemoveShortcuts(duplicatesOnly: false);
        Say($"Kısayollar kaldırıldı ({removedLinks}).");
        using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            hklm.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + _o.UninstallKey, throwOnMissingSubKey: false);

        // Yalnızca bilinen program dosyaları silinir. Çalışan kurulum programı kendisini silemez → yeniden başlatmada silinir.
        string self = Path.GetFullPath(Environment.ProcessPath!);
        bool selfInside = false;
        var known = new List<string> { _o.ClientExe, _o.AgentExe, _o.SetupExe, _o.StateFile, Path.Combine(_o.InstallDir, "SURUM.txt"),
            _o.ClientExe + ".eski", _o.AgentExe + ".eski", _o.SetupExe + ".eski" };
        // Revizyon 66: yükle kurulan DLL'ler (liste kurulumda yazılır; yalnızca izinli yollar — program klasörü dışı silinmez).
        if (File.Exists(InstalledListFile))
        {
            foreach (var rel in File.ReadAllLines(InstalledListFile).Select(l => l.Trim().Replace('\\', '/')).Where(l => l.Length > 0 && IsAllowedPayloadPath(l)))
            {
                string f = Path.Combine(_o.InstallDir, rel.Replace('/', Path.DirectorySeparatorChar));
                known.Add(f);
                known.Add(f + ".eski");
            }
            known.Add(InstalledListFile);
        }
        foreach (var f in known.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(f)) continue;
            if (Path.GetFullPath(f).Equals(self, StringComparison.OrdinalIgnoreCase))
            {
                selfInside = true;
                MoveFileExW(f, null, MOVEFILE_DELAY_UNTIL_REBOOT);
                continue;
            }
            File.Delete(f);
        }
        foreach (var d in new[] { Path.Combine(_o.InstallDir, "Agent"), _o.InstallDir })
        {
            if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
            else if (Directory.Exists(d) && selfInside && d == _o.InstallDir) MoveFileExW(d, null, MOVEFILE_DELAY_UNTIL_REBOOT);
        }
        Say("Program kaldırıldı. Veriler KORUNDU (Agent ID, ayarlar, yerel veritabanı, günlükler): " + _o.DataRoot);
        if (selfInside) Say("Kurulum programı çalıştığı için bir sonraki yeniden başlatmada silinecek.");
        return 0;
    }

    private const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool MoveFileExW(string existing, string? newName, int flags);
}
