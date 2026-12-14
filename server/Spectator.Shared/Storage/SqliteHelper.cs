using Microsoft.Data.Sqlite;

namespace Spectator.Shared.Storage;

public static class SqliteHelper
{
    public static SqliteConnection Open(string dbPath, bool readOnly = false)
    {
        var full = Path.GetFullPath(dbPath);
        if (!readOnly)
        {
            var dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = full,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 5,
        };

        var conn = new SqliteConnection(csb.ToString());
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = readOnly
            ? "PRAGMA busy_timeout = 5000;"
            : "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA busy_timeout = 5000; PRAGMA foreign_keys = ON;";
        cmd.ExecuteNonQuery();
        return conn;
    }
}
