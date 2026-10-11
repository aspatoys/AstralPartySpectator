using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using StandaloneSpectator;

var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "spectator-history-smoke-" + Guid.NewGuid().ToString("N")));
StatsCollector? stats = null, restarted = null;
try
{
    var file = Path.Combine(directory.FullName, "stats.json");
    var legacy = Enumerable.Range(0, 300).Select(i => new StatsCollector.Entry(
        DateTime.UtcNow.AddMinutes(i - 1000), i == 42 ? "192.168.1.42" : "192.168.1.5",
        "GET", i == 42 ? "/older-event" : "/ordinary", 200, "smoke-browser", false)).ToArray();
    File.WriteAllText(file, JsonSerializer.Serialize(new { Total = 300, Recent = legacy }));
    stats = new StatsCollector(file);
    for (var i = 0; i < 350; i++)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(i == 120 ? "10.1.2.3" : "10.1.2.4");
        context.Request.Path = i == 120 ? "/future-unique" : "/normal";
        context.Request.Method = "POST";
        context.Request.Headers.UserAgent = "synthetic-UA";
        stats.Record(context, i == 120 ? 404 : 200);
    }
    stats.Save();
    Check(stats.SearchRequests(), 650, 650);
    restarted = new StatsCollector(file);
    Check(restarted.SearchRequests(), 650, 650); // Migration never runs twice.
    Check(restarted.SearchRequests(ip: "192.168.1.42"), 1, 650);
    Check(restarted.SearchRequests(query: "older-event"), 1, 650);
    Check(restarted.SearchRequests(query: "局域网"), 650, 650);
    Check(restarted.SearchRequests(query: "外网"), 0, 650);
    Check(restarted.SearchRequests(query: "192.168.1.%"), 0, 650); // LIKE wildcard escaped.
    Check(restarted.SearchRequests(source: "lan", method: "POST", status: "404"), 1, 650);
    using var page = JsonDocument.Parse(JsonSerializer.Serialize(restarted.SearchRequests(sort: "time", page: 2, pageSize: 10)));
    Assert(page.RootElement.GetProperty("rows").GetArrayLength() == 10, "pagination");
    Console.WriteLine("History smoke passed: 650 durable requests, migration, restart, older search, filters and paging.");

    // Test in-memory mode when filePath is null (e.g. running in Docker without SPECTATOR_STATS_FILE)
    using var memStats = new StatsCollector(null);
    for (var i = 0; i < 116; i++)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(i == 50 ? "192.168.1.50" : "192.168.1.10");
        context.Request.Path = i == 50 ? "/lan-special" : "/query";
        context.Request.Method = "GET";
        context.Request.Headers.UserAgent = "AstralParty.Toys Mod/1.0.5 (HandViewerMod)";
        memStats.Record(context, 200, i == 50 ? "custom_body_content" : "spectate=1");
    }
    Check(memStats.SearchRequests(), 116, 116);
    Check(memStats.SearchRequests(source: "lan"), 116, 116);
    Check(memStats.SearchRequests(source: "external"), 0, 116);
    Check(memStats.SearchRequests(query: "lan-special"), 1, 116);
    Check(memStats.SearchRequests(query: "custom_body_content"), 1, 116);
    Check(memStats.SearchRequests(query: "HandViewerMod"), 116, 116);
    Check(memStats.SearchRequests(query: "局域网"), 116, 116);
    using var memPage = JsonDocument.Parse(JsonSerializer.Serialize(memStats.SearchRequests(sort: "time", page: 1, pageSize: 20)));
    Assert(memPage.RootElement.GetProperty("rows").GetArrayLength() == 20, "in-memory pagination");
    Console.WriteLine("In-memory fallback smoke passed: 116 LAN requests properly queryable and searchable without file.");

    // Test SecurityManager: WAF, blacklist, explicit whitelist and Mod rate limiting.
    var sec = new StandaloneSpectator.Services.SecurityManager(18743, 18744, rateLimitEnabled: true, rateLimitPerMinute: 2);
    Assert(sec.TryAdmitRateLimit("198.51.100.7", "HandViewerMod", out _, out _, out _), "mod admit 1");
    Assert(sec.TryAdmitRateLimit("198.51.100.7", "HandViewerMod", out _, out _, out _), "mod admit 2");
    Assert(!sec.TryAdmitRateLimit("198.51.100.7", "HandViewerMod", out _, out _, out _), "mod subject to rate limit");
    Assert(!sec.CheckMaliciousUa("AstralParty.Toys Mod/1.0.5 (HandViewerMod)", out _), "mod not blocked by UA");
    Assert(sec.CheckMaliciousUa("sqlmap/1.5.2#stable (http://sqlmap.org)", out _), "sqlmap blocked");
    Assert(sec.CheckWafAttack("id=1' or 1=1--", null, out var attack1, out _), "sqli detected");
    Assert(attack1 == "sql_injection", "sqli type");
    Assert(sec.CheckWafAttack(null, "{\"query\": \"../../etc/passwd\"}", out var attack2, out _), "traversal detected");
    Assert(attack2 == "path_traversal", "traversal type");
    Assert(!sec.CheckWafAttack("id=123456", null, out _, out _), "normal query not blocked by WAF");
    sec.AddBlacklist("1.2.3.4", "malicious_bot");
    Assert(!sec.CheckIpAccess("1.2.3.4", out _, out _), "blacklisted ip blocked");
    sec.RemoveBlacklist("1.2.3.4");
    Assert(sec.CheckIpAccess("1.2.3.4", out _, out _), "unblocked ip allowed");
    sec.AddWhitelist("5.6.7.8", "trusted server");
    Assert(sec.TryAdmitRateLimit("5.6.7.8", "curl/7.68.0", out _, out _, out _), "wl admit 1");
    Assert(sec.TryAdmitRateLimit("5.6.7.8", "curl/7.68.0", out _, out _, out _), "wl admit 2");
    Assert(sec.TryAdmitRateLimit("5.6.7.8", "curl/7.68.0", out _, out _, out _), "wl admit 3"); // exceeds 2/min, but whitelisted!
    Console.WriteLine("SecurityManager smoke passed: WAF injection, blacklist, explicit whitelist, UA scanner filtering and Mod rate limits.");
}
finally
{
    restarted?.Dispose();
    stats?.Dispose();
    SqliteConnection.ClearAllPools();
    // Delete the exact fresh unique test directory created above.
    directory.Delete(recursive: true);
}

static void Check(object result, long expected, long searchable)
{
    using var document = JsonDocument.Parse(JsonSerializer.Serialize(result));
    Assert(document.RootElement.GetProperty("total").GetInt64() == expected, $"filtered total {expected}");
    Assert(document.RootElement.GetProperty("searchableTotal").GetInt64() == searchable, $"searchable total {searchable}");
}
static void Assert(bool condition, string label)
{
    if (!condition) throw new Exception("History smoke failed: " + label);
}
