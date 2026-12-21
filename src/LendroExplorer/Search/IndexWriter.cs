using System.Globalization;
using Microsoft.Data.Sqlite;

namespace LendroExplorer.Search;

internal sealed class IndexWriter
{
    private readonly SqliteConnection _connection;
    private readonly Dictionary<string, SqliteCommand> _commands = new(StringComparer.Ordinal);
    private SqliteTransaction? _transaction;
    private long _countDelta;

    public IndexWriter(SqliteConnection connection)
    {
        _connection = connection;
    }

    public int PendingRows { get; private set; }

    public void Begin()
    {
        if (_transaction is not null)
        {
            return;
        }

        _transaction = _connection.BeginTransaction(deferred: false);
        foreach (var command in _commands.Values)
        {
            command.Transaction = _transaction;
        }
    }

    public void Commit()
    {
        if (_transaction is null)
        {
            return;
        }

        _transaction.Commit();
        _transaction.Dispose();
        _transaction = null;
        PendingRows = 0;
        foreach (var command in _commands.Values)
        {
            command.Transaction = null;
        }
    }

    public long TakeCountDelta()
    {
        var delta = _countDelta;
        _countDelta = 0;
        return delta;
    }

    public long CountFiles()
    {
        var command = Command("count", "SELECT count(*) FROM files;");
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public bool HasPending()
    {
        var command = Command("haspending", "SELECT EXISTS(SELECT 1 FROM pending);");
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
    }

    public List<(string Path, bool Deep)> TakePending(int count)
    {
        var command = Command("takepending", "SELECT path, deep FROM pending ORDER BY deep, path LIMIT $n;", "$n");
        command.Parameters["$n"].Value = count;
        var result = new List<(string, bool)>(count);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add((reader.GetString(0), reader.GetInt64(1) != 0));
        }

        return result;
    }

    public void Enqueue(string path, bool deep)
    {
        var command = Command("enqueue", "INSERT INTO pending(path, deep) VALUES ($p, $d) ON CONFLICT(path) DO UPDATE SET deep = max(deep, excluded.deep);", "$p", "$d");
        command.Parameters["$p"].Value = path;
        command.Parameters["$d"].Value = deep ? 1 : 0;
        command.ExecuteNonQuery();
        PendingRows++;
    }

    public void RemovePending(string path)
    {
        var command = Command("removepending", "DELETE FROM pending WHERE path = $p;", "$p");
        command.Parameters["$p"].Value = path;
        command.ExecuteNonQuery();
    }

    public long GetOrCreateDirectory(string path)
    {
        var select = Command("dirid", "SELECT id FROM dirs WHERE path = $p;", "$p");
        select.Parameters["$p"].Value = path;
        if (select.ExecuteScalar() is long id)
        {
            return id;
        }

        var insert = Command("dirinsert", "INSERT INTO dirs(path) VALUES ($p) RETURNING id;", "$p");
        insert.Parameters["$p"].Value = path;
        PendingRows++;
        return Convert.ToInt64(insert.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public bool DirectoryExists(string path)
    {
        var select = Command("dirid", "SELECT id FROM dirs WHERE path = $p;", "$p");
        select.Parameters["$p"].Value = path;
        return select.ExecuteScalar() is long;
    }

    public void MarkScanned(long dirId)
    {
        var command = Command("markscanned", "UPDATE dirs SET scanned = $t WHERE id = $id;", "$t", "$id");
        command.Parameters["$t"].Value = DateTime.UtcNow.ToFileTimeUtc();
        command.Parameters["$id"].Value = dirId;
        command.ExecuteNonQuery();
    }

    public Dictionary<string, StoredChild> LoadChildren(long dirId)
    {
        var command = Command("children", "SELECT id, name, size, mtime, attrs FROM files WHERE dir_id = $d;", "$d");
        command.Parameters["$d"].Value = dirId;
        var result = new Dictionary<string, StoredChild>(StringComparer.OrdinalIgnoreCase);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var child = new StoredChild(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3), (uint)reader.GetInt64(4));
            result.TryAdd(child.Name, child);
        }

        return result;
    }

