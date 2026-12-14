using System.IO.Compression;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Forwarder;

namespace Spectator.Shared;

public sealed class WebIngressOptions
{
    public string SsrUpstream { get; set; } = "http://localhost:3000/";
}

public static class WebIngress
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = CreateContentTypes();
    private static readonly HttpMessageInvoker SharedInvoker = CreateInvoker();

    public static WebApplicationBuilder AddSpectatorWebIngress(this WebApplicationBuilder builder)
    {
        builder.Services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
            [
                "application/javascript",
                "text/javascript",
                "image/svg+xml",
                "application/manifest+json",
                "application/wasm",
            ]);
        });

        builder.Services.Configure<BrotliCompressionProviderOptions>(
            options => options.Level = CompressionLevel.Fastest);
        builder.Services.Configure<GzipCompressionProviderOptions>(
            options => options.Level = CompressionLevel.Fastest);

        builder.Services.Configure<WebIngressOptions>(builder.Configuration.GetSection("WebIngress"));
        builder.Services.AddHttpForwarder();

        return builder;
    }

    public static WebApplication UseSpectatorWebIngress(this WebApplication app)
    {
        app.UseResponseCompression();

        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["X-Frame-Options"] = "SAMEORIGIN";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

            await next();
        });

        app.UseWebSockets();

        app.UseDefaultFiles();

        app.UseStaticFiles(new StaticFileOptions
        {
            ContentTypeProvider = ContentTypes,
            OnPrepareResponse = context =>
            {
                var path = context.Context.Request.Path;
                var immutable = path.StartsWithSegments("/_next/static");
                var longAsset = path.StartsWithSegments("/assets");

                context.Context.Response.Headers["Cache-Control"] = immutable
                    ? "public, max-age=31536000, immutable"
                    : longAsset
                        ? "public, max-age=604800"
                        : "public, max-age=3600";
            },
        });

        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint() is not null)
            {
                await next();
                return;
            }

            var options = context.RequestServices.GetRequiredService<IOptions<WebIngressOptions>>().Value;
            if (string.IsNullOrWhiteSpace(options.SsrUpstream))
            {
                // Standalone mode (no Node.js SSR server): serve exported static HTML pages from wwwroot.
                if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                {
                    var env = context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
                    var reqPath = (context.Request.Path.Value ?? "/").Trim('/');
                    var candidates = new[]
                    {
                        Path.Combine(env.WebRootPath ?? "", reqPath, "index.html"),
                        Path.Combine(env.WebRootPath ?? "", $"{reqPath}.html"),
                    };
                    foreach (var file in candidates)
                    {
                        if (!string.IsNullOrEmpty(env.WebRootPath) &&
                            Path.GetFullPath(file).StartsWith(Path.GetFullPath(env.WebRootPath), StringComparison.OrdinalIgnoreCase) &&
                            File.Exists(file))
                        {
                            context.Response.ContentType = "text/html; charset=utf-8";
                            await context.Response.SendFileAsync(file, context.RequestAborted);
                            return;
                        }
                    }

                    var notFound = Path.Combine(env.WebRootPath ?? "", "404.html");
                    if (!string.IsNullOrEmpty(env.WebRootPath) && File.Exists(notFound))
                    {
                        context.Response.StatusCode = StatusCodes.Status404NotFound;
                        context.Response.ContentType = "text/html; charset=utf-8";
                        await context.Response.SendFileAsync(notFound, context.RequestAborted);
                        return;
                    }
                }

                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var forwarder = context.RequestServices.GetRequiredService<IHttpForwarder>();
            var destination = NormalizeDestination(options.SsrUpstream);

            var error = await forwarder.SendAsync(
                context,
                destination,
                SharedInvoker,
                ForwarderRequestConfig.Empty,
                ForwardingTransformer.Instance);

            if (error == ForwarderError.None)
            {
                return;
            }

            var errorFeature = context.Features.Get<IForwarderErrorFeature>();
            var logger = context.RequestServices
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger("Spectator.WebIngress");

            logger.LogError(
                errorFeature?.Exception,
                "Failed to forward {Path} to {Destination}: {Error}",
                context.Request.Path,
                destination,
                error);

            if (!context.Response.HasStarted)
            {
                context.Response.Clear();
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync("The SSR server is unavailable.");
            }
        });

        return app;
    }

    private static string NormalizeDestination(string upstream)
    {
        var value = string.IsNullOrWhiteSpace(upstream) ? "http://localhost:3000" : upstream.Trim();
        return value.EndsWith('/') ? value : $"{value}/";
    }

    private static HttpMessageInvoker CreateInvoker()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false,
            EnableMultipleHttp2Connections = true,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(60),
        };
        return new HttpMessageInvoker(handler, disposeHandler: true);
    }

    private static FileExtensionContentTypeProvider CreateContentTypes()
    {
        var provider = new FileExtensionContentTypeProvider();
        provider.Mappings[".mjs"] = "text/javascript";
        provider.Mappings[".js"] = "text/javascript";
        provider.Mappings[".map"] = "application/json";
        provider.Mappings[".woff"] = "font/woff";
        provider.Mappings[".woff2"] = "font/woff2";
        provider.Mappings[".avif"] = "image/avif";
        provider.Mappings[".webmanifest"] = "application/manifest+json";
        provider.Mappings[".wasm"] = "application/wasm";
        return provider;
    }

    private sealed class ForwardingTransformer : HttpTransformer
    {
        public static ForwardingTransformer Instance { get; } = new();

        public override async ValueTask TransformRequestAsync(
            HttpContext httpContext,
            HttpRequestMessage proxyRequest,
            string destinationPrefix,
            CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken);

            var request = httpContext.Request;
            var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();

            proxyRequest.Headers.Remove("X-Forwarded-For");
            if (!string.IsNullOrEmpty(remoteIp))
            {
                var existing = request.Headers["X-Forwarded-For"].ToString();
                var value = string.IsNullOrEmpty(existing) ? remoteIp : $"{existing}, {remoteIp}";
                proxyRequest.Headers.TryAddWithoutValidation("X-Forwarded-For", value);
            }

            proxyRequest.Headers.TryAddWithoutValidation("X-Forwarded-Proto", request.Scheme);
            proxyRequest.Headers.TryAddWithoutValidation("X-Forwarded-Host", request.Host.Value);
        }
    }
}
