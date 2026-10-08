using System.Net;
using System.Net.Sockets;

namespace StandaloneSpectator;

public sealed partial class StatsCollector
{
    /// <summary>Real client IP, honouring the Cloudflare tunnel's forwarding headers.</summary>
    public static string ClientIp(HttpContext ctx)
    {
        var cf = ctx.Request.Headers["CF-Connecting-IP"].ToString();
        if (!string.IsNullOrEmpty(cf)) return cf;
        var xff = ctx.Request.Headers["X-Forwarded-For"].ToString();
        if (!string.IsNullOrEmpty(xff)) { var first = xff.Split(',')[0].Trim(); if (first.Length > 0) return first; }
        return ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    /// <summary>True when the request arrived from outside the LAN (i.e. through the Cloudflare tunnel).</summary>
    public static bool IsExternal(HttpContext ctx)
    {
        // cloudflared/Cloudflare always injects at least one of these for internet traffic.
        if (ctx.Request.Headers.ContainsKey("CF-Connecting-IP") || ctx.Request.Headers.ContainsKey("CF-Ray") || ctx.Request.Headers.ContainsKey("X-Forwarded-For"))
            return true;
        return !IsLan(ctx.Connection.RemoteIpAddress);
    }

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
