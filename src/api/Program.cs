using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StandaloneSpectator;

string? protocolDirectory=Environment.GetEnvironmentVariable("SPECTATOR_PROTOCOL_DIR"),
    handoffDirectory=Environment.GetEnvironmentVariable("SPECTATOR_HANDOFF_DIR"),
    cachePath=Environment.GetEnvironmentVariable("SPECTATOR_CACHE_PATH"),
    keyPath=Environment.GetEnvironmentVariable("SPECTATOR_CREDENTIAL_KEY_FILE"),
    webPath=Environment.GetEnvironmentVariable("SPECTATOR_WEB_ROOT"),
    dataPath=Environment.GetEnvironmentVariable("SPECTATOR_DATA_DIR");
int port=int.TryParse(Environment.GetEnvironmentVariable("PORT"),out var environmentPort)&&environmentPort is >0 and <=65535?environmentPort:18743;
string listen=Environment.GetEnvironmentVariable("SPECTATOR_LISTEN") ?? "127.0.0.1";
var allowedHosts=(Environment.GetEnvironmentVariable("SPECTATOR_ALLOWED_HOSTS") ?? "127.0.0.1,localhost").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
for(int i=0;i<args.Length;i++)
{
    if(args[i]=="--protocol"&&i+1<args.Length)protocolDirectory=Path.GetFullPath(args[++i]);
    else if(args[i]=="--handoff"&&i+1<args.Length)handoffDirectory=Path.GetFullPath(args[++i]);
    else if(args[i]=="--credential-cache"&&i+1<args.Length)cachePath=Path.GetFullPath(args[++i]);
    else if(args[i]=="--credential-key-file"&&i+1<args.Length)keyPath=Path.GetFullPath(args[++i]);
    else if(args[i]=="--web-root"&&i+1<args.Length)webPath=Path.GetFullPath(args[++i]);
    else if(args[i]=="--data"&&i+1<args.Length)dataPath=Path.GetFullPath(args[++i]);
    else if(args[i]=="--listen"&&i+1<args.Length)listen=args[++i];
    else if(args[i]=="--port"&&i+1<args.Length&&int.TryParse(args[++i],out var p)&&p>0&&p<=65535)port=p;
    else throw new ArgumentException("Usage: --protocol <dir> --handoff <dir> [--web-root <dir>] [--data <dir>] [--credential-cache <file>] [--listen <host>] [--port <port>]");
}
if(protocolDirectory==null||handoffDirectory==null)throw new ArgumentException("Set SPECTATOR_PROTOCOL_DIR/SPECTATOR_HANDOFF_DIR or pass --protocol/--handoff.");
webPath ??= Path.Combine(AppContext.BaseDirectory,"wwwroot");
var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
void Log(string message)=>Console.WriteLine($"[spectator] {DateTime.UtcNow:O} {message}");
CredentialStore? credentialStore=cachePath==null?null:new CredentialStore(cachePath,keyPath);
AuthHandoff? loadedAuth=credentialStore?.Exists==true?credentialStore.Load():null;
using var authGate=new SemaphoreSlim(1,1);
using var queryGate=new SemaphoreSlim(1,1);
SpectatorCatalog? catalog=dataPath==null?null:new SpectatorCatalog(protocolDirectory,dataPath);
const string AdminPath="/admin666999";
const string AdminCookie="spectator_admin";
string adminPassword=Environment.GetEnvironmentVariable("SPECTATOR_ADMIN_PASSWORD") is { Length: >0 } configuredPassword?configuredPassword:"hikariHIKARI666999";
string adminSession=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
string statsFile=Environment.GetEnvironmentVariable("SPECTATOR_STATS_FILE") ?? "";
var stats=new StatsCollector(statsFile,Log);
var builder=WebApplication.CreateBuilder(new WebApplicationOptions{Args=Array.Empty<string>(),WebRootPath=webPath});
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k=>{k.Listen(IPAddress.Parse(listen),port);k.Limits.MaxRequestBodySize=4096;});
var app=builder.Build();
app.Use(async(ctx,next)=>
{
    try
    {
        ctx.Response.Headers.CacheControl="no-store";
        ctx.Response.Headers["X-Frame-Options"]="DENY";
        ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
        if(!allowedHosts.Contains("*")&&!allowedHosts.Contains("0.0.0.0")&&!allowedHosts.Contains(ctx.Request.Host.Host)){ctx.Response.StatusCode=403;return;}
        bool uiFile=ctx.Request.Path=="/"||ctx.Request.Path.StartsWithSegments("/assets")||ctx.Request.Path=="/favicon.svg";
        bool uiConfig=ctx.Request.Path=="/ui/config";
        bool publicQuery=ctx.Request.Path=="/query";
        bool adminPage=ctx.Request.Path==AdminPath;
        if(uiConfig&&(ctx.Request.Headers["X-Spectator-UI"]!="1"||ctx.Request.Headers["Sec-Fetch-Site"]=="cross-site")){ctx.Response.StatusCode=403;return;}
        // The admin dashboard is LAN-only: traffic from the internet (via the Cloudflare tunnel) goes home.
        if(adminPage&&StatsCollector.IsExternal(ctx)){ctx.Response.Redirect("/");return;}
        if(!uiFile&&!uiConfig&&!adminPage&&ctx.Request.Path!="/health"&&!publicQuery&&!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(ctx.Request.Headers.Authorization.ToString()),Encoding.UTF8.GetBytes("Bearer "+token)))
        {ctx.Response.StatusCode=401;await ctx.Response.WriteAsJsonAsync(new{error="unauthorized"});return;}
        try{await next(ctx);}
        catch(OperationCanceledException){if(!ctx.Response.HasStarted)ctx.Response.StatusCode=408;}
        catch(Exception e)
        {
            Log($"request failed path={ctx.Request.Path} type={e.GetType().Name} officialError={(e as OfficialRpcException)?.Code.ToString() ?? "none"}");
            // Never serialize exceptions or raw protocol payload: authentication may contain secrets.
            var code=e is ArgumentException or JsonException or FormatException ? 400 : e is TimeoutException ? 504 : e is InvalidOperationException ? 409 : 503;
            if(!ctx.Response.HasStarted)
            {
                short? serverError=e is OfficialRpcException rpc?(short?)rpc.Code:null;
                ctx.Response.StatusCode=code;
                await ctx.Response.WriteAsJsonAsync(new{error=e is TimeoutException?"operation_timeout":"operation_failed",category=e.GetType().Name,serverError,serverMessage=ServerErrorMessages.ServerErrorMessage(serverError)});
            }
        }
    }
    finally { stats.Record(ctx,ctx.Response.StatusCode); }
});
if(webPath!=null){app.UseDefaultFiles();app.UseStaticFiles();}
app.MapGet("/ui/config",()=>Results.Json(new{token}));
app.MapGet("/health",()=>Results.Json(new{status="ok",implementation="standalone_tcp",unityRuntimeLoaded=false}));
app.MapGet("/status",()=>Results.Json(new{status=loadedAuth==null?"authentication_required":"ready_for_query",authenticated=loadedAuth!=null,connected=false,oneShot=true}));
app.MapPost("/auth/import",async(HttpContext ctx)=>
{
    await authGate.WaitAsync(ctx.RequestAborted);
    try
    {
        Directory.CreateDirectory(handoffDirectory);
        string requestPath=Path.Combine(handoffDirectory,"request.json"),responsePath=Path.Combine(handoffDirectory,"response.json");
        if(File.Exists(requestPath)||File.Exists(responsePath))throw new InvalidOperationException("Existing handoff must be inspected before use.");
        string nonce=Guid.NewGuid().ToString("N"),temp=requestPath+".tmp";
        await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(new{nonce}),ctx.RequestAborted);
        File.Move(temp,requestPath);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            while(!deadline.IsCancellationRequested)
            {
                if(File.Exists(responsePath))
                {
                    var bytes=await File.ReadAllBytesAsync(responsePath,deadline.Token);
                    if(bytes.Length>65536)throw new InvalidDataException("Handoff too large");
                    var handoff=JsonSerializer.Deserialize<AuthHandoff>(bytes,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException("Handoff missing");
                    if(handoff.Nonce!=nonce)throw new InvalidDataException("Nonce mismatch");
                    var age=DateTime.UtcNow-handoff.CapturedUtc.ToUniversalTime();
                    if(age<TimeSpan.FromSeconds(-2)||age>TimeSpan.FromSeconds(30)||handoff.Port<1||handoff.Port>65535||string.IsNullOrWhiteSpace(handoff.Host)||string.IsNullOrEmpty(handoff.ConnectRequestBase64))throw new InvalidDataException("Handoff unavailable");
                    if(handoff.ProtocolVersion1 is <0 or >255 || handoff.ProtocolVersion2 is <0 or >255 || handoff.ProtocolVersion3 is <0 or >255)
                        throw new InvalidDataException("Invalid resource version");
                    credentialStore?.Save(handoff);
                    loadedAuth=handoff;
                    File.Delete(responsePath);
                    Array.Clear(bytes);
                    await ctx.Response.WriteAsJsonAsync(new{status="authentication_loaded",next="Close the game to avoid concurrent account sessions."},ctx.RequestAborted);
                    return;
                }
                await Task.Delay(200,deadline.Token);
            }
            throw new TimeoutException("Handoff not ready");
        }
        finally{if(File.Exists(requestPath))File.Delete(requestPath);}
    }
    finally{authGate.Release();}
});
async Task QueryOnce(HttpContext ctx,string code)
{
    await queryGate.WaitAsync(ctx.RequestAborted);
    IResult result;
    try
    {
        if(loadedAuth==null)throw new InvalidOperationException("Authentication file is not loaded.");
        await using var oneShot=new SpectatorClient(new ProtocolMessages(protocolDirectory),loadedAuth,Log);
        var snapshot=await oneShot.QueryOnce(code,ctx.RequestAborted);
        result=Results.Json(catalog==null?snapshot:catalog.Enrich(snapshot));
    }
    finally { queryGate.Release(); }
    // Write the result explicitly: an async lambda returning IResult here would bind to the
    // RequestDelegate overload and silently drop the body.
    await result.ExecuteAsync(ctx);
}
app.MapGet("/query",(HttpContext ctx)=>QueryOnce(ctx,ReadQueryString(ctx,"id")));
app.MapPost("/query",async(HttpContext ctx)=>await QueryOnce(ctx,await ReadString(ctx,"watchCode")));
bool AdminAuthed(HttpContext ctx)=>FixedEquals(ctx.Request.Cookies[AdminCookie]??"",adminSession);
async Task AdminGet(HttpContext ctx)
{
    if(ctx.Request.Query["logout"]=="1")
    {
        ctx.Response.Cookies.Delete(AdminCookie,new CookieOptions{Path=AdminPath});
        ctx.Response.Redirect(AdminPath);
        return;
    }
    bool authed=AdminAuthed(ctx);
    if(ctx.Request.Query["format"]=="json")
    {
        if(!authed){ctx.Response.StatusCode=401;await ctx.Response.WriteAsJsonAsync(new{error="unauthorized"},ctx.RequestAborted);return;}
        await ctx.Response.WriteAsJsonAsync(stats.Snapshot(),ctx.RequestAborted);
        return;
    }
    ctx.Response.ContentType="text/html; charset=utf-8";
    await ctx.Response.WriteAsync(authed?AdminStatsHtml(stats):AdminLoginHtml(ctx.Request.Query["e"]=="1"),ctx.RequestAborted);
}
async Task AdminPost(HttpContext ctx)
{
    if(!ctx.Request.HasFormContentType){ctx.Response.Redirect(AdminPath);return;}
    var form=await ctx.Request.ReadFormAsync(ctx.RequestAborted);
    if(FixedEquals(form["password"].ToString(),adminPassword))
    {
        ctx.Response.Cookies.Append(AdminCookie,adminSession,new CookieOptions{HttpOnly=true,SameSite=SameSiteMode.Strict,Path=AdminPath,Secure=ctx.Request.IsHttps,MaxAge=TimeSpan.FromHours(12)});
        ctx.Response.Redirect(AdminPath);
        return;
    }
    ctx.Response.Redirect(AdminPath+"?e=1");
}
app.MapGet(AdminPath,AdminGet);
app.MapPost(AdminPath,AdminPost);
Console.WriteLine($"StandaloneSpectator listening on http://127.0.0.1:{port}");
if(statsFile.Length>0)Log($"stats persistence enabled: {statsFile}");
using var statsFlush=new CancellationTokenSource();
var statsFlushLoop=Task.Run(async()=>
{
    while(!statsFlush.IsCancellationRequested)
    {
        try{await Task.Delay(TimeSpan.FromSeconds(30),statsFlush.Token);}catch(OperationCanceledException){return;}
        stats.Save();
    }
});
try{await app.RunAsync();}
finally
{
    statsFlush.Cancel();
    try{await statsFlushLoop;}catch{}
    stats.Save();
}

