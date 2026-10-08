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
    Assert(page.RootElement.GetProperty("historyStartsUtc").ValueKind == JsonValueKind.String, "history start");
    Console.WriteLine("History smoke passed: 650 durable requests, migration, restart, older search, filters and paging.");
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
