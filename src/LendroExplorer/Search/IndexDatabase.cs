using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using LendroExplorer.Services;

namespace LendroExplorer.Search;

public sealed record IndexedEntry(long Id, string Name, string Directory, long Size, long ModifiedFileTime, uint Attributes);

public sealed record StoredChild(long Id, string Name, long Size, long ModifiedFileTime, uint Attributes);

public sealed class IndexDatabase
{
    private const int SchemaVersion = 1;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    private readonly string _path;
    private readonly string _connectionString;
    private readonly Lock _regexGate = new();
    private string? _regexPattern;
    private Regex? _regex;

    public IndexDatabase()
        : this(AppPaths.IndexDatabase)
    {
    }

    public IndexDatabase(string path)
    {
        _path = path;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
            DefaultTimeout = 30
        }.ToString();
    }

    public string Path => _path;

    public long FileSizeBytes
    {
        get
        {
            long total = 0;
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                try
                {
                    var info = new FileInfo(_path + suffix);
                    if (info.Exists)
                    {
                        total += info.Length;
                    }
                }
                catch (IOException)
                {
                }
            }

            return total;
        }
    }

    public SqliteConnection OpenConnection(bool readOnly = false)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = readOnly
                ? "PRAGMA query_only=1; PRAGMA temp_store=MEMORY; PRAGMA cache_size=-8000;"
                : "PRAGMA synchronous=NORMAL; PRAGMA temp_store=MEMORY; PRAGMA cache_size=-16000; PRAGMA busy_timeout=5000;";
            pragma.ExecuteNonQuery();
        }

        connection.CreateFunction("regexp", (string pattern, string input) => IsRegexMatch(pattern, input), isDeterministic: true);
        return connection;
    }

    public void EnsureSchema()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL;";
        command.ExecuteNonQuery();

        command.CommandText = """
            CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS dirs(
                id INTEGER PRIMARY KEY,
                path TEXT NOT NULL COLLATE NOCASE UNIQUE,
                mtime INTEGER NOT NULL DEFAULT 0,
                scanned INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS files(
                id INTEGER PRIMARY KEY,
                dir_id INTEGER NOT NULL,
                name TEXT NOT NULL,
                name_lower TEXT NOT NULL,
                ext TEXT NOT NULL,
                size INTEGER NOT NULL,
                mtime INTEGER NOT NULL,
                attrs INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_files_dir ON files(dir_id);
            CREATE INDEX IF NOT EXISTS ix_files_name ON files(name_lower);
            CREATE VIRTUAL TABLE IF NOT EXISTS files_fts USING fts5(name_lower, content='files', content_rowid='id', tokenize='trigram', columnsize=0);
            CREATE TRIGGER IF NOT EXISTS files_ai AFTER INSERT ON files BEGIN
                INSERT INTO files_fts(rowid, name_lower) VALUES (new.id, new.name_lower);
            END;
            CREATE TRIGGER IF NOT EXISTS files_ad AFTER DELETE ON files BEGIN
                INSERT INTO files_fts(files_fts, rowid, name_lower) VALUES ('delete', old.id, old.name_lower);
            END;
            CREATE TRIGGER IF NOT EXISTS files_au AFTER UPDATE OF name_lower ON files BEGIN
                INSERT INTO files_fts(files_fts, rowid, name_lower) VALUES ('delete', old.id, old.name_lower);
                INSERT INTO files_fts(rowid, name_lower) VALUES (new.id, new.name_lower);
            END;
            CREATE TABLE IF NOT EXISTS pending(path TEXT PRIMARY KEY COLLATE NOCASE, deep INTEGER NOT NULL DEFAULT 1) WITHOUT ROWID;
            CREATE VIEW IF NOT EXISTS entries AS
                SELECT f.id AS id,
                       CASE WHEN substr(d.path, -1) = '\' THEN d.path || f.name ELSE d.path || '\' || f.name END AS path,
                       f.name AS name, f.name_lower AS name_lower, f.ext AS ext, f.size AS size, f.mtime AS mtime, f.attrs AS attrs
                FROM files f JOIN dirs d ON d.id = f.dir_id;
            """;
        command.ExecuteNonQuery();

        command.CommandText = "INSERT INTO meta(key, value) VALUES ('schema', $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$v", SchemaVersion.ToString(CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    public string? GetMeta(string key)
    {
        using var connection = OpenConnection(readOnly: true);
        return GetMeta(connection, key);
    }

    public static string? GetMeta(SqliteConnection connection, string key)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM meta WHERE key = $k;";
        command.Parameters.AddWithValue("$k", key);
        return command.ExecuteScalar() as string;
    }

    public static void SetMeta(SqliteConnection connection, SqliteTransaction? transaction, string key, string value)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO meta(key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$k", key);
        command.Parameters.AddWithValue("$v", value);
        command.ExecuteNonQuery();
    }

    public long CountFiles()
    {
        try
        {
            using var connection = OpenConnection(readOnly: true);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM files;";
            return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        catch (SqliteException)
        {
            return 0;
        }
    }

    public void Reset()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM files;
            DELETE FROM dirs;
            DELETE FROM pending;
            DELETE FROM meta WHERE key <> 'schema';
            INSERT INTO files_fts(files_fts) VALUES ('rebuild');
            """;
        command.ExecuteNonQuery();
        command.CommandText = "VACUUM;";
        command.ExecuteNonQuery();
    }

    public static void ReleaseFileHandles()
    {
        SqliteConnection.ClearAllPools();
    }

    private bool IsRegexMatch(string pattern, string input)
    {
        Regex? regex;
        lock (_regexGate)
        {
            if (!string.Equals(pattern, _regexPattern, StringComparison.Ordinal))
            {
                try
                {
                    _regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
                }
                catch (ArgumentException)
                {
                    _regex = null;
                }

                _regexPattern = pattern;
            }

            regex = _regex;
        }

        if (regex is null)
        {
            return false;
        }

        try
        {
            return regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
