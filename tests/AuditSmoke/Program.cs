using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using StandaloneSpectator;

var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "audit-smoke-" + Guid.NewGuid().ToString("N")));
try
{
    var file = Path.Combine(directory.FullName, "stats.json");
    var now = DateTime.UtcNow;
    var oldHours = Enumerable.Range(1, 2000).ToDictionary(
        i => now.AddHours(-i).ToString("yyyy-MM-dd HH:00", CultureInfo.InvariantCulture), _ => 1L);
    oldHours["(other)"] = 50;
    var legacy = new[] { new StatsCollector.Entry(now.AddDays(-40), "127.0.0.1", "GET", "/expired", 200, "audit-test", false) };
    File.WriteAllText(file, JsonSerializer.Serialize(new { ByHour = oldHours, Recent = legacy }));
    using (var stats = new StatsCollector(file, auditOptions: new() { MaxRows = 5 }))
    {
        Assert(Total(stats.SearchRequests()) == 0, "retention must not resurrect expired memory entries");
        for (int i = 0; i < 10; i++) stats.Record(Context("/row-" + i), 200);
        Assert(await stats.FlushHistoryAsync(), "flush succeeds");
        Assert(Total(stats.SearchRequests()) == 5, "row cap");
        Assert(Total(stats.SearchRequests(query: "row-9")) == 1, "newest entry retained");
        Assert(Total(stats.SearchRequests(query: "row-0")) == 0, "oldest entry pruned");
        var snapshot = JsonSerializer.SerializeToElement(stats.Snapshot());
        var hours = snapshot.GetProperty("byHour").EnumerateArray().ToArray();
        Assert(hours.Length <= 72, "hour buckets bounded");
        Assert(hours.Any(x => x.GetProperty("key").GetString() == now.ToString("yyyy-MM-dd HH:00", CultureInfo.InvariantCulture)), "new hour counted after legacy 2000-key cap");
        Assert(!hours.Any(x => x.GetProperty("key").GetString() == "(other)"), "hour overflow removed");
        stats.Save();
    }
    using (var restarted = new StatsCollector(file, auditOptions: new() { MaxRows = 5 }))
        Assert(Total(restarted.SearchRequests()) == 5, "restart does not duplicate migrated recent tail");

    var invalidDirectory = Path.Combine(directory.FullName, "not-a-directory");
    File.WriteAllText(invalidDirectory, "test");
    using (var fallback = new StatsCollector(Path.Combine(invalidDirectory, "stats.json")))
    {
        fallback.Record(Context("/memory-fallback"), 200);
        Assert(Total(fallback.SearchRequests()) == 1, "initialization failure keeps recent memory searchable");
        var audit = JsonSerializer.SerializeToElement(fallback.Snapshot()).GetProperty("audit");
        Assert(audit.GetProperty("writeFailures").GetInt64() == 1 && audit.GetProperty("dropped").GetInt64() == 1, "initialization failure and lost admission observable");
    }

    var overflowFile = Path.Combine(directory.FullName, "overflow", "stats.json");
    using (var stats = new StatsCollector(overflowFile, auditOptions: new() { QueueCapacity = 1, BatchSize = 1 }))
    {
        // The bounded queue never blocks request recording even when admission exceeds writer throughput.
        for (int i = 0; i < 5000; i++) stats.Record(Context("/overflow"), 200);
        await stats.StopHistoryAsync();
        var audit = JsonSerializer.SerializeToElement(stats.Snapshot()).GetProperty("audit");
        Assert(audit.GetProperty("dropped").GetInt64() > 0, "overflow is observable");
        Assert(audit.GetProperty("pending").GetInt64() == 0, "shutdown drains queue");
        Assert(!await stats.FlushHistoryAsync(), "flush reports prior admission losses");
        Assert(Total(stats.SearchRequests()) > 0, "admitted records durable on shutdown");
    }

    var failureFile = Path.Combine(directory.FullName, "failure", "stats.json");
    using (var stats = new StatsCollector(failureFile))
    using (var blocker = new SqliteConnection($"Data Source={Path.Combine(directory.FullName, "failure", "stats.requests.sqlite")}"))
    {
        blocker.Open();
        using var transaction = blocker.BeginTransaction();
        stats.Record(Context("/locked"), 200);
        Assert(!await stats.FlushHistoryAsync(), "locked writer reports failed flush");
        var audit = JsonSerializer.SerializeToElement(stats.Snapshot()).GetProperty("audit");
        Assert(audit.GetProperty("writeFailures").GetInt64() > 0, "write failure observable");
        Assert(audit.GetProperty("failedEntries").GetInt64() == 1, "failed batch counted");
        transaction.Rollback();
        stats.Record(Context("/recovered"), 200);
        await stats.FlushHistoryAsync();
        Assert(Total(stats.SearchRequests(query: "recovered")) == 1, "worker survives storage failure");
    }

    var shutdownFile = Path.Combine(directory.FullName, "shutdown", "stats.json");
    using (var stats = new StatsCollector(shutdownFile, auditOptions: new() { FlushTimeout = TimeSpan.FromMilliseconds(100) }))
    using (var blocker = new SqliteConnection($"Data Source={Path.Combine(directory.FullName, "shutdown", "stats.requests.sqlite")}"))
    {
        blocker.Open();
        using var transaction = blocker.BeginTransaction();
        stats.Record(Context("/shutdown-locked"), 200);
        var elapsed = Stopwatch.StartNew();
        await stats.StopHistoryAsync();
        Assert(elapsed.Elapsed < TimeSpan.FromSeconds(2), "shutdown wait bounded");
        Assert(JsonSerializer.SerializeToElement(stats.Snapshot()).GetProperty("audit").GetProperty("flushTimeouts").GetInt64() == 1, "shutdown timeout observable");
        transaction.Rollback();
        // Let the connection-owning worker finish after the caller's bounded shutdown wait.
        await stats.FlushHistoryAsync();
    }
    Console.WriteLine("Audit smoke passed: retention, row cap, rolling hours, restart, overflow, storage failure recovery and bounded shutdown.");
}
finally
{
    SqliteConnection.ClearAllPools();
    // Delete only the freshly created, uniquely named test directory.
    directory.Delete(recursive: true);
}

static long Total(object result) => JsonSerializer.SerializeToElement(result).GetProperty("total").GetInt64();
static void Assert(bool condition, string message) { if (!condition) throw new Exception("Audit smoke failed: " + message); }
static DefaultHttpContext Context(string path)
{
    var context = new DefaultHttpContext();
    context.Connection.RemoteIpAddress = IPAddress.Loopback;
    context.Request.Method = "GET";
    context.Request.Path = path;
    context.Request.Headers.UserAgent = "audit-test";
    return context;
}
