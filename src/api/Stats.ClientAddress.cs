using System.Net;
using System.Net.Sockets;

namespace StandaloneSpectator;

public sealed partial class StatsCollector
{
    /// <summary>The peer address, resolved by trusted-proxy middleware when configured.</summary>
    public static string ClientIp(HttpContext ctx)
    {
        var address = ctx.Connection.RemoteIpAddress;
        if (address?.IsIPv4MappedToIPv6 == true) address = address.MapToIPv4();
        return address?.ToString() ?? "unknown";
    }

    public static bool IsExternal(HttpContext ctx) => !IsLan(ctx.Connection.RemoteIpAddress);

    public static bool IsLan(IPAddress? ip)
    {
        if (ip == null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return b[0] == 127 || b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254);
        return (b[0] & 0xFE) == 0xFC || ip.IsIPv6LinkLocal; // fc00::/7 unique-local
    }
}
