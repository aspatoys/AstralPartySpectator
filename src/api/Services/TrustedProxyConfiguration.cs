using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace StandaloneSpectator.Services;

/// <summary>Forwarded headers are accepted only from explicitly configured immediate proxies.</summary>
public static class TrustedProxyConfiguration
{
    public static IPAddress[] Parse(string? value) => (value ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(value => IPAddress.TryParse(value, out var address)
            ? address : throw new ArgumentException($"Invalid trusted proxy IP address: {value}"))
        .ToArray();

    public static void UseTrustedProxyHeaders(this IApplicationBuilder app, IReadOnlyCollection<IPAddress> proxies)
    {
        // Empty KnownProxies/KnownNetworks means trust everyone to the framework, so do not
        // install the middleware at all when no proxies have been explicitly configured.
        if (proxies.Count == 0) return;
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1
        };
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var proxy in proxies) options.KnownProxies.Add(proxy);
        app.UseForwardedHeaders(options);
    }
}