static string ReadQueryString(HttpContext ctx,string key)
{
    var value=ctx.Request.Query[key].ToString();
    if(string.IsNullOrWhiteSpace(value)||value.Length>128||value.Any(char.IsControl)||value!=value.Trim())throw new ArgumentException($"Missing or invalid query parameter: {key}");
    return value;
}

static async Task<string> ReadString(HttpContext ctx,string key)
{
    using var document=await JsonDocument.ParseAsync(ctx.Request.Body,new JsonDocumentOptions{MaxDepth=4},ctx.RequestAborted);
    if(document.RootElement.ValueKind!=JsonValueKind.Object)throw new ArgumentException("Object required");
    var props=document.RootElement.EnumerateObject().ToArray();
    if(props.Length!=1||props[0].Name!=key||props[0].Value.ValueKind!=JsonValueKind.String)throw new ArgumentException("Invalid request");
    var value=props[0].Value.GetString();if(string.IsNullOrWhiteSpace(value)||value.Length>128||value.Any(char.IsControl)||value!=value.Trim())throw new ArgumentException("Invalid value");return value;
}

static bool FixedEquals(string a,string b)=>CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a),Encoding.UTF8.GetBytes(b));

string AdminLoginHtml(bool error)=>$$"""
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>观战台 · 管理</title>
<style>
:root{color-scheme:dark}
body{margin:0;min-height:100vh;display:grid;place-items:center;font:15px/1.6 -apple-system,Segoe UI,Roboto,"Microsoft YaHei",sans-serif;background:#0d1117;color:#e6edf3}
form{background:#161b22;border:1px solid #21262d;border-radius:14px;padding:28px;width:min(90vw,340px)}
h1{font-size:18px;margin:0 0 6px}
p{color:#8b949e;margin:0 0 16px;font-size:13px}
input,button{width:100%;box-sizing:border-box;font:inherit;border-radius:8px}
input{padding:10px 12px;background:#0d1117;border:1px solid #30363d;color:#e6edf3;margin-bottom:12px}
button{padding:10px 12px;background:#238636;border:1px solid #2ea043;color:#fff;font-weight:600;cursor:pointer}
.err{color:#ff7b72;font-size:13px;min-height:18px;margin:0 0 8px}
</style>
</head>
<body>
<form method="post" action="{{AdminPath}}">
<h1>观战台管理</h1>
<p>仅限局域网访问。请输入管理密码。</p>
<div class="err">{{(error?"密码错误，请重试。":"")}}</div>
<input type="password" name="password" autocomplete="current-password" placeholder="管理密码" autofocus required>
<button type="submit">进入</button>
</form>
</body>
</html>
""";

