namespace Ybt.Server.Admin;

/// <summary>Revizyon 58: veritabanında saklanan kodlar ↔ enum değerleri ve Türkçe görünen adlar (tek yer).</summary>
public static class AdminCodes
{
    public static string Code(UserRole role) => role == UserRole.Admin ? "admin" : "viewer";

    public static UserRole ParseRole(string code) => code switch
    {
        "admin" => UserRole.Admin,
        "viewer" => UserRole.Viewer,
        _ => throw new FormatException($"Bilinmeyen rol kodu: {code}"),
    };

    public static string RoleName(UserRole role) => role == UserRole.Admin ? "Yönetici" : "İzleyici";

    public static string Code(ConnectionMethod method) => method switch
    {
        ConnectionMethod.DirectEthernet => "direct_ethernet",
        ConnectionMethod.FieldComputer => "field_computer",
        ConnectionMethod.SimVpn => "sim_vpn",
        _ => "unset",
    };

    public static ConnectionMethod ParseMethod(string code) => code switch
    {
        "unset" => ConnectionMethod.Unset,
        "direct_ethernet" => ConnectionMethod.DirectEthernet,
        "field_computer" => ConnectionMethod.FieldComputer,
        "sim_vpn" => ConnectionMethod.SimVpn,
        _ => throw new FormatException($"Bilinmeyen bağlantı yöntemi kodu: {code}"),
    };

    public static string MethodName(ConnectionMethod method) => method switch
    {
        ConnectionMethod.DirectEthernet => "Ana makineye doğrudan Ethernet",
        ConnectionMethod.FieldComputer => "Saha bilgisayarı üzerinden",
        ConnectionMethod.SimVpn => "SIM kartlı router ve VPN üzerinden",
        _ => "Tanımlanmadı",
    };

    public static string Code(DeviceState state) => state switch
    {
        DeviceState.Online => "online",
        DeviceState.Offline => "offline",
        _ => "unknown",
    };

    /// <summary>Tanınmayan kod "bilinmiyor" sayılır (doğrulanmamış durum bağlı gösterilmez).</summary>
    public static DeviceState ParseState(string code) => code switch
    {
        "online" => DeviceState.Online,
        "offline" => DeviceState.Offline,
        _ => DeviceState.Unknown,
    };

    public static string Code(ClockSyncState state) => state switch
    {
        ClockSyncState.Verified => "verified",
        ClockSyncState.OutOfTolerance => "out_of_tolerance",
        _ => "unknown",
    };

    public static ClockSyncState ParseClock(string code) => code switch
    {
        "verified" => ClockSyncState.Verified,
        "out_of_tolerance" => ClockSyncState.OutOfTolerance,
        _ => ClockSyncState.Unknown,
    };
}
