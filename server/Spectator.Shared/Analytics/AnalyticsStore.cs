using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spectator.Shared.Storage;

namespace Spectator.Shared.Analytics;

/// <summary>
/// SQLite WAL analytics store. Public API enqueues entries to a bounded channel flushed in batches;
/// Admin API queries aggregated metrics, trends, probes, and paginated audit logs.
/// </summary>
public sealed class AnalyticsStore
{
    private readonly string dbPath;
    private readonly AnalyticsOptions options;
    private readonly Channel<AnalyticsEntry>? queue;
    private readonly bool writerEnabled;

    private int pendingCount;
    private long droppedCount;
    private long writeFailures;

    public AnalyticsStore(IOptions<SpectatorOptions> spectatorOptions, IOptions<AnalyticsOptions> analyticsOptions, bool collectRequests)
        : this(spectatorOptions.Value.AnalyticsDbPath, analyticsOptions.Value, collectRequests)
    {
    }

    public AnalyticsStore(string dbPath, AnalyticsOptions options, bool collectRequests)
    {
        this.dbPath = Path.GetFullPath(dbPath);
        this.options = options;
        writerEnabled = collectRequests;
        InitializeSchema();

        if (collectRequests)
        {
            var cap = Math.Clamp(options.QueueCapacity, 256, 32768);
            queue = Channel.CreateBounded<AnalyticsEntry>(new BoundedChannelOptions(cap)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropWrite,
            });
        }
    }

    internal ChannelReader<AnalyticsEntry>? QueueReader => queue?.Reader;

    public void Record(AnalyticsEntry entry)
    {
        if (queue is null) return;
        if (queue.Writer.TryWrite(entry))
        {
            Interlocked.Increment(ref pendingCount);
        }
        else
        {
            Interlocked.Increment(ref droppedCount);
        }
    }

    public void FlushBatch(IReadOnlyList<AnalyticsEntry> batch)
    {
        if (batch.Count == 0) return;
        try
        {
            using var conn = SqliteHelper.Open(dbPath);
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO request_logs
                    (ts_utc, client_ip, remote_ip, method, path, status_code, duration_ms,
                     kind, result_category, watch_code, client_name, client_version, user_agent, server_error_code)
                VALUES
                    ($ts, $cip, $rip, $method, $path, $status, $dur,
                     $kind, $res, $wc, $cname, $cver, $ua, $serr);
                """;
            var pTs = cmd.Parameters.Add("$ts", SqliteType.Text);
            var pCip = cmd.Parameters.Add("$cip", SqliteType.Text);
            var pRip = cmd.Parameters.Add("$rip", SqliteType.Text);
            var pMethod = cmd.Parameters.Add("$method", SqliteType.Text);
            var pPath = cmd.Parameters.Add("$path", SqliteType.Text);
            var pStatus = cmd.Parameters.Add("$status", SqliteType.Integer);
            var pDur = cmd.Parameters.Add("$dur", SqliteType.Integer);
            var pKind = cmd.Parameters.Add("$kind", SqliteType.Text);
            var pRes = cmd.Parameters.Add("$res", SqliteType.Text);
            var pWc = cmd.Parameters.Add("$wc", SqliteType.Text);
            var pCname = cmd.Parameters.Add("$cname", SqliteType.Text);
            var pCver = cmd.Parameters.Add("$cver", SqliteType.Text);
            var pUa = cmd.Parameters.Add("$ua", SqliteType.Text);
            var pSerr = cmd.Parameters.Add("$serr", SqliteType.Integer);

            foreach (var e in batch)
            {
                pTs.Value = e.TimestampUtc.ToString("O");
                pCip.Value = e.ClientIp;
                pRip.Value = e.RemoteIp;
                pMethod.Value = e.Method;
                pPath.Value = e.Path;
                pStatus.Value = e.StatusCode;
                pDur.Value = e.DurationMs;
                pKind.Value = e.Kind;
                pRes.Value = e.ResultCategory;
                pWc.Value = (object?)e.WatchCode ?? DBNull.Value;
                pCname.Value = e.ClientName;
                pCver.Value = e.ClientVersion;
                pUa.Value = e.UserAgent;
                pSerr.Value = (object?)e.ServerErrorCode ?? DBNull.Value;
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
        catch
        {
            Interlocked.Increment(ref writeFailures);
        }
        finally
        {
            Interlocked.Add(ref pendingCount, -batch.Count);
        }
    }

    public void PruneOldRows()
    {
        if (options.RetentionDays <= 0) return;
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-options.RetentionDays).ToString("O");
            using var conn = SqliteHelper.Open(dbPath);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM request_logs WHERE ts_utc < $cutoff;";
            cmd.Parameters.AddWithValue("$cutoff", cutoff);
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // ignore background cleanup error
        }
    }

    public AnalyticsHealthDto GetHealth()
    {
        long totalRows = 0;
        long dbBytes = 0;
        try
        {
            if (File.Exists(dbPath)) dbBytes = new FileInfo(dbPath).Length;
            using var conn = SqliteHelper.Open(dbPath);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(1) FROM request_logs;";
            totalRows = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        catch { /* ignore */ }

        return new AnalyticsHealthDto(
            WriterEnabled: writerEnabled,
            QueueCapacity: Math.Clamp(options.QueueCapacity, 256, 32768),
            QueuePending: Math.Max(0, Volatile.Read(ref pendingCount)),
            DroppedCount: Volatile.Read(ref droppedCount),
            WriteFailures: Volatile.Read(ref writeFailures),
            RetentionDays: options.RetentionDays,
            TotalStoredRows: totalRows,
            DatabaseBytes: dbBytes);
    }

    public AnalyticsOverviewDto GetOverview(string range)
    {
        var now = DateTime.UtcNow;
        var (normRange, fromUtc, granularity) = range.ToLowerInvariant() switch
        {
            "15m" => ("15m", now.AddMinutes(-15), "minute"),
            "1h" => ("1h", now.AddHours(-1), "minute"),
            "6h" => ("6h", now.AddHours(-6), "hour"),
            "24h" => ("24h", now.AddHours(-24), "hour"),
            "7d" => ("7d", now.AddDays(-7), "day"),
            "30d" => ("30d", now.AddDays(-30), "day"),
            _ => ("24h", now.AddHours(-24), "hour"),
        };

        var fromStr = fromUtc.ToString("O");
        using var conn = SqliteHelper.Open(dbPath);

        // 1. KPI summary (excluding static assets from business KPIs)
        long totalRequests = 0, totalQueries = 0, successQueries = 0, cacheHits = 0;
        long errorRequests = 0, blockedRequests = 0, rateLimitedRequests = 0;
        long uniqueIps = 0, uniqueWatchCodes = 0;
        double avgQueryMs = 0;

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT
                    COUNT(1),
                    SUM(CASE WHEN kind = 'query' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN kind = 'query' AND status_code >= 200 AND status_code < 300 THEN 1 ELSE 0 END),
                    SUM(CASE WHEN kind = 'query' AND result_category = 'cache_hit' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN status_code >= 400 THEN 1 ELSE 0 END),
                    SUM(CASE WHEN result_category = 'blocked' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN status_code = 429 THEN 1 ELSE 0 END),
                    COUNT(DISTINCT client_ip),
                    COUNT(DISTINCT CASE WHEN watch_code IS NOT NULL AND watch_code <> '' THEN watch_code END),
                    AVG(CASE WHEN kind = 'query' AND status_code >= 200 AND status_code < 300 THEN duration_ms END)
                FROM request_logs
                WHERE ts_utc >= $from AND kind <> 'asset';
                """;
            cmd.Parameters.AddWithValue("$from", fromStr);
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                totalRequests = ReadLong(r, 0);
                totalQueries = ReadLong(r, 1);
                successQueries = ReadLong(r, 2);
                cacheHits = ReadLong(r, 3);
                errorRequests = ReadLong(r, 4);
                blockedRequests = ReadLong(r, 5);
                rateLimitedRequests = ReadLong(r, 6);
                uniqueIps = ReadLong(r, 7);
                uniqueWatchCodes = ReadLong(r, 8);
                avgQueryMs = r.IsDBNull(9) ? 0 : Math.Round(r.GetDouble(9), 1);
            }
        }

        // Percentiles (P50 / P95) for successful queries (capped sample for speed)
        int p50 = 0, p95 = 0;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT duration_ms FROM request_logs
                WHERE ts_utc >= $from AND kind = 'query' AND status_code >= 200 AND status_code < 300
                ORDER BY duration_ms ASC
                LIMIT 20000;
                """;
            cmd.Parameters.AddWithValue("$from", fromStr);
            var samples = new List<int>();
            using var r = cmd.ExecuteReader();
            while (r.Read()) samples.Add(r.GetInt32(0));
            if (samples.Count > 0)
            {
                p50 = samples[(int)Math.Floor((samples.Count - 1) * 0.50)];
                p95 = samples[(int)Math.Floor((samples.Count - 1) * 0.95)];
            }
        }

        var kpi = new AnalyticsKpiSummary(
            TotalRequests: totalRequests,
            TotalQueries: totalQueries,
            SuccessQueries: successQueries,
            CacheHits: cacheHits,
            ErrorRequests: errorRequests,
            BlockedRequests: blockedRequests,
            RateLimitedRequests: rateLimitedRequests,
            UniqueIps: uniqueIps,
            UniqueWatchCodes: uniqueWatchCodes,
            SuccessRate: totalQueries == 0 ? 100.0 : Math.Round(successQueries * 100.0 / totalQueries, 1),
            CacheHitRate: successQueries == 0 ? 0.0 : Math.Round(cacheHits * 100.0 / successQueries, 1),
            AvgQueryMs: avgQueryMs,
            P50QueryMs: p50,
            P95QueryMs: p95);

        // 2. Time-series buckets
        var bucketExpr = granularity switch
        {
            "minute" => "substr(ts_utc, 1, 16)",
            "hour" => "substr(ts_utc, 1, 13) || ':00'",
            _ => "substr(ts_utc, 1, 10)",
        };
        var series = new List<TimeBucketPoint>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT
                    {bucketExpr} AS b,
                    COUNT(1),
                    SUM(CASE WHEN kind = 'query' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN kind = 'query' AND status_code >= 200 AND status_code < 300 THEN 1 ELSE 0 END),
                    SUM(CASE WHEN kind = 'query' AND result_category = 'cache_hit' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN status_code >= 400 THEN 1 ELSE 0 END),
                    COALESCE(AVG(CASE WHEN kind = 'query' THEN duration_ms END), 0)
                FROM request_logs
                WHERE ts_utc >= $from AND kind <> 'asset'
                GROUP BY b
                ORDER BY b ASC;
                """;
            cmd.Parameters.AddWithValue("$from", fromStr);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                series.Add(new TimeBucketPoint(
                    Bucket: r.GetString(0),
                    Requests: ReadLong(r, 1),
                    Queries: ReadLong(r, 2),
                    SuccessQueries: ReadLong(r, 3),
                    CacheHits: ReadLong(r, 4),
                    Errors: ReadLong(r, 5),
                    AvgDurationMs: Math.Round(r.GetDouble(6), 1)));
            }
        }

        // 3. Status code distribution
        var statuses = new List<LabelCountItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT CAST(status_code AS TEXT), COUNT(1)
                FROM request_logs
                WHERE ts_utc >= $from AND kind <> 'asset'
                GROUP BY status_code
                ORDER BY COUNT(1) DESC
                LIMIT 12;
                """;
            cmd.Parameters.AddWithValue("$from", fromStr);
            using var r = cmd.ExecuteReader();
            while (r.Read()) statuses.Add(new LabelCountItem(r.GetString(0), r.GetInt64(1)));
        }

        // 4. Query result category breakdown
        var categories = new List<LabelCountItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT result_category, COUNT(1)
                FROM request_logs
                WHERE ts_utc >= $from AND kind = 'query'
                GROUP BY result_category
                ORDER BY COUNT(1) DESC
                LIMIT 12;
                """;
            cmd.Parameters.AddWithValue("$from", fromStr);
            using var r = cmd.ExecuteReader();
            while (r.Read()) categories.Add(new LabelCountItem(r.GetString(0), r.GetInt64(1)));
        }

        // 5. Client versions
        var clientVersions = new List<ClientVersionStatsItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT client_name, client_version,
                       COUNT(1),
                       SUM(CASE WHEN kind = 'query' THEN 1 ELSE 0 END),
                       COUNT(DISTINCT client_ip),
                       MAX(ts_utc)
                FROM request_logs
                WHERE ts_utc >= $from AND kind <> 'asset'
                GROUP BY client_name, client_version
                ORDER BY COUNT(1) DESC
                LIMIT 30;
                """;
            cmd.Parameters.AddWithValue("$from", fromStr);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                clientVersions.Add(new ClientVersionStatsItem(
                    Client: r.GetString(0),
                    Version: r.GetString(1),
                    Requests: ReadLong(r, 2),
                    Queries: ReadLong(r, 3),
                    UniqueIps: ReadLong(r, 4),
                    LastSeenUtc: ParseUtc(r.GetString(5))));
            }
        }

        // 6. Top IPs
        var topIps = new List<TopIpItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT client_ip,
                       COUNT(1),
                       SUM(CASE WHEN kind = 'query' THEN 1 ELSE 0 END),
                       SUM(CASE WHEN status_code >= 400 THEN 1 ELSE 0 END),
                       COUNT(DISTINCT CASE WHEN watch_code IS NOT NULL AND watch_code <> '' THEN watch_code END),
                       MAX(client_name || '/' || client_version),
                       MAX(ts_utc)
                FROM request_logs
                WHERE ts_utc >= $from AND kind <> 'asset'
                GROUP BY client_ip
                ORDER BY COUNT(1) DESC
                LIMIT 20;
                """;
            cmd.Parameters.AddWithValue("$from", fromStr);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                topIps.Add(new TopIpItem(
                    Ip: r.GetString(0),
                    Requests: ReadLong(r, 1),
                    Queries: ReadLong(r, 2),
                    Errors: ReadLong(r, 3),
                    UniqueWatchCodes: ReadLong(r, 4),
                    LatestClient: r.GetString(5),
                    LastSeenUtc: ParseUtc(r.GetString(6))));
            }
        }

        // 7. Top Watch Codes
        var topWatchCodes = new List<TopWatchCodeItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT watch_code,
                       COUNT(1),
                       SUM(CASE WHEN result_category = 'cache_hit' THEN 1 ELSE 0 END),
                       COUNT(DISTINCT client_ip),
                       MAX(ts_utc)
                FROM request_logs
                WHERE ts_utc >= $from AND kind = 'query' AND watch_code IS NOT NULL AND watch_code <> ''
                GROUP BY watch_code
                ORDER BY COUNT(1) DESC
                LIMIT 20;
                """;
            cmd.Parameters.AddWithValue("$from", fromStr);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                topWatchCodes.Add(new TopWatchCodeItem(
                    WatchCode: r.GetString(0),
                    Queries: ReadLong(r, 1),
                    CacheHits: ReadLong(r, 2),
                    UniqueIps: ReadLong(r, 3),
                    LastSeenUtc: ParseUtc(r.GetString(4))));
            }
        }

        // 8. Error / Scanner Probes (4xx/5xx by path and IP)
        var probePaths = new List<ErrorProbeItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT path, COUNT(1), MAX(status_code), MAX(ts_utc)
                FROM request_logs
                WHERE ts_utc >= $from AND status_code >= 400 AND kind <> 'asset'
                GROUP BY path
                ORDER BY COUNT(1) DESC
                LIMIT 15;
                """;
            cmd.Parameters.AddWithValue("$from", fromStr);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                probePaths.Add(new ErrorProbeItem(r.GetString(0), r.GetInt64(1), r.GetInt32(2), ParseUtc(r.GetString(3))));
            }
        }

        var probeIps = new List<ErrorProbeItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT client_ip, COUNT(1), MAX(status_code), MAX(ts_utc)
                FROM request_logs
                WHERE ts_utc >= $from AND status_code >= 400 AND kind <> 'asset'
                GROUP BY client_ip
                ORDER BY COUNT(1) DESC
                LIMIT 15;
                """;
            cmd.Parameters.AddWithValue("$from", fromStr);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                probeIps.Add(new ErrorProbeItem(r.GetString(0), r.GetInt64(1), r.GetInt32(2), ParseUtc(r.GetString(3))));
            }
        }

        return new AnalyticsOverviewDto(
            Range: normRange,
            Granularity: granularity,
            FromUtc: fromUtc,
            ToUtc: now,
            Kpi: kpi,
            Series: series,
            StatusDistribution: statuses,
            ResultCategories: categories,
            ClientVersions: clientVersions,
            TopIps: topIps,
            TopWatchCodes: topWatchCodes,
            ProbePaths: probePaths,
            ProbeIps: probeIps,
            Health: GetHealth());
    }

    public AnalyticsRequestPage QueryRequests(AnalyticsFilter filter, int page, int pageSize)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var offset = (page - 1) * pageSize;

        using var conn = SqliteHelper.Open(dbPath);
        var (whereSql, parameters) = BuildWhereClause(filter);

        long total;
        using (var countCmd = conn.CreateCommand())
        {
            countCmd.CommandText = $"SELECT COUNT(1) FROM request_logs {whereSql};";
            AddParameters(countCmd, parameters);
            total = Convert.ToInt64(countCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        var items = new List<AnalyticsRequestItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT id, ts_utc, client_ip, remote_ip, method, path, status_code, duration_ms,
                       kind, result_category, watch_code, client_name, client_version, user_agent, server_error_code
                FROM request_logs
                {whereSql}
                ORDER BY id DESC
                LIMIT $limit OFFSET $offset;
                """;
            AddParameters(cmd, parameters);
            cmd.Parameters.AddWithValue("$limit", pageSize);
            cmd.Parameters.AddWithValue("$offset", offset);

            using var r = cmd.ExecuteReader();
            while (r.Read()) items.Add(ReadItem(r));
        }

        return new AnalyticsRequestPage(items, total, page, pageSize);
    }

    public AnalyticsRequestItem? GetRequestById(long id)
    {
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, ts_utc, client_ip, remote_ip, method, path, status_code, duration_ms,
                   kind, result_category, watch_code, client_name, client_version, user_agent, server_error_code
            FROM request_logs WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadItem(r) : null;
    }

    public string ExportCsv(AnalyticsFilter filter, int maxRows = 10000)
    {
        using var conn = SqliteHelper.Open(dbPath);
        var (whereSql, parameters) = BuildWhereClause(filter);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT id, ts_utc, client_ip, remote_ip, method, path, status_code, duration_ms,
                   kind, result_category, watch_code, client_name, client_version, user_agent, server_error_code
            FROM request_logs
            {whereSql}
            ORDER BY id DESC
            LIMIT $limit;
            """;
        AddParameters(cmd, parameters);
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(maxRows, 1, 20000));

        var sb = new StringBuilder();
        sb.AppendLine("id,timestamp_utc,client_ip,remote_ip,method,path,status_code,duration_ms,kind,result_category,watch_code,client_name,client_version,server_error_code,user_agent");
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var item = ReadItem(r);
            sb.Append(item.Id).Append(',')
              .Append(Csv(item.TimestampUtc.ToString("O"))).Append(',')
              .Append(Csv(item.ClientIp)).Append(',')
              .Append(Csv(item.RemoteIp)).Append(',')
              .Append(Csv(item.Method)).Append(',')
              .Append(Csv(item.Path)).Append(',')
              .Append(item.StatusCode).Append(',')
              .Append(item.DurationMs).Append(',')
              .Append(Csv(item.Kind)).Append(',')
              .Append(Csv(item.ResultCategory)).Append(',')
              .Append(Csv(item.WatchCode ?? "")).Append(',')
              .Append(Csv(item.ClientName)).Append(',')
              .Append(Csv(item.ClientVersion)).Append(',')
              .Append(item.ServerErrorCode?.ToString(CultureInfo.InvariantCulture) ?? "").Append(',')
              .Append(Csv(item.UserAgent)).AppendLine();
        }
        return sb.ToString();
    }

    private void InitializeSchema()
    {
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS request_logs (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                ts_utc TEXT NOT NULL,
                client_ip TEXT NOT NULL,
                remote_ip TEXT NOT NULL,
                method TEXT NOT NULL,
                path TEXT NOT NULL,
                status_code INTEGER NOT NULL,
                duration_ms INTEGER NOT NULL,
                kind TEXT NOT NULL,
                result_category TEXT NOT NULL,
                watch_code TEXT NULL,
                client_name TEXT NOT NULL,
                client_version TEXT NOT NULL,
                user_agent TEXT NOT NULL,
                server_error_code INTEGER NULL
            );

            CREATE INDEX IF NOT EXISTS idx_logs_ts ON request_logs(ts_utc);
            CREATE INDEX IF NOT EXISTS idx_logs_kind_ts ON request_logs(kind, ts_utc);
            CREATE INDEX IF NOT EXISTS idx_logs_ip_ts ON request_logs(client_ip, ts_utc);
            CREATE INDEX IF NOT EXISTS idx_logs_wc_ts ON request_logs(watch_code, ts_utc);
            CREATE INDEX IF NOT EXISTS idx_logs_status_ts ON request_logs(status_code, ts_utc);
            """;
        cmd.ExecuteNonQuery();
    }

    private static (string WhereSql, List<(string Name, object Value)> Parameters) BuildWhereClause(AnalyticsFilter f)
    {
        var clauses = new List<string>();
        var p = new List<(string, object)>();

        if (f.FromUtc.HasValue)
        {
            clauses.Add("ts_utc >= $from");
            p.Add(("$from", f.FromUtc.Value.ToUniversalTime().ToString("O")));
        }
        if (f.ToUtc.HasValue)
        {
            clauses.Add("ts_utc <= $to");
            p.Add(("$to", f.ToUtc.Value.ToUniversalTime().ToString("O")));
        }
        if (!string.IsNullOrWhiteSpace(f.Kind))
        {
            var kinds = f.Kind.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (kinds.Length == 1)
            {
                clauses.Add("kind = $kind0");
                p.Add(("$kind0", kinds[0]));
            }
            else if (kinds.Length > 1)
            {
                var names = new List<string>();
                for (int i = 0; i < kinds.Length; i++)
                {
                    var name = $"$kind{i}";
                    names.Add(name);
                    p.Add((name, kinds[i]));
                }
                clauses.Add($"kind IN ({string.Join(',', names)})");
            }
        }
        if (!string.IsNullOrWhiteSpace(f.ExcludeKind))
        {
            var kinds = f.ExcludeKind.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var names = new List<string>();
            for (int i = 0; i < kinds.Length; i++)
            {
                var name = $"$exkind{i}";
                names.Add(name);
                p.Add((name, kinds[i]));
            }
            if (names.Count > 0) clauses.Add($"kind NOT IN ({string.Join(',', names)})");
        }
        if (!string.IsNullOrWhiteSpace(f.ResultCategory))
        {
            clauses.Add("result_category = $rescat");
            p.Add(("$rescat", f.ResultCategory.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(f.Status))
        {
            var s = f.Status.Trim().ToLowerInvariant();
            if (s == "error") clauses.Add("status_code >= 400");
            else if (s == "2xx") clauses.Add("status_code >= 200 AND status_code < 300");
            else if (s == "4xx") clauses.Add("status_code >= 400 AND status_code < 500");
            else if (s == "5xx") clauses.Add("status_code >= 500");
            else if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var exact))
            {
                clauses.Add("status_code = $status");
                p.Add(("$status", exact));
            }
        }
        if (!string.IsNullOrWhiteSpace(f.Ip))
        {
            clauses.Add("client_ip = $ip");
            p.Add(("$ip", f.Ip.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(f.WatchCode))
        {
            clauses.Add("watch_code = $wc");
            p.Add(("$wc", f.WatchCode.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(f.Client))
        {
            clauses.Add("client_name = $client COLLATE NOCASE");
            p.Add(("$client", f.Client.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(f.Version))
        {
            clauses.Add("client_version = $version");
            p.Add(("$version", f.Version.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(f.PathContains))
        {
            clauses.Add("path LIKE $pathLike");
            p.Add(("$pathLike", $"%{f.PathContains.Trim()}%"));
        }
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var like = $"%{f.Search.Trim()}%";
            clauses.Add("(client_ip LIKE $q OR path LIKE $q OR watch_code LIKE $q OR user_agent LIKE $q OR result_category LIKE $q)");
            p.Add(("$q", like));
        }

        return (clauses.Count == 0 ? "" : "WHERE " + string.Join(" AND ", clauses), p);
    }

    private static void AddParameters(SqliteCommand cmd, List<(string Name, object Value)> parameters)
    {
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
    }

    private static AnalyticsRequestItem ReadItem(SqliteDataReader r) => new(
        Id: r.GetInt64(0),
        TimestampUtc: ParseUtc(r.GetString(1)),
        ClientIp: r.GetString(2),
        RemoteIp: r.GetString(3),
        Method: r.GetString(4),
        Path: r.GetString(5),
        StatusCode: r.GetInt32(6),
        DurationMs: r.GetInt32(7),
        Kind: r.GetString(8),
        ResultCategory: r.GetString(9),
        WatchCode: r.IsDBNull(10) ? null : r.GetString(10),
        ClientName: r.GetString(11),
        ClientVersion: r.GetString(12),
        UserAgent: r.GetString(13),
        ServerErrorCode: r.IsDBNull(14) ? null : r.GetInt32(14));

    private static long ReadLong(SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : r.GetInt64(i);
    private static DateTime ParseUtc(string value) =>
        DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();

    private static string Csv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }
}

public sealed class AnalyticsWriterService(AnalyticsStore store, ILogger<AnalyticsWriterService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var reader = store.QueueReader;
        if (reader is null) return;

        var batch = new List<AnalyticsEntry>(128);
        var lastPrune = DateTime.UtcNow;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false)) break;
                while (batch.Count < 128 && reader.TryRead(out var entry))
                {
                    batch.Add(entry);
                }
                if (batch.Count > 0)
                {
                    store.FlushBatch(batch);
                    batch.Clear();
                }

                if (DateTime.UtcNow - lastPrune > TimeSpan.FromHours(1))
                {
                    store.PruneOldRows();
                    lastPrune = DateTime.UtcNow;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Analytics batch write failed.");
                await Task.Delay(1000, stoppingToken).ConfigureAwait(false);
            }
        }

        // Drain remaining items on shutdown
        while (reader.TryRead(out var entry))
        {
            batch.Add(entry);
            if (batch.Count >= 256)
            {
                store.FlushBatch(batch);
                batch.Clear();
            }
        }
        if (batch.Count > 0)
        {
            store.FlushBatch(batch);
        }
    }
}