    public void InsertFile(long dirId, string name, string nameLower, string extension, long size, long modified, uint attributes)
    {
        var command = Command("insertfile", "INSERT INTO files(dir_id, name, name_lower, ext, size, mtime, attrs) VALUES ($d, $n, $l, $e, $s, $m, $a);", "$d", "$n", "$l", "$e", "$s", "$m", "$a");
        command.Parameters["$d"].Value = dirId;
        command.Parameters["$n"].Value = name;
        command.Parameters["$l"].Value = nameLower;
        command.Parameters["$e"].Value = extension;
        command.Parameters["$s"].Value = size;
        command.Parameters["$m"].Value = modified;
        command.Parameters["$a"].Value = (long)attributes;
        command.ExecuteNonQuery();
        PendingRows++;
        _countDelta++;
    }

    public void UpdateFile(long id, string name, string nameLower, string extension, long size, long modified, uint attributes)
    {
        var command = Command("updatefile", "UPDATE files SET name = $n, name_lower = $l, ext = $e, size = $s, mtime = $m, attrs = $a WHERE id = $id;", "$n", "$l", "$e", "$s", "$m", "$a", "$id");
        command.Parameters["$n"].Value = name;
        command.Parameters["$l"].Value = nameLower;
        command.Parameters["$e"].Value = extension;
        command.Parameters["$s"].Value = size;
        command.Parameters["$m"].Value = modified;
        command.Parameters["$a"].Value = (long)attributes;
        command.Parameters["$id"].Value = id;
        command.ExecuteNonQuery();
        PendingRows++;
    }

    public void DeleteFile(long id)
    {
        var command = Command("deletefile", "DELETE FROM files WHERE id = $id;", "$id");
        command.Parameters["$id"].Value = id;
        _countDelta -= command.ExecuteNonQuery();
        PendingRows++;
    }

    public void DeleteSubtree(string path)
    {
        var trimmed = path.TrimEnd('\\');
        var files = Command("deletesubtreefiles", "DELETE FROM files WHERE dir_id IN (SELECT id FROM dirs WHERE path = $p OR (path >= $p0 AND path < $p1));", "$p", "$p0", "$p1");
        Bind(files, trimmed);
        _countDelta -= files.ExecuteNonQuery();

        var dirs = Command("deletesubtreedirs", "DELETE FROM dirs WHERE path = $p OR (path >= $p0 AND path < $p1);", "$p", "$p0", "$p1");
        Bind(dirs, trimmed);
        PendingRows += dirs.ExecuteNonQuery();

        var pending = Command("deletesubtreepending", "DELETE FROM pending WHERE path = $p OR (path >= $p0 AND path < $p1);", "$p", "$p0", "$p1");
        Bind(pending, trimmed);
        pending.ExecuteNonQuery();
        PendingRows++;
    }

    public void DeleteDirectoryById(long id)
    {
        var files = Command("deletedirfiles", "DELETE FROM files WHERE dir_id = $id;", "$id");
        files.Parameters["$id"].Value = id;
        _countDelta -= files.ExecuteNonQuery();

        var dir = Command("deletedir", "DELETE FROM dirs WHERE id = $id;", "$id");
        dir.Parameters["$id"].Value = id;
        dir.ExecuteNonQuery();
        PendingRows++;
    }

    public List<(long Id, string Path)> AllDirectories()
    {
        var command = Command("alldirs", "SELECT id, path FROM dirs;");
        var result = new List<(long, string)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        return result;
    }

    private static void Bind(SqliteCommand command, string path)
    {
        command.Parameters["$p"].Value = path;
        command.Parameters["$p0"].Value = path + "\\";
        command.Parameters["$p1"].Value = path + "]";
    }

    private SqliteCommand Command(string key, string sql, params string[] parameters)
    {
        if (_commands.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = _transaction;
        foreach (var name in parameters)
        {
            command.Parameters.Add(new SqliteParameter(name, null));
        }

        _commands[key] = command;
        return command;
    }
}
