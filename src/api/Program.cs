using System.Net;
using StandaloneSpectator;
using StandaloneSpectator.Services;

string? protocolDirectory = Environment.GetEnvironmentVariable("SPECTATOR_PROTOCOL_DIR"),
    handoffDirectory = Environment.GetEnvironmentVariable("SPECTATOR_HANDOFF_DIR"),
    cachePath = Environment.GetEnvironmentVariable("SPECTATOR_CACHE_PATH"),
    keyPath = Environment.GetEnvironmentVariable("SPECTATOR_CREDENTIAL_KEY_FILE"),
    webPath = Environment.GetEnvironmentVariable("SPECTATOR_WEB_ROOT"),
    adminWebPath = Environment.GetEnvironmentVariable("SPECTATOR_ADMIN_WEB_ROOT"),
    dataPath = Environment.GetEnvironmentVariable("SPECTATOR_DATA_DIR");
int port = int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var environmentPort) && environmentPort is > 0 and <= 65535
    ? environmentPort : 18743;
int adminPort = int.TryParse(Environment.GetEnvironmentVariable("SPECTATOR_ADMIN_PORT"), out var environmentAdminPort) && environmentAdminPort is > 0 and <= 65535
    ? environmentAdminPort : 18744;
string listen = Environment.GetEnvironmentVariable("SPECTATOR_LISTEN") ?? "0.0.0.0";
bool rateLimitEnabled = bool.TryParse(Environment.GetEnvironmentVariable("SPECTATOR_RATE_LIMIT_ENABLED"), out var rle) && rle
    || Environment.GetEnvironmentVariable("SPECTATOR_RATE_LIMIT_ENABLED") == "1";
int rateLimitPerMinute = int.TryParse(Environment.GetEnvironmentVariable("SPECTATOR_RATE_LIMIT_PER_MINUTE"), out var rlpm) && rlpm > 0
    ? rlpm : 60;

for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--protocol" && i + 1 < args.Length) protocolDirectory = Path.GetFullPath(args[++i]);
    else if (args[i] == "--handoff" && i + 1 < args.Length) handoffDirectory = Path.GetFullPath(args[++i]);
    else if (args[i] == "--credential-cache" && i + 1 < args.Length) cachePath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--credential-key-file" && i + 1 < args.Length) keyPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--web-root" && i + 1 < args.Length) webPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--admin-web-root" && i + 1 < args.Length) adminWebPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--data" && i + 1 < args.Length) dataPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--listen" && i + 1 < args.Length) listen = args[++i];
    else if (args[i] == "--port" && i + 1 < args.Length && int.TryParse(args[++i], out var p) && p > 0 && p <= 65535) port = p;
    else if (args[i] == "--admin-port" && i + 1 < args.Length && int.TryParse(args[++i], out var ap) && ap > 0 && ap <= 65535) adminPort = ap;
    else throw new ArgumentException("Usage: --protocol <dir> --handoff <dir> [--web-root <dir>] [--admin-web-root <dir>] [--data <dir>] [--credential-cache <file>] [--listen <host>] [--port <port>] [--admin-port <adminPort>]");
}
if (protocolDirectory == null || handoffDirectory == null)
    throw new ArgumentException("Set SPECTATOR_PROTOCOL_DIR/SPECTATOR_HANDOFF_DIR or pass --protocol/--handoff.");

webPath ??= Path.Combine(AppContext.BaseDirectory, "wwwroot");
adminWebPath ??= Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot_admin"))
    ? Path.Combine(AppContext.BaseDirectory, "wwwroot_admin")
    : Path.Combine(Directory.GetCurrentDirectory(), "src", "api", "wwwroot_admin");

