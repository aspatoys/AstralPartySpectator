using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using StandaloneSpectator;
using StandaloneSpectator.Controllers;
using StandaloneSpectator.Services;

var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "spectator-security-http-" + Guid.NewGuid().ToString("N")));
WebApplication? app = null;
try
{
    var publicRoot = Directory.CreateDirectory(Path.Combine(directory.FullName, "public"));
    var adminRoot = Directory.CreateDirectory(Path.Combine(directory.FullName, "admin"));
    var handoffRoot = Directory.CreateDirectory(Path.Combine(directory.FullName, "handoff"));
    await File.WriteAllTextAsync(Path.Combine(publicRoot.FullName, "index.html"), "PUBLIC_PAGE");
    await File.WriteAllTextAsync(Path.Combine(adminRoot.FullName, "index.html"), "ADMIN_PAGE");
    await File.WriteAllTextAsync(Path.Combine(directory.FullName, "outside.txt"), "OUTSIDE_SECRET_MARKER");
    Directory.CreateDirectory(Path.Combine(adminRoot.FullName, "assets"));
    await File.WriteAllTextAsync(Path.Combine(adminRoot.FullName, "assets", "app.js"), "ADMIN_ASSET");
    int publicPort = FreePort(), adminPort;
    do { adminPort = FreePort(); } while (adminPort == publicPort);
    var clock = new TestClock();
    using var stats = new StatsCollector();
    var security = new SecurityManager(publicPort, adminPort);
    var auth = new AuthSession(null, handoffRoot.FullName);
    using var schema = new ProtocolSchema(directory.FullName);
    using var queries = new QueryService(schema, null, auth, _ => { });
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = [], WebRootPath = publicRoot.FullName, ContentRootPath = directory.FullName,
        ApplicationName = typeof(AdminController).Assembly.GetName().Name
    });
    builder.Logging.ClearProviders();
    builder.WebHost.ConfigureKestrel(k =>
    {
        k.Listen(IPAddress.Loopback, publicPort);
        k.Listen(IPAddress.Loopback, adminPort);
        k.Limits.MaxRequestBodySize = 65536;
    });
    builder.Services.AddSingleton<TimeProvider>(clock);
    builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    builder.Services.AddSingleton(new AccessSettings("*", "synthetic-test-password", publicPort, adminPort));
    builder.Services.AddSingleton(security);
    builder.Services.AddSingleton(stats);
    builder.Services.AddSingleton(auth);
    builder.Services.AddSingleton(auth.Pool);
    builder.Services.AddSingleton(schema);
    builder.Services.AddSingleton(queries);
    var versionPolicies = new ClientVersionPolicyService(Path.Combine(directory.FullName, "client-policies.json"), clock);
    var endpointPolicies = new EndpointPolicyService(Path.Combine(directory.FullName, "endpoint-policies.json"));
    builder.Services.AddSingleton(versionPolicies);
    builder.Services.AddSingleton(endpointPolicies);
    builder.Services.AddSingleton<Action<string>>(_ => { });
    builder.Services.AddAdminAuthentication();
    builder.Services.AddControllers().AddApplicationPart(typeof(AdminController).Assembly);
    app = builder.Build();
    app.UseTrustedProxyHeaders([IPAddress.Loopback]);
    app.UseMiddleware<ApiRequestMiddleware>();
    app.UseSpectatorStaticSites(security, endpointPolicies, adminRoot.FullName);
    app.UseRouting();
    app.UseAuthentication();
    app.UseAuthorization();
    app.UseMiddleware<EndpointPolicyMiddleware>();
    app.MapControllers();
    await app.StartAsync();

    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(8) };
    client.DefaultRequestHeaders.UserAgent.ParseAdd("SecurityRegression/1.0");
    string publicUrl = $"http://127.0.0.1:{publicPort}", adminUrl = $"http://127.0.0.1:{adminPort}";
    Assert(await client.GetStringAsync(publicUrl + "/") == "PUBLIC_PAGE", "public site");
    Assert(await client.GetStringAsync(adminUrl + "/") == "ADMIN_PAGE", "admin login site");
    Assert(await client.GetStringAsync(adminUrl + "/assets/app.js") == "ADMIN_ASSET", "admin static assets");
    await Status(HttpMethod.Get, publicUrl + "/api/stats", 404);
    await Status(HttpMethod.Post, publicUrl + "/auth/import", 404);
    await Status(HttpMethod.Get, adminUrl + "/query/", 404);
    await Status(HttpMethod.Get, adminUrl + "/api/stats", 401);
    await Status(HttpMethod.Post, adminUrl + "/auth/import", 401);
    Assert(!File.Exists(Path.Combine(handoffRoot.FullName, "request.json")), "anonymous import never starts handoff");

    foreach (var path in new[] { "/..%5coutside.txt", "/C:%5cWindows%5cwin.ini", "/assets/../../outside.txt", "/assets/%2e%2e/%2e%2e/outside.txt" })
    {
        using var response = await client.GetAsync(adminUrl + path);
        Assert(!response.IsSuccessStatusCode, "reject path escape " + path);
        Assert(!(await response.Content.ReadAsStringAsync()).Contains("OUTSIDE_SECRET_MARKER"), "outside file never returned");
    }

    // Invalid queries must not consume the one-per-second global admission allowance.
    await Status(HttpMethod.Get, publicUrl + "/query?id=", 400);
    await Status(HttpMethod.Get, publicUrl + "/query?id=123456", 409); // reaches missing-auth check instead of 429
    for (var i = 0; i < 5; i++)
    {
        try { await queries.QueryAsync("123456", CancellationToken.None); throw new Exception("Expected missing auth"); }
        catch (InvalidOperationException) { }
    }
    using (var canceled = new CancellationTokenSource())
    {
        canceled.Cancel();
        try { await queries.QueryAsync("123456", canceled.Token); throw new Exception("Expected cancellation"); }
        catch (OperationCanceledException) { }
    }
    try { await queries.QueryAsync("123456", CancellationToken.None); throw new Exception("Expected missing auth"); }
    catch (InvalidOperationException) { } // cancellation/failure did not leak any slot

    await Status(HttpMethod.Get, adminUrl + "/api/client-activity", 401);
    await Status(HttpMethod.Get, adminUrl + "/api/client-policies", 401);
    await Status(HttpMethod.Get, adminUrl + "/api/endpoint-policies", 401);
    await Status(HttpMethod.Get, publicUrl + "/api/client-activity", 404);
    string firstCookie = await Login(), secondCookie = await Login();
    await Status(HttpMethod.Get, adminUrl + "/api/client-activity", 200, firstCookie);
    await Status(HttpMethod.Get, adminUrl + "/api/client-activity?minutes=999", 400, firstCookie);
    await SaveRule("/api/client-policies", new { client = "AstralParty.Toys", version = "1.0.7", blocked = true, upgradeMessage = "请升级到新版", latestVersion = "1.0.8", upgradeUrl = "https://example.org/mod" }, firstCookie);
    using (var request = new HttpRequestMessage(HttpMethod.Get, publicUrl + "/query?id=VERSIONTEST"))
    {
        request.Headers.UserAgent.ParseAdd("AstralParty.Toys Mod/1.0.7 (HandViewerMod)");
        using var response = await client.SendAsync(request);
        Assert(response.StatusCode == HttpStatusCode.Forbidden, "version disable enforced on public query");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert(body.RootElement.GetProperty("error").GetString() == "client_version_blocked", "version block response");
        Assert(response.Headers.GetValues("X-Spectator-Latest-Version").Single() == "1.0.8", "upgrade header");
        Assert(Uri.UnescapeDataString(response.Headers.GetValues("X-Spectator-Upgrade-Message").Single()) == "请升级到新版", "Unicode upgrade header encoded safely");
    }
    await SaveRule("/api/endpoint-policies", new { path = "/health", method = "GET", enabled = false, statusCode = 451, message = "测试维护消息" }, firstCookie);
    using (var response = await client.GetAsync(publicUrl + "/health"))
    {
        Assert((int)response.StatusCode == 451, "custom endpoint error code");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert(body.RootElement.GetProperty("message").GetString() == "测试维护消息", "custom endpoint message");
    }
    await SaveRule("/api/endpoint-policies", new { path = "/health", method = "GET", enabled = true, statusCode = 503, message = "维护" }, firstCookie);
    await Status(HttpMethod.Get, publicUrl + "/health", 200);
    await SaveRule("/api/endpoint-policies", new { path = "/auth/import", method = "POST", enabled = false, statusCode = 503, message = "维护" }, firstCookie);
    await Status(HttpMethod.Post, adminUrl + "/auth/import", 401);
    await Status(HttpMethod.Post, adminUrl + "/auth/import", 503, firstCookie);
    await SaveRule("/api/endpoint-policies", new { path = "/auth/import", method = "POST", enabled = true, statusCode = 503, message = "维护" }, firstCookie);

    await SaveRule("/api/endpoint-policies", new { path = "/", method = "GET", enabled = false, statusCode = 503, message = "<h3>系统维护</h3><p>网页访问已暂停</p>" }, firstCookie);
    using (var webResp = await client.GetAsync(publicUrl + "/"))
    {
        Assert((int)webResp.StatusCode == 503, "web access disabled status");
        Assert(webResp.Content.Headers.ContentType?.MediaType == "text/html", "web access returns text/html");
        string html = await webResp.Content.ReadAsStringAsync();
        Assert(html.Contains("<h3>系统维护</h3>") && html.Contains("<p>网页访问已暂停</p>"), "web access renders rejection html");
    }
    using (var indexResp = await client.GetAsync(publicUrl + "/index.html"))
    {
        Assert((int)indexResp.StatusCode == 503, "web access index.html disabled");
        string html = await indexResp.Content.ReadAsStringAsync();
        Assert(html.Contains("网页访问已关闭"), "web access index.html renders rejection html");
    }
    using (var uiReq = new HttpRequestMessage(HttpMethod.Get, publicUrl + "/ui/config"))
    {
        uiReq.Headers.Add("X-Spectator-UI", "1");
        using var uiConfigResp = await client.SendAsync(uiReq);
        Assert((int)uiConfigResp.StatusCode == 503, "ui config blocked when web disabled");
    }
    await SaveRule("/api/endpoint-policies", new { path = "/", method = "GET", enabled = true, statusCode = 503, message = "恢复" }, firstCookie);
    Assert(await client.GetStringAsync(publicUrl + "/") == "PUBLIC_PAGE", "public site restored");
    await SaveRule("/api/client-policies/remove", new { client = "AstralParty.Toys", version = "1.0.7" }, firstCookie);
    Assert(firstCookie != secondCookie, "independent login tickets");
    await Status(HttpMethod.Get, adminUrl + "/api/stats", 200, firstCookie);
    await Status(HttpMethod.Get, adminUrl + "/api/stats", 200, secondCookie);
    await Status(HttpMethod.Get, adminUrl + "/logout", 405, firstCookie);
    using (var request = new HttpRequestMessage(HttpMethod.Post, adminUrl + "/auth/import"))
    {
        request.Headers.Add("Cookie", firstCookie);
        request.Headers.Add("Origin", "https://unrelated.invalid");
        using var response = await client.SendAsync(request);
        Assert(response.StatusCode == HttpStatusCode.Forbidden, "cross-origin mutation rejected");
    }
    await Status(HttpMethod.Post, adminUrl + "/logout", 302, firstCookie);
    await Status(HttpMethod.Get, adminUrl + "/api/stats", 401, firstCookie); // replay old cookie
    await Status(HttpMethod.Get, adminUrl + "/api/stats", 200, secondCookie);

    // Account uploads are administrator-only and never return credential contents.
    await Status(HttpMethod.Post, publicUrl + "/api/admin/accounts/default/credentials/files", 404);
    await Status(HttpMethod.Post, adminUrl + "/api/admin/accounts/default/credentials/files", 401);
    var syntheticCredential = new AuthHandoff("", DateTime.UtcNow, "127.0.0.1", 1, "synthetic", "AQID", 3, 3, 0);
    using (var upload = new HttpRequestMessage(HttpMethod.Post, adminUrl + "/api/admin/accounts/default/credentials/files"))
    {
        upload.Headers.Add("Cookie", secondCookie);
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(JsonSerializer.Serialize(syntheticCredential, new JsonSerializerOptions(JsonSerializerDefaults.Web))), "credential", "account.json");
        upload.Content = form;
        using var response = await client.SendAsync(upload);
        Assert(response.StatusCode == HttpStatusCode.OK, "JSON file upload");
        Assert(!(await response.Content.ReadAsStringAsync()).Contains("connectRequestBase64"), "upload does not echo credentials");
        Assert(auth.LoadedAuth == syntheticCredential, "JSON upload hot loads");
    }
    using (var upload = new HttpRequestMessage(HttpMethod.Post, adminUrl + "/api/admin/accounts/default/credentials/files"))
    {
        upload.Headers.Add("Cookie", secondCookie);
        var form = new MultipartFormDataContent();
        form.Add(new StringContent("{\"connectRequestBase64\":\"RAW_SECRET_MARKER\""), "credential", "account.json");
        upload.Content = form;
        using var response = await client.SendAsync(upload);
        Assert(response.StatusCode == HttpStatusCode.BadRequest, "bad JSON upload rejected");
        Assert(!(await response.Content.ReadAsStringAsync()).Contains("RAW_SECRET_MARKER"), "parse errors do not echo secrets");
        Assert(auth.LoadedAuth == syntheticCredential, "failed JSON upload preserves current credentials");
    }

    // A fake local mod responds only to this test's fresh handoff request; no game connection is made.
    using (var importRequest = new HttpRequestMessage(HttpMethod.Post, adminUrl + "/auth/import"))
    {
        importRequest.Headers.Add("Cookie", secondCookie);
        var import = client.SendAsync(importRequest);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        string requestPath = Path.Combine(handoffRoot.FullName, "request.json");
        while (!File.Exists(requestPath)) await Task.Delay(10, deadline.Token);
        using var nonceDocument = JsonDocument.Parse(await File.ReadAllTextAsync(requestPath, deadline.Token));
        var handoff = new AuthHandoff(nonceDocument.RootElement.GetProperty("nonce").GetString()!, DateTime.UtcNow,
            "127.0.0.1", 1, "synthetic", "bm90LWEtZ2FtZS1jcmVkZW50aWFs");
        var responsePath = Path.Combine(handoffRoot.FullName, "response.json");
        await File.WriteAllTextAsync(responsePath + ".tmp", JsonSerializer.Serialize(handoff), deadline.Token);
        File.Move(responsePath + ".tmp", responsePath);
        using var response = await import;
        Assert(response.StatusCode == HttpStatusCode.OK, "authorized import completes");
        Assert(auth.LoadedAuth != null, "authorized import loads handoff");
    }
    clock.Advance(TimeSpan.FromHours(13));
    await Status(HttpMethod.Get, adminUrl + "/api/stats", 401, secondCookie);
    _ = await Login(https: true); // secure attribute honors the trusted proxy scheme

    // A resolved IP stays locked even when CF-Connecting-IP is varied.
    for (var i = 0; i < 5; i++)
    {
        using var request = LoginRequest("incorrect");
        request.Headers.Add("X-Forwarded-For", "198.51.100.23");
        request.Headers.Add("CF-Connecting-IP", $"192.0.2.{i + 1}");
        using var response = await client.SendAsync(request);
        Assert(response.StatusCode == HttpStatusCode.Redirect, "failed login counted");
    }
    using (var request = LoginRequest("synthetic-test-password"))
    {
        request.Headers.Add("X-Forwarded-For", "198.51.100.23");
        request.Headers.Add("CF-Connecting-IP", "127.0.0.1");
        using var response = await client.SendAsync(request);
        Assert((int)response.StatusCode == 429, "CF spoof cannot escape login lock");
    }

    var serializedStats = JsonSerializer.Serialize(stats.Snapshot());
    Assert(!serializedStats.Contains("synthetic-test-password") && !serializedStats.Contains("incorrect") &&
        !serializedStats.Contains(firstCookie), "audit excludes credentials and cookies");
    await VerifyForwarding(app.Services);
    await VerifyTransportCancellation();
    Console.WriteLine("HTTP security smoke passed: port isolation, static traversal, authenticated import, independent sessions, logout replay, expiry, CSRF, trusted proxies, login lock, audit redaction and cancellation.");

    async Task SaveRule(string path, object value, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, adminUrl + path);
        request.Headers.Add("Cookie", cookie);
        request.Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        Assert(response.StatusCode == HttpStatusCode.OK, "save policy " + path + ": " + await response.Content.ReadAsStringAsync());
    }
    HttpRequestMessage LoginRequest(string password) => new(HttpMethod.Post, adminUrl + "/login")
    {
        Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["password"] = password })
    };
    async Task<string> Login(bool https = false)
    {
        using var request = LoginRequest("synthetic-test-password");
        if (https)
        {
            request.Headers.Add("X-Forwarded-For", "198.51.100.24");
            request.Headers.Add("X-Forwarded-Proto", "https");
        }
        using var response = await client.SendAsync(request);
        Assert(response.StatusCode == HttpStatusCode.Redirect, "login redirects");
        string cookie = response.Headers.GetValues("Set-Cookie").Single(v => v.StartsWith(AccessSettings.AdminCookie + "="));
        Assert(cookie.Contains("httponly", StringComparison.OrdinalIgnoreCase) && cookie.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase), "cookie flags");
        if (https) Assert(cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase), "proxied HTTPS sets secure cookie");
        return cookie.Split(';')[0];
    }
    async Task Status(HttpMethod method, string url, int expected, string? cookie = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (cookie != null) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        Assert((int)response.StatusCode == expected, $"{method} {url}: expected {expected}, got {(int)response.StatusCode}");
    }
}
finally
{
    if (app != null) { await app.StopAsync(); await app.DisposeAsync(); }
    // Exact fresh temporary directory created at the beginning of this test.
    directory.Delete(recursive: true);
}

