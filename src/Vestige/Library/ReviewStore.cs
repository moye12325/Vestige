using System.IO;
using Microsoft.Data.Sqlite;

namespace Vestige.Library;

public enum Decision
{
    Pending,
    Kept,
    Rejected
}

internal enum ReviewFilter
{
    All,
    Pending,
    Kept,
    Rejected
}

internal readonly record struct PhotoIdentity(string Path, long Length, long ModifiedTicks)
{
    public static PhotoIdentity From(PhotoFile file) => new(file.RelativePath, file.Length, file.ModifiedTicks);
}

internal sealed record ReviewPosition(int Rows, int Columns, ReviewFilter Filter, int Page, string? Image,
    bool IncludeRaw = false);
internal sealed record ReviewSnapshot(ReviewPosition? Position, Dictionary<PhotoIdentity, Decision> Decisions);
internal sealed record DecisionChange(PhotoIdentity Photo, Decision Before, Decision After);

internal sealed class ReviewStore
{
    private readonly string databasePath;
    internal string DatabasePath => databasePath;
    private readonly Lock initialization = new();
    private bool initialized;

    public ReviewStore() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vestige", "review.db"))
    {
    }

    public ReviewStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        this.databasePath = Path.GetFullPath(databasePath);
    }

    public ReviewSnapshot Load(string folder)
    {
        using var db = Open();
        using var session = db.CreateCommand();
        session.CommandText = """
            SELECT rows, columns, filter, page, image, include_raw FROM review_position WHERE folder = $folder
            """;
        session.Parameters.AddWithValue("$folder", folder);
        ReviewPosition? position;
        using (var reader = session.ExecuteReader())
        {
            position = reader.Read()
                ? new(reader.GetInt32(0), reader.GetInt32(1), (ReviewFilter)reader.GetInt32(2),
                    reader.GetInt32(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetBoolean(5))
                : null;
        }

        using var marks = db.CreateCommand();
        marks.CommandText = """
            SELECT image, bytes, modified, decision FROM review_decision WHERE folder = $folder
            """;
        marks.Parameters.AddWithValue("$folder", folder);
        using var results = marks.ExecuteReader();
        var decisions = new Dictionary<PhotoIdentity, Decision>();
        while (results.Read())
            decisions.Add(new(results.GetString(0), results.GetInt64(1), results.GetInt64(2)),
                (Decision)results.GetInt32(3));
        return new(position, decisions);
    }

    public void SavePosition(string folder, ReviewPosition position)
    {
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(databasePath)!);
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO review_position (folder, rows, columns, filter, page, image, include_raw)
            VALUES ($folder, $rows, $columns, $filter, $page, $image, $include_raw)
            ON CONFLICT (folder) DO UPDATE SET rows = excluded.rows, columns = excluded.columns,
                filter = excluded.filter, page = excluded.page, image = excluded.image,
                include_raw = excluded.include_raw
            """;
        command.Parameters.AddWithValue("$folder", folder);
        command.Parameters.AddWithValue("$rows", position.Rows);
        command.Parameters.AddWithValue("$columns", position.Columns);
        command.Parameters.AddWithValue("$filter", (int)position.Filter);
        command.Parameters.AddWithValue("$page", position.Page);
        command.Parameters.AddWithValue("$image", (object?)position.Image ?? DBNull.Value);
        command.Parameters.AddWithValue("$include_raw", position.IncludeRaw);
        command.ExecuteNonQuery();
    }

    public bool SaveDecisions(string folder, IReadOnlyList<DecisionChange> changes)
    {
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(databasePath)!);
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$folder", folder);
        var image = command.Parameters.Add("$image", SqliteType.Text);
        var bytes = command.Parameters.Add("$bytes", SqliteType.Integer);
        var modified = command.Parameters.Add("$modified", SqliteType.Integer);
        var mark = command.Parameters.Add("$mark", SqliteType.Integer);
        const string key = "folder = $folder AND image = $image AND bytes = $bytes AND modified = $modified";

        foreach (var change in changes)
        {
            image.Value = change.Photo.Path;
            bytes.Value = change.Photo.Length;
            modified.Value = change.Photo.ModifiedTicks;
            mark.Value = (int)change.After;
            command.CommandText = $"SELECT decision FROM review_decision WHERE {key}";
            var existing = (Decision)Convert.ToInt32(command.ExecuteScalar());
            if (existing != change.Before)
                return false;

            command.CommandText = change.After == Decision.Pending
                ? $"DELETE FROM review_decision WHERE {key}"
                : """
                    INSERT INTO review_decision (folder, image, bytes, modified, decision)
                    VALUES ($folder, $image, $bytes, $modified, $mark)
                    ON CONFLICT (folder, image, bytes, modified) DO UPDATE SET decision = excluded.decision
                    """;
            command.ExecuteNonQuery();
        }

        transaction.Commit();
        return true;
    }

    internal void BackupTo(string destination)
    {
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(databasePath)!);
        string target = Path.GetFullPath(destination);
        if (string.Equals(target, databasePath, StringComparison.OrdinalIgnoreCase))
            throw new IOException(Ui.Text("备份路径不能指向当前数据库。"));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var source = Open();
        using var backup = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = target,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = 5
        }.ToString());
        backup.Open();
        source.BackupDatabase(backup);
    }

    internal string RestoreFrom(string sourcePath)
    {
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(databasePath)!);
        string source = Path.GetFullPath(sourcePath);
        if (string.Equals(source, databasePath, StringComparison.OrdinalIgnoreCase))
            throw new IOException(Ui.Text("不能将当前数据库恢复为自身。"));
        if (!File.Exists(source)) throw new FileNotFoundException(Ui.Text("找不到所选审片备份。"), source);

        string directory = Path.GetDirectoryName(databasePath)!;
        Directory.CreateDirectory(directory);
        string staged = Path.Combine(directory, $".review-import-{Guid.NewGuid():N}.db");
        string safety = Path.Combine(directory, $"review-before-restore-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.db");
        try
        {
            using (var input = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = source,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                DefaultTimeout = 5
            }.ToString()))
            using (var stage = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = staged,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
                DefaultTimeout = 5
            }.ToString()))
            {
                input.Open();
                using (var check = input.CreateCommand())
                {
                    check.CommandText = "PRAGMA integrity_check";
                    if (!string.Equals(Convert.ToString(check.ExecuteScalar()), "ok", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(Ui.Text("审片备份完整性检查失败。"));
                    check.CommandText = """
                        SELECT name FROM sqlite_master WHERE type = 'table' AND name IN ('review_position', 'review_decision')
                        """;
                    var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    using var reader = check.ExecuteReader();
                    while (reader.Read()) tables.Add(reader.GetString(0));
                    if (!tables.SetEquals(["review_position", "review_decision"]))
                        throw new InvalidDataException(Ui.Text("此文件不是可识别的 Vestige 审片备份。"));
                }
                stage.Open();
                input.BackupDatabase(stage);
            }

            using (var check = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = staged,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
                DefaultTimeout = 5
            }.ToString()))
            {
                check.Open();
                using var command = check.CreateCommand();
                command.CommandText = "SELECT name FROM pragma_table_info('review_position')";
                var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var reader = command.ExecuteReader())
                    while (reader.Read()) columns.Add(reader.GetString(0));
                if (!new[] { "folder", "rows", "columns", "filter", "page", "image" }.All(columns.Contains))
                    throw new InvalidDataException(Ui.Text("审片备份的浏览位置表不完整。"));
                if (!columns.Contains("include_raw"))
                {
                    command.CommandText = "ALTER TABLE review_position ADD COLUMN include_raw INTEGER NOT NULL DEFAULT 0";
                    command.ExecuteNonQuery();
                }
                command.CommandText = "SELECT name FROM pragma_table_info('review_decision')";
                columns.Clear();
                using (var reader = command.ExecuteReader())
                    while (reader.Read()) columns.Add(reader.GetString(0));
                if (!new[] { "folder", "image", "bytes", "modified", "decision" }.All(columns.Contains))
                    throw new InvalidDataException(Ui.Text("审片备份的标记表不完整。"));
                command.CommandText = "SELECT COUNT(*) FROM review_decision WHERE decision NOT IN (0, 1, 2)";
                if (Convert.ToInt64(command.ExecuteScalar()) != 0)
                    throw new InvalidDataException(Ui.Text("审片备份包含无法识别的标记状态。"));
                command.CommandText = "SELECT COUNT(*) FROM review_position WHERE rows NOT BETWEEN 1 AND 5 OR columns NOT BETWEEN 1 AND 6 OR filter NOT BETWEEN 0 AND 3 OR page < 0";
                if (Convert.ToInt64(command.ExecuteScalar()) != 0)
                    throw new InvalidDataException(Ui.Text("审片备份包含无法识别的浏览位置。"));
            }

            BackupTo(safety);
            using var database = Open();
            using (var attach = database.CreateCommand())
            {
                attach.CommandText = "ATTACH DATABASE $source AS imported";
                attach.Parameters.AddWithValue("$source", staged);
                attach.ExecuteNonQuery();
            }
            try
            {
                using var transaction = database.BeginTransaction();
                using var replace = database.CreateCommand();
                replace.Transaction = transaction;
                replace.CommandText = """
                    DELETE FROM review_decision;
                    DELETE FROM review_position;
                    INSERT INTO review_position (folder, rows, columns, filter, page, image, include_raw)
                        SELECT folder, rows, columns, filter, page, image, include_raw FROM imported.review_position;
                    INSERT INTO review_decision (folder, image, bytes, modified, decision)
                        SELECT folder, image, bytes, modified, decision FROM imported.review_decision;
                    """;
                replace.ExecuteNonQuery();
                transaction.Commit();
            }
            finally
            {
                using var detach = database.CreateCommand();
                detach.CommandText = "DETACH DATABASE imported";
                detach.ExecuteNonQuery();
            }
            return safety;
        }
        finally
        {
            if (File.Exists(staged)) File.Delete(staged);
            if (File.Exists(staged + "-wal")) File.Delete(staged + "-wal");
            if (File.Exists(staged + "-shm")) File.Delete(staged + "-shm");
        }
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            DefaultTimeout = 1
        }.ToString());

        try
        {
            lock (initialization)
            {
                if (!initialized)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
                    db.Open();
                    using var transaction = db.BeginTransaction();
                    using var command = db.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = """
                        CREATE TABLE IF NOT EXISTS review_position (
                            folder TEXT PRIMARY KEY, rows INTEGER NOT NULL, columns INTEGER NOT NULL,
                            filter INTEGER NOT NULL, page INTEGER NOT NULL, image TEXT,
                            include_raw INTEGER NOT NULL DEFAULT 0
                        );
                        CREATE TABLE IF NOT EXISTS review_decision (
                            folder TEXT NOT NULL, image TEXT NOT NULL, bytes INTEGER NOT NULL,
                            modified INTEGER NOT NULL, decision INTEGER NOT NULL,
                            PRIMARY KEY (folder, image, bytes, modified)
                        );
                        """;
                    command.ExecuteNonQuery();
                    command.CommandText = """
                        SELECT COUNT(*) FROM pragma_table_info('review_position')
                        WHERE name = 'include_raw' COLLATE NOCASE
                        """;
                    if (Convert.ToInt32(command.ExecuteScalar()) == 0)
                    {
                        command.CommandText = """
                            ALTER TABLE review_position ADD COLUMN include_raw INTEGER NOT NULL DEFAULT 0
                            """;
                        command.ExecuteNonQuery();
                    }
                    transaction.Commit();
                    initialized = true;
                }
                else
                {
                    db.Open();
                }
            }
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }
}
