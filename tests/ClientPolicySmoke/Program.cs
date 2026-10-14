using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using StandaloneSpectator;
using StandaloneSpectator.Services;

var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "client-policy-test-" + Guid.NewGuid().ToString("N")));
try
{
    var identity = ModClientIdentity.Parse("AstralParty.Toys Mod/1.0.7 (HandViewerMod)");
    Check(identity == new ModClientIdentity("AstralParty.Toys", "1.0.7"), "exact user UA");
    Check(ModClientIdentity.Parse("AstralParty.Toys Mod/1.0.5 (HandViewerMod)").Version == "1.0.5", "older version");
    Check(ModClientIdentity.Parse("AstralParty.Toys Mod/1.0.8 (HandViewerMod)").Version == "1.0.8", "newer version");
    Check(ModClientIdentity.Parse("HandViewerMod/1.0.8") == new ModClientIdentity("HandViewerMod", "1.0.8"), "standalone Mod");
    Check(ModClientIdentity.Parse("Mozilla/5.0 Chrome/130.0.0").Client == "unknown", "browser not treated as Mod");
    Check(ModClientIdentity.Parse("AstralParty.Toys Mod/garbage (HandViewerMod)").Version == "unknown", "invalid version unknown");
    Check(ModClientIdentity.Parse("NotAstralParty.Toys Mod/1.0.7").Client == "unknown", "prefix spoof not matched");
    Check(ModClientIdentity.Parse("AstralParty.Toys Mod/01.0.7 (HandViewerMod)").Version == "1.0.7", "normalize leading zeros");
    var clock = new FakeClock();
    var file = Path.Combine(directory.FullName, "client-policies.json");
    var service = new ClientVersionPolicyService(file, clock);
    service.Upsert(new(identity.Client, identity.Version, RateLimitPerMinute: 2, UpgradeMessage: "请升级", LatestVersion: "1.0.8", UpgradeUrl: "https://example.org/mod"));
    Check(service.Evaluate(identity, "192.0.2.1").Allowed, "admit first");
    Check(service.Evaluate(identity, "::ffff:192.0.2.1").Allowed, "mapped IP same identity second");
    var blocked = service.Evaluate(identity, "192.0.2.1");
    Check(!blocked.Allowed && blocked.StatusCode == 429 && blocked.RetryAfterSeconds == 60, "per IP version throttle");
    Check(service.Evaluate(identity, "192.0.2.2").Allowed, "another IP independent");
    Check(service.Evaluate(identity with { Version = "1.0.8" }, "192.0.2.1").Allowed, "another version independent");
    clock.Advance(TimeSpan.FromMinutes(1));
    Check(service.Evaluate(identity, "192.0.2.1").Allowed, "window expiry");
    var reload = new ClientVersionPolicyService(file, clock);
    Check(reload.GetPolicies().Single().UpgradeMessage == "请升级", "persist version rule");
    reload.Upsert(new(identity.Client, identity.Version, Blocked: true));
    Check(reload.Evaluate(identity, "192.0.2.1").StatusCode == 403, "version disable");
    reload.Upsert(new(identity.Client, identity.Version, Blocked: false));
    Check(reload.Evaluate(identity, "192.0.2.1").Allowed, "version restore");
    reload.Remove(identity.Client, identity.Version);
    Check(new ClientVersionPolicyService(file).GetPolicies().Count == 0, "remove persistent rule");
    Reject(() => service.Upsert(new("unknown", "1.0.7")), "unknown client rule rejected");
    Reject(() => service.Upsert(new(identity.Client, "1.0")), "invalid version rule rejected");
    Reject(() => service.Upsert(new(identity.Client, identity.Version, RateLimitPerMinute: 0)), "invalid limit");
    Reject(() => service.Upsert(new(identity.Client, identity.Version, UpgradeUrl: "javascript:alert(1)")), "unsafe upgrade URL");
    Reject(() => service.Upsert(new(identity.Client, identity.Version, UpgradeMessage: "bad\r\nheader")), "header injection");
    var saturate = new ClientVersionPolicyService(null, clock);
    saturate.Upsert(new(identity.Client, identity.Version, RateLimitPerMinute: 1));
    for (int i = 0; i < 4096; i++) Check(saturate.Evaluate(identity, $"192.0.{i / 256}.{i % 256}").Allowed, "bounded IP admit");
    Check(!saturate.Evaluate(identity, "203.0.113.1").Allowed, "bounded state rejects overflow");
    clock.Advance(TimeSpan.FromMinutes(2));
    Check(saturate.Evaluate(identity, "203.0.113.1").Allowed, "expired state recovers capacity");

    var endpointFile = Path.Combine(directory.FullName, "endpoint-policies.json");
    var endpoints = new EndpointPolicyService(endpointFile);
    endpoints.Save(new("/QUERY/", "get", false, 451, "服务暂不可用"));
    Check(endpoints.FindDisabled("/query", "GET")?.StatusCode == 451, "normalized endpoint policy");
    Check(endpoints.FindDisabled("/query", "POST") == null, "method isolated");
    Check(new EndpointPolicyService(endpointFile).FindDisabled("/query", "GET")?.Message == "服务暂不可用", "endpoint persistence");
    Reject(() => endpoints.Save(new("/login", "POST", false)), "cannot disable login");
    Reject(() => endpoints.Save(new("/api/endpoint-policies", "POST", false)), "cannot lock out recovery endpoint");
    Reject(() => endpoints.Save(new("/query", "GET", false, 204)), "message-less status rejected");
    endpoints.Save(new("/query", "GET", true));
    Check(endpoints.FindDisabled("/query", "GET") == null, "endpoint restored");

    endpoints.Save(new("/", "GET", false, 503, "<h1>维护中</h1><p>请稍后访问</p>"));
    Check(endpoints.FindDisabled("/", "GET")?.StatusCode == 503, "web access disabled root");
    Check(endpoints.FindDisabled("/index.html", "GET")?.StatusCode == 503, "web access disabled index.html");
    Check(new EndpointPolicyService(endpointFile).FindDisabled("/", "GET")?.Message.Contains("<h1>维护中</h1>") == true, "web access html persistence");
    endpoints.Save(new("/", "GET", true));
    Check(endpoints.FindDisabled("/", "GET") == null, "web access restored");

    foreach (bool persistent in new[] { false, true })
    {
        using var stats = new StatsCollector(persistent ? Path.Combine(directory.FullName, "stats.json") : null);
        Record(stats, "192.0.2.1", "AstralParty.Toys Mod/1.0.7 (HandViewerMod)", "GET", "/query", "{\"watchCode\":\"ABC\"}");
        Record(stats, "192.0.2.1", "AstralParty.Toys Mod/1.0.7 (HandViewerMod)", "POST", "/query/", "Body: {\"watchCode\":\"XYZ\"}", 403);
        Record(stats, "192.0.2.2", "AstralParty.Toys Mod/1.0.8 (HandViewerMod)", "GET", "/QUERY", "?id=ABC");
        Record(stats, "192.0.2.3", "Mozilla/5.0", "GET", "/query", "");
        Record(stats, "192.0.2.4", "Mozilla/5.0", "GET", "/health", "");
        await stats.FlushHistoryAsync();
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(stats.QueryActivity()));
        var root = doc.RootElement;
        Check(root.GetProperty("totalRequests").GetInt32() == 4, "query paths only");
        Check(root.GetProperty("uniqueIps").GetInt32() == 3, "active IP count");
        Check(root.GetProperty("uniqueWatchCodes").GetInt32() == 2, "distinct codes with legacy content");
        Check(root.GetProperty("versions").GetArrayLength() == 3, "separate versions/browser");
        Check(root.GetProperty("source").GetString() == (persistent ? "sqlite" : "memory"), "source disclosed");
        using var filtered = JsonDocument.Parse(JsonSerializer.Serialize(stats.QueryActivity(client: identity.Client, version: "1.0.7", page: 2, pageSize: 1)));
        Check(filtered.RootElement.GetProperty("total").GetInt32() == 2, "version filtering");
        Check(filtered.RootElement.GetProperty("rows").GetArrayLength() == 1, "activity paging");
        Check(filtered.RootElement.GetProperty("versions").GetArrayLength() == 3, "version summary unaffected by filters");
        Reject(() => stats.QueryActivity(minutes: 999), "unsupported window");
        Reject(() => stats.QueryActivity(page: 0), "invalid page");
        using var ipFiltered = JsonDocument.Parse(JsonSerializer.Serialize(stats.QueryActivity(ip: "192.0.2.2")));
        Check(ipFiltered.RootElement.GetProperty("totalRequests").GetInt32() == 1, "IP exact filter");
    }
    var blockedDirectory = Path.Combine(directory.FullName, "not-a-directory");
    File.WriteAllText(blockedDirectory, "test fixture");
    var unavailable = new ClientVersionPolicyService(Path.Combine(blockedDirectory, "rules.json"));
    try { unavailable.Upsert(new(identity.Client, identity.Version, Blocked: true)); throw new Exception("Expected persistence failure"); }
    catch (IOException) { }
    Check(unavailable.GetPolicies().Count == 0, "failed persistence does not activate rule");
    var oldFile = Path.Combine(directory.FullName, "older", "stats.json");
    Directory.CreateDirectory(Path.GetDirectoryName(oldFile)!);
    File.WriteAllText(oldFile, JsonSerializer.Serialize(new { Recent = new[] {
        new StatsCollector.Entry(DateTime.UtcNow.AddMinutes(-30), "192.0.2.1", "GET", "/query", 200, "AstralParty.Toys Mod/1.0.7 (HandViewerMod)", true, "{\"watchCode\":\"RECENT\"}"),
        new StatsCollector.Entry(DateTime.UtcNow.AddHours(-3), "192.0.2.2", "GET", "/query", 200, "AstralParty.Toys Mod/1.0.5 (HandViewerMod)", true, "{\"watchCode\":\"OLDER\"}") } }));
    using (var historical = new StatsCollector(oldFile))
    {
        using var oneHour = JsonDocument.Parse(JsonSerializer.Serialize(historical.QueryActivity()));
        using var sixHours = JsonDocument.Parse(JsonSerializer.Serialize(historical.QueryActivity(minutes: 360)));
        using var fifteen = JsonDocument.Parse(JsonSerializer.Serialize(historical.QueryActivity(minutes: 15)));
        Check(oneHour.RootElement.GetProperty("totalRequests").GetInt32() == 1, "one hour excludes old requests");
        Check(sixHours.RootElement.GetProperty("totalRequests").GetInt32() == 2, "six hour range");
        Check(fifteen.RootElement.GetProperty("totalRequests").GetInt32() == 0, "15 minute range empty");
    }
    Console.WriteLine("Client policy smoke passed: actual Mod UA, persisted disable/rate/upgrade rules, counter bounds, endpoint switches, recent activity and filtering.");
}
finally { SqliteConnection.ClearAllPools(); directory.Delete(true); }
static void Record(StatsCollector stats, string ip, string ua, string method, string path, string content, int status = 200)
{
    var context = new DefaultHttpContext(); context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
    context.Request.Headers.UserAgent = ua; context.Request.Method = method; context.Request.Path = path;
    stats.Record(context, status, content);
}
static void Check(bool value, string message) { if (!value) throw new Exception(message); }
static void Reject(Action action, string message) { try { action(); } catch (ArgumentException) { return; } throw new Exception(message); }
sealed class FakeClock : TimeProvider { DateTimeOffset now = DateTimeOffset.UtcNow; public override DateTimeOffset GetUtcNow() => now; public void Advance(TimeSpan amount) => now += amount; }
