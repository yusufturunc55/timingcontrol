using System.Runtime.InteropServices;

namespace Ybt.Agent.Core;

/// <summary>Revizyon 96 (2. aşama): saha bilgisayarının ölçülen kaynak kullanımı. Ölçülemeyen değer null kalır (uydurulmaz).</summary>
public sealed record MachineHealthSample(double? CpuPercent, long? MemoryTotalMb, long? MemoryUsedMb, string? DiskDrive, long? DiskTotalMb, long? DiskFreeMb);

/// <summary>
/// İşlemci kullanımı iki ölçüm arasındaki sistem zamanlarından (<c>GetSystemTimes</c>) hesaplanır — ilk ölçümde null. Bellek
/// <c>GlobalMemoryStatusEx</c>, disk Agent veri klasörünün sürücüsü. Yalnızca okur; sistem ayarı değiştirmez.
/// </summary>
public sealed partial class MachineHealth(string dataFolder)
{
    private readonly Lock _gate = new();
    private (ulong Idle, ulong Kernel, ulong User)? _last;

    public MachineHealthSample Sample()
    {
        var m = MemoryMb();
        var d = Disk();
        return new(Cpu(), m.Total, m.Used, Drive(), d.Total, d.Free);
    }

    private double? Cpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        var now = (Idle: ToUlong(idle), Kernel: ToUlong(kernel), User: ToUlong(user));
        lock (_gate)
        {
            var prev = _last;
            _last = now;
            if (prev is not { } p) return null;
            // Kernel süresi boşta süreyi de içerir.
            ulong total = now.Kernel - p.Kernel + (now.User - p.User);
            ulong idleDelta = now.Idle - p.Idle;
            if (total == 0 || idleDelta > total) return null;
            return Math.Round(100.0 * (total - idleDelta) / total, 1);
        }
    }

    private static (long? Total, long? Used) MemoryMb()
    {
        var m = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref m)) return (null, null);
        long total = (long)(m.TotalPhys / (1024 * 1024));
        long free = (long)(m.AvailPhys / (1024 * 1024));
        return (total, total - free);
    }

    private string? Drive()
    {
        try
        {
            return Path.GetPathRoot(Path.GetFullPath(dataFolder));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            // Yol çözülemedi: sürücü bilinmiyor.
            return null;
        }
    }

    private (long? Total, long? Free) Disk()
    {
        try
        {
            if (Drive() is not { } root) return (null, null);
            var d = new DriveInfo(root);
            return (d.TotalSize / (1024 * 1024), d.AvailableFreeSpace / (1024 * 1024));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Disk bilgisi okunamadı: bilinmiyor.
            return (null, null);
        }
    }

    private static ulong ToUlong(FileTime t) => ((ulong)t.High << 32) | t.Low;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
