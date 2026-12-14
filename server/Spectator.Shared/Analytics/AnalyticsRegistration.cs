using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Spectator.Shared.Storage;

namespace Spectator.Shared.Analytics;

public static class AnalyticsRegistration
{
    public const string WatchCodeItemKey = "spectator.analytics.watch_code";
    public const string ResultCategoryItemKey = "spectator.analytics.result_category";
    public const string ServerErrorCodeItemKey = "spectator.analytics.server_error";
    public const string SsrHeaderName = "x-spectator-ssr";

    public static WebApplicationBuilder AddSpectatorStorageAndAnalytics(
        this WebApplicationBuilder builder,
        bool collectRequests)
    {
        builder.Services.Configure<SpectatorOptions>(builder.Configuration.GetSection(SpectatorOptions.SectionName));
        builder.Services.Configure<AnalyticsOptions>(builder.Configuration.GetSection(AnalyticsOptions.SectionName));

        builder.Services.AddSingleton<SpectatorStore>();
        builder.Services.AddSingleton(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<SpectatorOptions>>().Value;
            return new CredentialStore(opts.CredentialsDirectory);
        });
        builder.Services.AddSingleton(sp => new AnalyticsStore(
            sp.GetRequiredService<IOptions<SpectatorOptions>>(),
            sp.GetRequiredService<IOptions<AnalyticsOptions>>(),
            collectRequests));

        if (collectRequests)
        {
            builder.Services.AddHostedService<AnalyticsWriterService>();
        }

        return builder;
    }

    public static WebApplication UseSpectatorAnalytics(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            // Skip SSR internal fetches and /internal/* control calls from public visitor analytics.
            if (context.Request.Headers.ContainsKey(SsrHeaderName) ||
                context.Request.Path.StartsWithSegments("/internal"))
            {
                await next();
                return;
            }

            var sw = Stopwatch.StartNew();
            try
            {
                await next();
            }
            finally
            {
                sw.Stop();
                var store = context.RequestServices.GetRequiredService<AnalyticsStore>();
                var path = context.Request.Path.Value ?? "/";
                var kind = AnalyticsClassifier.ClassifyPath(path);
                var status = context.Response.StatusCode;

                var ua = context.Request.Headers.UserAgent.ToString();
                if (ua.Length > 256) ua = ua[..256];
                var identity = ModClientIdentity.Parse(ua);

                string? watchCode = context.Items.TryGetValue(WatchCodeItemKey, out var wc) ? wc as string : null;
                if (watchCode is null && kind == "query" && context.Request.Query.TryGetValue("id", out var qid))
                {
                    var raw = qid.ToString().Trim();
                    if (raw.Length > 0) watchCode = raw.Length > 128 ? raw[..128] : raw;
                }

                var resultCategory = context.Items.TryGetValue(ResultCategoryItemKey, out var rc) && rc is string rcStr
                    ? rcStr
                    : AnalyticsClassifier.DefaultResultCategory(status, kind);
                int? serverError = context.Items.TryGetValue(ServerErrorCodeItemKey, out var se) && se is int seVal
                    ? seVal
                    : null;

                store.Record(new AnalyticsEntry(
                    TimestampUtc: DateTime.UtcNow,
                    ClientIp: ServiceDefaults.GetClientIp(context),
                    RemoteIp: ServiceDefaults.GetRemoteIp(context),
                    Method: context.Request.Method,
                    Path: path.Length > 256 ? path[..256] : path,
                    StatusCode: status,
                    DurationMs: (int)Math.Min(int.MaxValue, sw.ElapsedMilliseconds),
                    Kind: kind,
                    ResultCategory: resultCategory,
                    WatchCode: watchCode,
                    ClientName: identity.Client,
                    ClientVersion: identity.Version,
                    UserAgent: ua,
                    ServerErrorCode: serverError));
            }
        });

        return app;
    }

    public static void SetResultContext(HttpContext context, string category, string? watchCode = null, int? serverErrorCode = null)
    {
        context.Items[ResultCategoryItemKey] = category;
        if (!string.IsNullOrWhiteSpace(watchCode))
            context.Items[WatchCodeItemKey] = watchCode.Length > 128 ? watchCode[..128] : watchCode;
        if (serverErrorCode.HasValue)
            context.Items[ServerErrorCodeItemKey] = serverErrorCode.Value;
    }
}
