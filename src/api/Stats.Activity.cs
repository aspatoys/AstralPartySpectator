using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StandaloneSpectator.Services;

namespace StandaloneSpectator;

public sealed partial class StatsCollector
{
    sealed record ActivityRow(DateTime Time, string Ip, string Client, string Version, string? WatchCode, int Status, string Method);
    public object QueryActivity(int minutes = 60, string client = "", string version = "", string ip = "", int page = 1, int pageSize = 20)
    {
        if (minutes is not (15 or 60 or 360 or 1440) || page < 1 || pageSize is < 1 or > 100 ||
            client.Length > 40 || version.Length > 24 || ip.Length > 64) throw new ArgumentException("Invalid activity filters.");
        var to = DateTime.UtcNow;
        var from = to.AddMinutes(-minutes);
        var entries = new List<Entry>();
        string source = "memory";
        bool truncated = false;
        if (historyPath != null)
        {
            try
            {
                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = historyPath, Mode = SqliteOpenMode.ReadOnly, DefaultTimeout = 2 }.ToString());
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT time,ip,method,path,status,userAgent,external,content FROM requests WHERE time >= $from AND time <= $to AND lower(rtrim(path,'/')) = '/query' AND method IN ('GET','POST') ORDER BY time DESC,id DESC LIMIT 50001";
                command.Parameters.AddWithValue("$from", from.ToString("O"));
                command.Parameters.AddWithValue("$to", to.ToString("O"));
                using var reader = command.ExecuteReader();
                while (reader.Read()) entries.Add(new(DateTime.Parse(reader.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt32(4), reader.GetString(5), reader.GetInt64(6) != 0, reader.GetString(7)));
                source = "sqlite";
                if (entries.Count > 50000) { truncated = true; entries.RemoveAt(50000); }
            }
            catch (SqliteException) { entries.Clear(); }
        }
        if (source == "memory")
        {
            lock (gate) entries = recent.Where(e => e.Utc >= from && e.Utc <= to && e.Path.TrimEnd('/').Equals("/query", StringComparison.OrdinalIgnoreCase) && e.Method is "GET" or "POST")
                .OrderByDescending(e => e.Utc).ToList();
        }
        var rows = entries.Select(e =>
        {
            var identity = ModClientIdentity.Parse(e.UserAgent);
            return new ActivityRow(e.Utc, e.Ip, identity.Client, identity.Version, ActivityWatchCode(e.Content), e.Status, e.Method);
        }).ToArray();
        var versionGroups = rows.GroupBy(r => (r.Client, r.Version)).OrderByDescending(g => g.Count()).ToArray();
        var filtered = rows.Where(r => (client.Length == 0 || r.Client == client) && (version.Length == 0 || r.Version == version) && (ip.Length == 0 || r.Ip == ip)).ToArray();
        var ips = filtered.GroupBy(r => r.Ip).OrderByDescending(g => g.Max(r => r.Time)).ToArray();
        bool capped = truncated || versionGroups.Length > 500 || ips.Length > 100 || ips.Any(g => g.Where(r => r.WatchCode != null).Select(r => r.WatchCode).Distinct().Count() > 30);
        return new
        {
            minutes, fromUtc = from, toUtc = to, source, truncated = capped,
            limitation = (source == "memory" ? "当前仅统计内存保留的最近 300 条请求，不能代表完整时间范围。" : "统计来自保留期内的审计记录，后台写入有短暂延迟；丢弃或写入失败的记录不计入。") +
                " 查询次数包括失败请求；未捕获的观战码显示为空。" + (capped ? "结果已限量：最近 50000 条、500 个版本、100 个 IP，每 IP 展示 30 个观战码。" : ""),
            totalRequests = filtered.Length, uniqueIps = ips.Length,
            uniqueWatchCodes = filtered.Where(r => r.WatchCode != null).Select(r => r.WatchCode).Distinct().Count(),
            versions = versionGroups.Take(500).Select(g => new { client = g.Key.Client, version = g.Key.Version, requests = g.Count(), uniqueIps = g.Select(r => r.Ip).Distinct().Count(), uniqueWatchCodes = g.Where(r => r.WatchCode != null).Select(r => r.WatchCode).Distinct().Count(), lastSeenUtc = g.Max(r => r.Time) }),
            ips = ips.Take(100).Select(g => new { ip = g.Key, requests = g.Count(), uniqueWatchCodes = g.Where(r => r.WatchCode != null).Select(r => r.WatchCode).Distinct().Count(), lastSeenUtc = g.Max(r => r.Time),
                versions = g.Select(r => new { client = r.Client, version = r.Version }).Distinct(),
                watchCodes = g.Where(r => r.WatchCode != null).GroupBy(r => r.WatchCode).OrderByDescending(c => c.Max(r => r.Time)).Take(30).Select(c => new { watchCode = c.Key, requests = c.Count(), lastSeenUtc = c.Max(r => r.Time) }) }),
            rows = filtered.Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue)).Take(pageSize).Select(r => new { time = r.Time, ip = r.Ip, client = r.Client, version = r.Version, watchCode = r.WatchCode, status = r.Status, method = r.Method }),
            total = filtered.Length, page, pageSize
        };
    }
    static string? ActivityWatchCode(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        try
        {
            string json = content.StartsWith("Body: ", StringComparison.Ordinal) ? content[6..] : content;
            if (json.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
                if (doc.RootElement.TryGetProperty("watchCode", out var code) && code.ValueKind == JsonValueKind.String) return ValidCode(code.GetString());
            }
            if (content.StartsWith('?'))
            {
                var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(content.Split(" | Body:")[0]);
                if (query.TryGetValue("id", out var code)) return ValidCode(code.ToString());
            }
        }
        catch (JsonException) { }
        return null;
    }
    static string? ValidCode(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && !value.Any(char.IsControl) ? value : null;
}