static async Task VerifyForwarding(IServiceProvider services)
{
    foreach (bool trust in new[] { false, true })
    foreach (string peer in new[] { "127.0.0.1", "198.51.100.10" })
    {
        var pipeline = new ApplicationBuilder(services);
        pipeline.UseTrustedProxyHeaders(trust ? [IPAddress.Loopback] : []);
        pipeline.Run(context =>
        {
            bool shouldForward = trust && peer == "127.0.0.1";
            Assert(StatsCollector.ClientIp(context) == (shouldForward ? "203.0.113.55" : peer), "trusted proxy boundary");
            Assert(context.Request.Scheme == (shouldForward ? "https" : "http"), "trusted scheme boundary");
            Assert(StatsCollector.IsExternal(context) == (shouldForward || peer != "127.0.0.1"), "external classification uses resolved peer");
            return Task.CompletedTask;
        });
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        ctx.Request.Scheme = "http";
        ctx.Request.Headers["X-Forwarded-For"] = "10.0.0.9, 203.0.113.55";
        ctx.Request.Headers["CF-Connecting-IP"] = "10.0.0.8";
        ctx.Request.Headers["X-Forwarded-Proto"] = "https";
        await pipeline.Build()(ctx);
    }
}

static async Task VerifyTransportCancellation()
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    try
    {
        await using var transport = new NativeTcpClient(TimeSpan.FromSeconds(2));
        var accepting = listener.AcceptTcpClientAsync();
        await transport.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        using var peer = await accepting;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        try { await transport.CallAsync(5001, [], cancellation.Token); throw new Exception("Expected canceled RPC"); }
        catch (OperationCanceledException) { }
        await transport.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
    }
    finally { listener.Stop(); }
}

static int FreePort()
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
    finally { listener.Stop(); }
}
static void Assert(bool condition, string label) { if (!condition) throw new Exception(label); }
sealed class TestClock : TimeProvider
{
    DateTimeOffset now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan amount) => now += amount;
}
