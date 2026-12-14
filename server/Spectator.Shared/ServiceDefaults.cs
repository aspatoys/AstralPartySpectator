using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Scalar.AspNetCore;

namespace Spectator.Shared;

public static class ServiceDefaults
{
    public const string RemoteIpItemKey = "spectator.remote.ip";
    public const string ClientIpItemKey = "spectator.client.ip";

    public static WebApplicationBuilder AddSpectatorServiceDefaults(
        this WebApplicationBuilder builder,
        string serviceName)
    {
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = 512 * 1024;
            kestrel.Limits.MinRequestBodyDataRate = new MinDataRate(
                bytesPerSecond: 100,
                gracePeriod: TimeSpan.FromSeconds(60));
            kestrel.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(3);
            kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromMinutes(1);
        });

        builder.Services.AddOpenApi();
        builder.Services.AddProblemDetails();
        builder.Services.AddHealthChecks();

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(ServiceIdentity.ForCurrentProcess(serviceName));
        builder.Services.AddSingleton<SystemInfoService>();

        var trustedProxiesRaw = builder.Configuration["Spectator:TrustedProxies"]
            ?? builder.Configuration["SPECTATOR_TRUSTED_PROXIES"]
            ?? "";
        var trustedProxies = ParseTrustedProxies(trustedProxiesRaw);

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders =
                ForwardedHeaders.XForwardedFor |
                ForwardedHeaders.XForwardedHost |
                ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();

            if (trustedProxies.Count > 0)
            {
                options.ForwardLimit = 1;
                foreach (var ip in trustedProxies)
                {
                    options.KnownProxies.Add(ip);
                }
            }
            else
            {
                // By default ignore spoofed forwarding headers from untrusted peers.
                options.ForwardLimit = 0;
            }
        });

        return builder;
    }

    public static WebApplication UseSpectatorServiceDefaults(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            context.Items[RemoteIpItemKey] = NormalizeIp(context.Connection.RemoteIpAddress);
            await next();
        });

        app.UseForwardedHeaders();

        app.Use(async (context, next) =>
        {
            context.Items[ClientIpItemKey] = NormalizeIp(context.Connection.RemoteIpAddress);
            await next();
        });

        app.UseExceptionHandler();
        return app;
    }

    public static WebApplication MapSpectatorServiceEndpoints(this WebApplication app)
    {
        if (app.Configuration.GetValue("OpenApi:Enabled", true))
        {
            var identity = app.Services.GetRequiredService<ServiceIdentity>();
            app.MapOpenApi();
            app.MapScalarApiReference(options => options
                .WithTitle($"{identity.Name} · API")
                .WithDefaultHttpClient(ScalarTarget.Shell, ScalarClient.Curl));
        }

        app.MapGet("/health", () => Results.Ok(new
        {
            status = "ok",
            implementation = "standalone_tcp",
            unityRuntimeLoaded = false,
        }))
        .WithName("Health")
        .WithTags("System");

        return app;
    }

    public static string GetClientIp(HttpContext context) =>
        context.Items.TryGetValue(ClientIpItemKey, out var value) && value is string s && s.Length > 0
            ? s
            : NormalizeIp(context.Connection.RemoteIpAddress);

    public static string GetRemoteIp(HttpContext context) =>
        context.Items.TryGetValue(RemoteIpItemKey, out var value) && value is string s && s.Length > 0
            ? s
            : NormalizeIp(context.Connection.RemoteIpAddress);

    private static string NormalizeIp(IPAddress? address)
    {
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.ToString();
    }

    private static List<IPAddress> ParseTrustedProxies(string raw)
    {
        var result = new List<IPAddress>();
        if (string.IsNullOrWhiteSpace(raw)) return result;
        foreach (var token in raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(token, out var ip))
            {
                result.Add(ip);
            }
        }
        return result;
    }
}
