using System.Net;
using StandaloneSpectator;
using StandaloneSpectator.Services;

string? protocolDirectory = Environment.GetEnvironmentVariable("SPECTATOR_PROTOCOL_DIR"),
    handoffDirectory = Environment.GetEnvironmentVariable("SPECTATOR_HANDOFF_DIR"),
    cachePath = Environment.GetEnvironmentVariable("SPECTATOR_CACHE_PATH"),
    keyPath = Environment.GetEnvironmentVariable("SPECTATOR_CREDENTIAL_KEY_FILE"),
    accountsDir = Environment.GetEnvironmentVariable("SPECTATOR_ACCOUNTS_DIR"),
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
    else if (args[i] == "--accounts-dir" && i + 1 < args.Length) accountsDir = Path.GetFullPath(args[++i]);
    else if (args[i] == "--web-root" && i + 1 < args.Length) webPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--admin-web-root" && i + 1 < args.Length) adminWebPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--data" && i + 1 < args.Length) dataPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--listen" && i + 1 < args.Length) listen = args[++i];
    else if (args[i] == "--port" && i + 1 < args.Length && int.TryParse(args[++i], out var p) && p > 0 && p <= 65535) port = p;
    else if (args[i] == "--admin-port" && i + 1 < args.Length && int.TryParse(args[++i], out var ap) && ap > 0 && ap <= 65535) adminPort = ap;
    else throw new ArgumentException("Usage: --protocol <dir> --handoff <dir> [--web-root <dir>] [--admin-web-root <dir>] [--data <dir>] [--credential-cache <file>] [--credential-key-file <file>] [--accounts-dir <dir>] [--listen <host>] [--port <port>] [--admin-port <adminPort>]");
}
if (protocolDirectory == null || handoffDirectory == null)
    throw new ArgumentException("Set SPECTATOR_PROTOCOL_DIR/SPECTATOR_HANDOFF_DIR or pass --protocol/--handoff.");
if (port == adminPort) throw new ArgumentException("Public and admin ports must be different.");
string adminPassword = Environment.GetEnvironmentVariable("SPECTATOR_ADMIN_PASSWORD") ?? "";
if (string.IsNullOrWhiteSpace(adminPassword))
    throw new ArgumentException("Set SPECTATOR_ADMIN_PASSWORD before starting the service.");
var trustedProxies = TrustedProxyConfiguration.Parse(Environment.GetEnvironmentVariable("SPECTATOR_TRUSTED_PROXIES"));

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
    k.Listen(ip, adminPort);
    k.Limits.MaxRequestBodySize = 524288;
});
var credentialStore = cachePath == null ? null : new CredentialStore(cachePath, keyPath);
var stats = new StatsCollector(statsFile, Log);
string? securityRulesPath = null;
if (!string.IsNullOrWhiteSpace(statsFile))
{
    var statsDir = Path.GetDirectoryName(Path.GetFullPath(statsFile));
    if (!string.IsNullOrEmpty(statsDir)) securityRulesPath = Path.Combine(statsDir, "security.rules.json");
}
securityRulesPath ??= Path.Combine(dataPath ?? AppContext.BaseDirectory, "security.rules.json");
var security = new SecurityManager(port, adminPort, rateLimitEnabled, rateLimitPerMinute, securityRulesPath);
builder.Services.AddSingleton(security);
var policyDirectory = Path.GetDirectoryName(Path.GetFullPath(securityRulesPath))!;
builder.Services.AddSingleton(new ClientVersionPolicyService(Path.Combine(policyDirectory, "client-policies.json")));
var endpointPolicies = new EndpointPolicyService(Path.Combine(policyDirectory, "endpoint-policies.json"));
builder.Services.AddSingleton(endpointPolicies);
builder.Services.AddSingleton(new AccessSettings(
    Environment.GetEnvironmentVariable("SPECTATOR_ALLOWED_HOSTS") ?? "*", adminPassword, port, adminPort));
builder.Services.AddSingleton<Action<string>>(Log);
builder.Services.AddSingleton(stats);
var authSession = new AuthSession(credentialStore, handoffDirectory, accountsDir, Log);
builder.Services.AddSingleton(authSession);
builder.Services.AddSingleton(authSession.Pool);
// The extracted schema is expensive to load and JIT; keep one instance for the process lifetime.
var protocolSchema = new ProtocolSchema(protocolDirectory);
builder.Services.AddSingleton(protocolSchema);
builder.Services.AddSingleton(new QueryService(protocolSchema,
    dataPath == null ? null : new SpectatorCatalog(protocolSchema.Get(), dataPath), authSession, Log));
builder.Services.AddHostedService<StatsFlushService>();
builder.Services.AddAdminAuthentication();
builder.Services.AddControllers();

var app = builder.Build();
app.Lifetime.ApplicationStopped.Register(stats.Dispose);
app.Lifetime.ApplicationStopped.Register(protocolSchema.Dispose);
app.Lifetime.ApplicationStopped.Register(authSession.Dispose);
app.UseTrustedProxyHeaders(trustedProxies);
app.UseMiddleware<ApiRequestMiddleware>();
app.UseSpectatorStaticSites(security, endpointPolicies, adminWebPath);
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<EndpointPolicyMiddleware>();
app.MapControllers();

Console.WriteLine($"StandaloneSpectator public listening on http://{listen}:{port}");
Console.WriteLine($"StandaloneSpectator admin listening on http://{listen}:{adminPort}");
if (statsFile.Length > 0) Log($"stats persistence enabled: {statsFile}");
await app.RunAsync();
