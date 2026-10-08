using Microsoft.Data.Sqlite;

namespace StandaloneSpectator;

public sealed partial class StatsCollector
{
    SqliteConnection? historyWriter;
    string? historyPath;
    long historyWriteFailures;

    public void Dispose()
    {
        lock (gate)
        {
            historyWriter?.Dispose();
            historyWriter = null;
        }
    }

    void InitializeHistory()
    {
        if (filePath == null) return;
        // Resolve the directory from the configured stats file, even when it is a relative path.
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
        Directory.CreateDirectory(directory);
        historyPath = Path.Combine(directory, "stats.requests.sqlite");
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = historyPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = true
        }.ToString());
        try
        {
            connection.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    PRAGMA journal_mode=WAL;
                    PRAGMA synchronous=FULL;
                    PRAGMA busy_timeout=5000;
                    CREATE TABLE IF NOT EXISTS requests (
                        id INTEGER PRIMARY KEY,
                        time TEXT NOT NULL,
                        ip TEXT NOT NULL,
                        method TEXT NOT NULL,
                        path TEXT NOT NULL,
                        status INTEGER NOT NULL,
                        userAgent TEXT NOT NULL,
                        external INTEGER NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS idx_requests_time ON requests(time);
                    CREATE INDEX IF NOT EXISTS idx_requests_ip ON requests(ip);
                    CREATE INDEX IF NOT EXISTS idx_requests_external_time ON requests(external, time);
                    CREATE TABLE IF NOT EXISTS history_meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                    """;
                command.ExecuteNonQuery();
            }
            // Commit the retained JSON tail and migration marker together. Restarting cannot duplicate it.
            using (var transaction = connection.BeginTransaction())
            {
                using var check = connection.CreateCommand();
                check.Transaction = transaction;
                check.CommandText = "SELECT 1 FROM history_meta WHERE key = 'recent_migrated'";
                if (check.ExecuteScalar() == null)
                {
                    foreach (var entry in recent)
                        InsertHistory(connection, transaction, entry);
                    using var marker = connection.CreateCommand();
                    marker.Transaction = transaction;
                    marker.CommandText = "INSERT INTO history_meta(key, value) VALUES ('recent_migrated', '1')";
                    marker.ExecuteNonQuery();
                }
                transaction.Commit();
            }
            historyWriter = connection;
            log?.Invoke($"request history initialized: {historyPath}");
        }
        catch
        {
            connection.Dispose();
            throw; // Running without requested durable storage would silently discard full history.
        }
    }

    void AppendHistory(Entry entry)
    {
        if (historyWriter == null) return;
        try { InsertHistory(historyWriter, null, entry); }
        catch (SqliteException e)
        {
            // Keep request handling alive on a transient filesystem error; log sparingly during a flood.
            if (++historyWriteFailures == 1 || historyWriteFailures % 1000 == 0)
                log?.Invoke($"request history insert failed: {e.SqliteErrorCode} (failures={historyWriteFailures})");
        }
    }

    static void InsertHistory(SqliteConnection connection, SqliteTransaction? transaction, Entry entry)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO requests(time, ip, method, path, status, userAgent, external)
            VALUES ($time, $ip, $method, $path, $status, $ua, $external)
            """;
        command.Parameters.AddWithValue("$time", entry.Utc.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$ip", entry.Ip);
        command.Parameters.AddWithValue("$method", entry.Method);
        command.Parameters.AddWithValue("$path", entry.Path);
        command.Parameters.AddWithValue("$status", entry.Status);
        command.Parameters.AddWithValue("$ua", entry.UserAgent);
        command.Parameters.AddWithValue("$external", entry.External ? 1 : 0);
        command.ExecuteNonQuery();
    }

    public object SearchRequests(string query = "", string ip = "", string ua = "", string source = "all",
        string status = "", string path = "", string method = "", string sort = "time", bool desc = true,
        int page = 1, int pageSize = 20)
    {
        if (page < 1 || pageSize is < 10 or > 100 ||
            new[] { query, ip, ua, status, path, method }.Any(v => v.Length > 200) ||
            source is not ("all" or "lan" or "external") ||
            sort is not ("time" or "ip" or "status" or "path" or "userAgent" or "method" or "external"))
            throw new ArgumentException("Invalid request history filters or pagination.");
        if (historyPath == null)
            return new { total = 0L, searchableTotal = 0L, page, pageSize, rows = Array.Empty<object>(), historyStartsUtc = (DateTime?)null,
                limitation = "Request history requires SPECTATOR_STATS_FILE." };

        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = historyPath, Mode = SqliteOpenMode.ReadOnly, Pooling = true
        }.ToString());
        connection.Open();
        using (var timeout = connection.CreateCommand())
        {
            timeout.CommandText = "PRAGMA busy_timeout=5000";
            timeout.ExecuteNonQuery();
        }
        string[] predicates =
        [
            "($query = '' OR ip LIKE $queryLike ESCAPE '\\' OR userAgent LIKE $queryLike ESCAPE '\\' OR method LIKE $queryLike ESCAPE '\\' OR path LIKE $queryLike ESCAPE '\\' OR CAST(status AS TEXT) LIKE $queryLike ESCAPE '\\' OR (external = 0 AND instr('局域网', $query) > 0) OR (external = 1 AND instr('外网', $query) > 0))",
            "($ip = '' OR ip LIKE $ipLike ESCAPE '\\')",
            "($ua = '' OR userAgent LIKE $uaLike ESCAPE '\\')",
            "($path = '' OR path LIKE $pathLike ESCAPE '\\')",
            "($method = '' OR method LIKE $methodLike ESCAPE '\\')",
            "($status = '' OR CAST(status AS TEXT) LIKE $statusLike ESCAPE '\\')",
            source switch { "lan" => "external = 0", "external" => "external = 1", _ => "1 = 1" }
        ];
        var where = string.Join(" AND ", predicates);
        var order = sort switch
        {
            "ip" => "ip", "status" => "status", "path" => "path", "userAgent" => "userAgent",
            "method" => "method", "external" => "external", _ => "time"
        };
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$query", query);
        command.Parameters.AddWithValue("$queryLike", Pattern(query));
        command.Parameters.AddWithValue("$ip", ip);
        command.Parameters.AddWithValue("$ipLike", Pattern(ip));
        command.Parameters.AddWithValue("$ua", ua);
        command.Parameters.AddWithValue("$uaLike", Pattern(ua));
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$pathLike", Pattern(path));
        command.Parameters.AddWithValue("$method", method);
        command.Parameters.AddWithValue("$methodLike", Pattern(method));
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$statusLike", Pattern(status));
        command.CommandText = $"SELECT COUNT(*) FROM requests WHERE {where}";
        var total = (long)command.ExecuteScalar()!;
        command.CommandText = "SELECT COUNT(*), MIN(time) FROM requests";
        long searchableTotal;
        string? earliest;
        using (var summary = command.ExecuteReader())
        {
            summary.Read();
            searchableTotal = summary.GetInt64(0);
            earliest = summary.IsDBNull(1) ? null : summary.GetString(1);
        }
        DateTime? historyStartsUtc = earliest == null ? null : DateTime.Parse(earliest, null, System.Globalization.DateTimeStyles.RoundtripKind);
        command.Parameters.AddWithValue("$size", pageSize);
        command.Parameters.AddWithValue("$offset", ((long)page - 1) * pageSize);
        command.CommandText = $"SELECT time, ip, method, path, status, userAgent, external FROM requests WHERE {where} ORDER BY {order} {(desc ? "DESC" : "ASC")}, id {(desc ? "DESC" : "ASC")} LIMIT $size OFFSET $offset";
        var rows = new List<object>();
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                rows.Add(new
                {
                    time = DateTime.Parse(reader.GetString(0), null, System.Globalization.DateTimeStyles.RoundtripKind),
                    ip = reader.GetString(1), method = reader.GetString(2), path = reader.GetString(3),
                    status = reader.GetInt32(4), userAgent = reader.GetString(5), external = reader.GetInt64(6) != 0
                });
        return new { total, searchableTotal, page, pageSize, rows, historyStartsUtc,
            limitation = "History contains retained requests from the first migration and all subsequently recorded requests; older events cannot be recreated." };
    }

    static string Pattern(string input) => "%" + input.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