string statsFile = Environment.GetEnvironmentVariable("SPECTATOR_STATS_FILE") ?? "";
void Log(string message) => Console.WriteLine($"[spectator] {DateTime.UtcNow:O} {message}");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = Array.Empty<string>(), WebRootPath = webPath });
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k =>
{
    var ip = IPAddress.Parse(listen);
    k.Listen(ip, port);
    if (adminPort != port)
    {
        k.Listen(ip, adminPort);
    }
    k.Limits.MaxRequestBodySize = 65536;
});
var credentialStore = cachePath == null ? null : new CredentialStore(cachePath, keyPath);
var stats = new StatsCollector(statsFile, Log);
string? securityRulesPath = null;
if (!string.IsNullOrWhiteSpace(statsFile))
{
    var statsDir = Path.GetDirectoryName(Path.GetFullPath(statsFile));
    if (!string.IsNullOrEmpty(statsDir))
    {
        securityRulesPath = Path.Combine(statsDir, "security.rules.json");
    }
}
securityRulesPath ??= Path.Combine(dataPath ?? AppContext.BaseDirectory, "security.rules.json");
var security = new SecurityManager(port, adminPort, rateLimitEnabled, rateLimitPerMinute, securityRulesPath);
builder.Services.AddSingleton(security);
builder.Services.AddSingleton(new AccessSettings(
    Environment.GetEnvironmentVariable("SPECTATOR_ALLOWED_HOSTS") ?? "*",
    Environment.GetEnvironmentVariable("SPECTATOR_ADMIN_PASSWORD") is { Length: > 0 } password ? password : "hikariHIKARI666999",
    port,
    adminPort));
builder.Services.AddSingleton<Action<string>>(Log);
builder.Services.AddSingleton(stats);
var authSession = new AuthSession(credentialStore, handoffDirectory);
builder.Services.AddSingleton(authSession);
builder.Services.AddSingleton(new QueryService(protocolDirectory,
    dataPath == null ? null : new SpectatorCatalog(protocolDirectory, dataPath), authSession, Log));
builder.Services.AddHostedService<StatsFlushService>();
builder.Services.AddControllers();

var app = builder.Build();
app.Lifetime.ApplicationStopped.Register(stats.Dispose);
app.UseMiddleware<ApiRequestMiddleware>();

var contentTypeProvider = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
contentTypeProvider.Mappings[".html"] = "text/html; charset=utf-8";
contentTypeProvider.Mappings[".js"] = "application/javascript; charset=utf-8";
contentTypeProvider.Mappings[".mjs"] = "application/javascript; charset=utf-8";
contentTypeProvider.Mappings[".css"] = "text/css; charset=utf-8";
contentTypeProvider.Mappings[".json"] = "application/json; charset=utf-8";
contentTypeProvider.Mappings[".svg"] = "image/svg+xml";
contentTypeProvider.Mappings[".png"] = "image/png";
contentTypeProvider.Mappings[".ico"] = "image/x-icon";

// Route static files on admin port to wwwroot_admin with correct MIME types
app.Use(async (ctx, next) =>
{
    if (security.IsAdminPort(ctx))
    {
        string p = ctx.Request.Path.Value ?? "/";
        if (!p.StartsWith("/api/") && p != "/login" && p != "/logout" && !p.StartsWith("/auth"))
        {
            string rel = (p == "/" || string.IsNullOrEmpty(p)) ? "index.html" : p.TrimStart('/');
            string target = Path.Combine(adminWebPath, rel);
            if (File.Exists(target))
            {
                if (contentTypeProvider.TryGetContentType(target, out var ct))
                {
                    ctx.Response.ContentType = ct;
                }
                else
                {
                    ctx.Response.ContentType = target.EndsWith(".html") ? "text/html; charset=utf-8" : "application/octet-stream";
                }
                ctx.Response.Headers.CacheControl = p.StartsWith("/assets") ? "public, max-age=31536000, immutable" : "no-cache";
                await ctx.Response.SendFileAsync(target);
                return;
            }
            string indexFile = Path.Combine(adminWebPath, "index.html");
            if (File.Exists(indexFile))
            {
                ctx.Response.Headers.CacheControl = "no-cache";
                ctx.Response.ContentType = "text/html; charset=utf-8";
                await ctx.Response.SendFileAsync(indexFile);
                return;
            }
        }
    }
    await next();
});

// Route static files on public port to wwwroot
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = contentTypeProvider,
    OnPrepareResponse = static file => file.Context.Response.Headers.CacheControl =
        file.Context.Request.Path.StartsWithSegments("/assets")
            ? "public, max-age=31536000, immutable" : "no-cache"
});
app.MapControllers();

Console.WriteLine($"StandaloneSpectator public listening on http://{listen}:{port}");
Console.WriteLine($"StandaloneSpectator admin listening on http://{listen}:{adminPort}");
if (statsFile.Length > 0) Log($"stats persistence enabled: {statsFile}");
await app.RunAsync();
