using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Win32;

namespace Ybt.Agent.Core;

/// <summary>Bilgisayarın yerel bilgileri (testte sahte uygulama verilir).</summary>
public interface IMachineInfo
{
    /// <summary>Windows bilgisayar adı (yalnızca okunur; YBT ASLA değiştirmez).</summary>
    string ComputerName { get; }

    /// <summary>HKLM\SOFTWARE\Microsoft\Cryptography\MachineGuid (yalnızca klon tespiti özeti için; saklanmaz / gösterilmez).</summary>
    string? MachineGuid { get; }

    TimeSpan Uptime { get; }

    IReadOnlyList<NetworkAddress> Addresses();
}

/// <summary>Etkin bir ağ bağdaştırıcısının adresi.</summary>
public sealed record NetworkAddress(string Adapter, string Address, bool IPv6);

/// <summary>Revizyon 62: gerçek Windows bilgileri. Ağ adresleri otomatik algılanır; sabit IP istenmez.</summary>
public sealed class WindowsMachineInfo : IMachineInfo
{
    public string ComputerName => Environment.MachineName;

    public string? MachineGuid
    {
        get
        {
            try
            {
                using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                return key?.GetValue("MachineGuid") as string;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // Okunamazsa klon denetimi yapılamaz (parmak izi boş); kimlik yine oluşturulur.
                return null;
            }
        }
    }

    public TimeSpan Uptime => TimeSpan.FromMilliseconds(Environment.TickCount64);

    public IReadOnlyList<NetworkAddress> Addresses()
    {
        var list = new List<NetworkAddress>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var ua in nic.GetIPProperties().UnicastAddresses)
            {
                var ip = ua.Address;
                if (ip.AddressFamily == AddressFamily.InterNetwork)
                {
                    list.Add(new(nic.Name, ip.ToString(), false));
                }
                else if (ip.AddressFamily == AddressFamily.InterNetworkV6 && !ip.IsIPv6LinkLocal)
                {
                    list.Add(new(nic.Name, ip.ToString(), true));
                }
            }
        }
        return [.. list.OrderBy(a => a.IPv6).ThenBy(a => a.Adapter, StringComparer.OrdinalIgnoreCase)];
    }
}
