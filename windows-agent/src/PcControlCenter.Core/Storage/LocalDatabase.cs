using Microsoft.Data.Sqlite;

namespace PcControlCenter.Core.Storage;

/// <summary>One schema step of a <see cref="LocalDatabase"/>. Versions start at 1 and grow by one.</summary>
public sealed record DbMigration(int Version, string Sql);

/// <summary>
/// A module's local SQLite database (search indexes, caches). It only holds data that can be rebuilt from the user's
/// files or from Aurora's memory folder: deleting it loses nothing. Never put one in the Drive-synchronised memory
/// folder (Drive can corrupt a database it copies while open).
/// <para>
/// The schema version lives in <c>PRAGMA user_version</c>; each pending <see cref="DbMigration"/> runs in its own
/// transaction, so a failed step leaves the database at the previous version. A database written by a newer agent is
/// refused instead of being changed. Access is serialised: the agent's modules use the database from background
/// services and request threads, and one connection with a lock keeps memory low.
/// </para>
/// </summary>
public sealed class LocalDatabase : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly object _lock = new();

    public string Path { get; }
    public int Version { get; private set; }

    private LocalDatabase(string path, SqliteConnection connection)
    {
        Path = path;
        _connection = connection;
    }

    /// <summary>Opens (or creates) the database at <paramref name="path"/> and brings its schema up to date.</summary>
    public static LocalDatabase Open(string path, IReadOnlyList<DbMigration> migrations)
    {
        ValidateMigrations(migrations);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        // No pooling: a closed database must release the file, so "cancella indice" can delete it.
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
        var connection = new SqliteConnection(cs);
        connection.Open();
        var db = new LocalDatabase(path, connection);
        try
        {
            db.Execute("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;");
            db.Migrate(migrations);
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static void ValidateMigrations(IReadOnlyList<DbMigration> migrations)
    {
        for (var i = 0; i < migrations.Count; i++)
            if (migrations[i].Version != i + 1) throw new ArgumentException($"Migrations must be numbered 1..n in order (found {migrations[i].Version} at position {i + 1})");
    }

    private void Migrate(IReadOnlyList<DbMigration> migrations)
    {
        var current = Scalar<long>("PRAGMA user_version;");
        if (current > migrations.Count)
            throw new InvalidDataException($"The database '{System.IO.Path.GetFileName(Path)}' was created by a newer version of the agent (schema {current}, this one knows {migrations.Count}). Update the agent or delete the index.");
        foreach (var m in migrations.Where(m => m.Version > current))
        {
            lock (_lock)
            {
                using var tx = _connection.BeginTransaction();
                using (var cmd = _connection.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = m.Sql;
                    cmd.ExecuteNonQuery();
                }
                using (var cmd = _connection.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = $"PRAGMA user_version = {m.Version};";
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
        }
        Version = (int)Scalar<long>("PRAGMA user_version;");
    }

    /// <summary>Runs <paramref name="work"/> with exclusive use of the connection.</summary>
    public T Use<T>(Func<SqliteConnection, T> work)
    {
        lock (_lock) return work(_connection);
    }

    public void Use(Action<SqliteConnection> work)
    {
        lock (_lock) work(_connection);
    }

    /// <summary>Runs <paramref name="work"/> in one transaction (committed only if it returns without throwing).</summary>
    public void InTransaction(Action<SqliteConnection, SqliteTransaction> work)
    {
        lock (_lock)
        {
            using var tx = _connection.BeginTransaction();
            work(_connection, tx);
            tx.Commit();
        }
    }

    public int Execute(string sql, params (string Name, object? Value)[] parameters) => Use(c =>
    {
        using var cmd = Command(c, sql, parameters);
        return cmd.ExecuteNonQuery();
    });

    public T Scalar<T>(string sql, params (string Name, object? Value)[] parameters) => Use(c =>
    {
        using var cmd = Command(c, sql, parameters);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? default! : (T)Convert.ChangeType(v, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    });

    public static SqliteCommand Command(SqliteConnection c, string sql, params (string Name, object? Value)[] parameters)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    /// <summary>True when the SQLite build includes FTS5 (full-text search with BM25 ranking), which the indexes use.</summary>
    public bool SupportsFts5() => Use(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT sqlite_compileoption_used('ENABLE_FTS5');";
        return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) == 1;
    });

    /// <summary>Size on disk of the database and its write-ahead log.</summary>
    public static long SizeOnDisk(string path) =>
        new[] { path, path + "-wal", path + "-shm" }.Where(File.Exists).Sum(f => new FileInfo(f).Length);

    /// <summary>Deletes a closed database and its side files.</summary>
    public static void DeleteFiles(string path)
    {
        foreach (var f in new[] { path, path + "-wal", path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    public void Dispose()
    {
        lock (_lock) _connection.Dispose();
    }
}