static string AdminStatsHtml(StatsCollector stats)
{
    const string template = """
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>观战台 · 访问统计</title>
<style>
:root{color-scheme:dark}
*{box-sizing:border-box}
body{margin:0;font:14px/1.5 -apple-system,Segoe UI,Roboto,"Microsoft YaHei",sans-serif;background:#0d1117;color:#e6edf3}
header{padding:16px 22px;border-bottom:1px solid #21262d;display:flex;flex-wrap:wrap;gap:12px;align-items:baseline;justify-content:space-between;position:sticky;top:0;background:#0d1117;z-index:2}
h1{font-size:17px;margin:0}
h2{font-size:13px;color:#8b949e;text-transform:uppercase;letter-spacing:.06em;margin:0 0 8px}
a{color:#58a6ff;text-decoration:none}
a:hover{text-decoration:underline}
.wrap{padding:18px 22px;max-width:1200px;margin:0 auto}
.cards{display:grid;grid-template-columns:repeat(auto-fill,minmax(140px,1fr));gap:12px;margin-bottom:20px}
.card{background:#161b22;border:1px solid #21262d;border-radius:10px;padding:12px 14px}
.card .v{font-size:22px;font-weight:700}
.card .k{color:#8b949e;font-size:12px;margin-top:2px}
section{margin:0 0 24px}
table{border-collapse:collapse;width:100%;font-size:13px}
th,td{text-align:left;padding:6px 10px;border-bottom:1px solid #21262d;vertical-align:top}
th{color:#8b949e;font-weight:600;position:sticky;top:0;background:#161b22}
td.n,th.n{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}
.mono{font-family:ui-monospace,SFMono-Regular,Consolas,monospace;font-size:12px;word-break:break-all}
.tag{font-size:11px;padding:1px 7px;border-radius:6px;white-space:nowrap}
.tag.ext{background:#3d1d1d;color:#ff7b72}
.tag.lan{background:#12331d;color:#3fb950}
.scroll{max-height:420px;overflow:auto;border:1px solid #21262d;border-radius:10px}
.grid2{display:grid;grid-template-columns:1fr 1fr;gap:20px}
@media(max-width:760px){.grid2{grid-template-columns:1fr}}
</style>
</head>
<body>
<header>
<h1>观战台 · 访问统计</h1>
<div><a href="?format=json">JSON</a> · <a href="?logout=1">退出</a></div>
</header>
<div class="wrap" id="app"></div>
<script>
const D = /*DATA*/;
const since = t => new Date(t).toLocaleString('zh-CN',{hour12:false});
const esc = s => String(s).replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
const kv = (title,rows) => `<section><h2>${title}</h2><div class="scroll"><table><tbody>${rows.map(r=>`<tr><td class="mono">${esc(r.key)}</td><td class="n">${r.count}</td></tr>`).join('')}</tbody></table></div></section>`;
const recentRows = D.recent.map(r=>`<tr><td>${since(r.time)}</td><td><span class="tag ${r.external?'ext':'lan'}">${r.external?'外网':'局域网'}</span></td><td class="mono">${esc(r.ip)}</td><td>${esc(r.method)}</td><td class="mono">${esc(r.path)}</td><td class="n">${r.status}</td><td class="mono">${esc(r.userAgent)}</td></tr>`).join('');
document.getElementById('app').innerHTML = `
<div class="cards">
<div class="card"><div class="v">${D.totalRequests}</div><div class="k">总请求</div></div>
<div class="card"><div class="v">${D.uniqueIps}</div><div class="k">独立 IP</div></div>
<div class="card"><div class="v">${D.uniqueUserAgents}</div><div class="k">独立 UA</div></div>
<div class="card"><div class="v">${D.lanRequests}</div><div class="k">局域网请求</div></div>
<div class="card"><div class="v">${D.externalRequests}</div><div class="k">外网请求</div></div>
<div class="card"><div class="v">${Math.floor(D.uptimeSeconds/3600)}h${Math.floor(D.uptimeSeconds%3600/60)}m</div><div class="k">运行时长</div></div>
</div>
<p style="color:#8b949e;font-size:12px">启动于 ${since(D.startedUtc)}${D.firstSeenUtc?' · 数据始于 '+since(D.firstSeenUtc):''} · ${D.persisted?'已持久化到 '+esc(D.statsFile):'仅内存，重启清零'}</p>
<div class="grid2">${kv('按路径',D.byPath)}${kv('按 IP',D.byIp)}</div>
<div class="grid2">${kv('按 User-Agent',D.byUserAgent)}${kv('按状态码',D.byStatus)}</div>
${kv('按天',D.byDay)}
<section><h2>最近请求</h2><div class="scroll"><table><thead><tr><th>时间</th><th>来源</th><th>IP</th><th>方法</th><th>路径</th><th class="n">状态</th><th>User-Agent</th></tr></thead><tbody>${recentRows}</tbody></table></div></section>`;
</script>
</body>
</html>
""";
    return template.Replace("/*DATA*/",JsonSerializer.Serialize(stats.Snapshot()));
}
