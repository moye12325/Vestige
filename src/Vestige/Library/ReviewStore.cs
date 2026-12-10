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
