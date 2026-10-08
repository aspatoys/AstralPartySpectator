using System.Net;
using StandaloneSpectator;
using StandaloneSpectator.Services;

string? protocolDirectory = Environment.GetEnvironmentVariable("SPECTATOR_PROTOCOL_DIR"),
    handoffDirectory = Environment.GetEnvironmentVariable("SPECTATOR_HANDOFF_DIR"),
    cachePath = Environment.GetEnvironmentVariable("SPECTATOR_CACHE_PATH"),
    keyPath = Environment.GetEnvironmentVariable("SPECTATOR_CREDENTIAL_KEY_FILE"),
    webPath = Environment.GetEnvironmentVariable("SPECTATOR_WEB_ROOT"),
    dataPath = Environment.GetEnvironmentVariable("SPECTATOR_DATA_DIR");
int port = int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var environmentPort) && environmentPort is > 0 and <= 65535
    ? environmentPort : 18743;
string listen = Environment.GetEnvironmentVariable("SPECTATOR_LISTEN") ?? "127.0.0.1";
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--protocol" && i + 1 < args.Length) protocolDirectory = Path.GetFullPath(args[++i]);
    else if (args[i] == "--handoff" && i + 1 < args.Length) handoffDirectory = Path.GetFullPath(args[++i]);
    else if (args[i] == "--credential-cache" && i + 1 < args.Length) cachePath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--credential-key-file" && i + 1 < args.Length) keyPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--web-root" && i + 1 < args.Length) webPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--data" && i + 1 < args.Length) dataPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--listen" && i + 1 < args.Length) listen = args[++i];
    else if (args[i] == "--port" && i + 1 < args.Length && int.TryParse(args[++i], out var p) && p > 0 && p <= 65535) port = p;
    else throw new ArgumentException("Usage: --protocol <dir> --handoff <dir> [--web-root <dir>] [--data <dir>] [--credential-cache <file>] [--listen <host>] [--port <port>]");
}
if (protocolDirectory == null || handoffDirectory == null)
    throw new ArgumentException("Set SPECTATOR_PROTOCOL_DIR/SPECTATOR_HANDOFF_DIR or pass --protocol/--handoff.");
webPath ??= Path.Combine(AppContext.BaseDirectory, "wwwroot");
string statsFile = Environment.GetEnvironmentVariable("SPECTATOR_STATS_FILE") ?? "";
void Log(string message) => Console.WriteLine($"[spectator] {DateTime.UtcNow:O} {message}");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = Array.Empty<string>(), WebRootPath = webPath });
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k => { k.Listen(IPAddress.Parse(listen), port); k.Limits.MaxRequestBodySize = 4096; });
var credentialStore = cachePath == null ? null : new CredentialStore(cachePath, keyPath);
var stats = new StatsCollector(statsFile, Log);
builder.Services.AddSingleton(new AccessSettings(
    Environment.GetEnvironmentVariable("SPECTATOR_ALLOWED_HOSTS") ?? "127.0.0.1,localhost",
    Environment.GetEnvironmentVariable("SPECTATOR_ADMIN_PASSWORD") is { Length: > 0 } password ? password : "hikariHIKARI666999"));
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
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = static file => file.Context.Response.Headers.CacheControl =
        file.Context.Request.Path.StartsWithSegments("/assets")
            ? "public, max-age=31536000, immutable" : "no-cache"
});
app.MapControllers();
Console.WriteLine($"StandaloneSpectator listening on http://127.0.0.1:{port}");
if (statsFile.Length > 0) Log($"stats persistence enabled: {statsFile}");
await app.RunAsync();
