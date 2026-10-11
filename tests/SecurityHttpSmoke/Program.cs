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
    using var queries = new QueryService(directory.FullName, null, auth, _ => { });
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
    builder.Services.AddSingleton(queries);
    builder.Services.AddSingleton<Action<string>>(_ => { });
    builder.Services.AddAdminAuthentication();
    builder.Services.AddControllers().AddApplicationPart(typeof(AdminController).Assembly);
    app = builder.Build();
    app.UseTrustedProxyHeaders([IPAddress.Loopback]);
    app.UseMiddleware<ApiRequestMiddleware>();
    app.UseSpectatorStaticSites(security, adminRoot.FullName);
    app.UseRouting();
    app.UseAuthentication();
    app.UseAuthorization();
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

    string firstCookie = await Login(), secondCookie = await Login();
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
