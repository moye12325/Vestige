using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

// Measurement only: one new, frozen export per isolated SQLite database. No migration or UI reader.
internal sealed class BatchLedgerProbe : IDisposable
{
    private sealed record Change(string Plan, int Sequence, int Index, PhotoTaskItem? Item, DateTimeOffset Time);
    private readonly SqliteConnection db;
    private readonly HashSet<string> reserved = new(StringComparer.OrdinalIgnoreCase);
    private readonly string plan;
    private readonly bool jpeg;
    private int sequence;
    private bool finished;
    internal PhotoTaskRecord Task { get; private set; }
    internal long BodyBytes { get; private set; }
    internal int Writes => sequence + 1;
    internal bool Finished => finished;

    private static bool ValidatePlan(PhotoTaskRecord task)
    {
        var frozen = DevelopExportPlan.Read(task);
        if (task.Items.Any(i => i.Status != "pending" || i.OutputPath != null)) throw Invalid();
        return frozen.Jpeg;
    }

    private BatchLedgerProbe(SqliteConnection connection, PhotoTaskRecord task, byte[] hash, bool isJpeg)
    {
        jpeg = isJpeg;
        plan = Convert.ToHexString(hash);
        db = connection;
        Task = task with { Items = task.Items.ToArray() };
    }

    private static InvalidDataException Invalid() => new("无法核对实验计划和逐项进度。");

    private static SqliteConnection Connect(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Pooling = false, DefaultTimeout = 1,
            Mode = SqliteOpenMode.ReadWrite
        }.ToString());
        try
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL";
            if (!Equals(command.ExecuteScalar(), "wal")) throw Invalid();
            // Keep all frames until the last connection closes so the benchmark can measure the WAL.
            command.CommandText = "PRAGMA synchronous=FULL; PRAGMA wal_autocheckpoint=0;";
            command.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    internal static BatchLedgerProbe Create(string path, PhotoTaskRecord task)
    {
        bool isJpeg = ValidatePlan(task);
        using (new FileStream(path, FileMode.CreateNew, FileAccess.Write)) { }
        var db = Connect(path);
        try
        {
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(task);
            byte[] hash = SHA256.HashData(body);
            var log = new BatchLedgerProbe(db, task, hash, isJpeg);
            using var transaction = db.BeginTransaction();
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                CREATE TABLE head (id TEXT PRIMARY KEY, last INTEGER NOT NULL);
                CREATE TABLE entries (seq INTEGER PRIMARY KEY, body BLOB NOT NULL, digest BLOB NOT NULL);
                INSERT INTO head VALUES ($id,0);
                INSERT INTO entries VALUES (0,$body,$digest);
                """;
            command.Parameters.AddWithValue("$id", task.Id);
            command.Parameters.AddWithValue("$body", body);
            command.Parameters.AddWithValue("$digest", hash);
            command.ExecuteNonQuery();
            transaction.Commit();
            log.BodyBytes = body.Length;
            return log;
        }
        catch { db.Dispose(); throw; }
    }

    internal static BatchLedgerProbe Open(string path, string id)
    {
        var db = Connect(path);
        try
        {
            using var command = db.CreateCommand();
            command.CommandText = "SELECT last, seq, body, digest FROM head CROSS JOIN entries WHERE id=$id ORDER BY seq";
            command.Parameters.AddWithValue("$id", id);
            using var rows = command.ExecuteReader();
            if (!rows.Read() || rows.GetInt64(1) != 0) throw Invalid();
            long last = rows.GetInt64(0);
            byte[] ReadBody()
            {
                var bytes = (byte[])rows[2];
                if (!SHA256.HashData(bytes).AsSpan().SequenceEqual((byte[])rows[3])) throw Invalid();
                return bytes;
            }
            byte[] body = ReadBody();
            var task = JsonSerializer.Deserialize<PhotoTaskRecord>(body) ?? throw Invalid();
            if (task.Id != id) throw Invalid();
            var log = new BatchLedgerProbe(db, task, (byte[])rows[3], ValidatePlan(task)) { BodyBytes = body.Length };
            while (rows.Read())
            {
                if (rows.GetInt64(1) != log.sequence + 1) throw Invalid();
                body = ReadBody();
                var change = JsonSerializer.Deserialize<Change>(body) ?? throw Invalid();
                log.Validate(change);
                log.Apply(change, body.Length);
            }
            if (log.sequence != last) throw Invalid();
            return log;
        }
        catch { db.Dispose(); throw; }
    }

    private void Validate(Change change)
    {
        if (finished || change.Plan != plan || change.Sequence != sequence + 1) throw Invalid();
        if (change.Item == null)
        {
            if (change.Index != -1 || Task.Pending) throw Invalid();
            return;
        }
        if ((uint)change.Index >= Task.Items.Length) throw Invalid();
        var before = Task.Items[change.Index];
        var next = change.Item;
        if (before.Status is not ("pending" or "failed") ||
            next with { Status = before.Status, OutputPath = before.OutputPath, Warning = before.Warning,
                Error = before.Error } != before) throw Invalid();
        if (before.OutputPath != null && next.OutputPath != before.OutputPath) throw Invalid();
        switch (next.Status)
        {
            case "pending" when next.OutputPath != null && next.Error == null && next.Warning == null &&
                (before.OutputPath == null || before.Status == "failed"):
                if (before.OutputPath == null) ValidateTarget(next.OutputPath);
                break;
            case "succeeded" when before.Status == "pending" && before.OutputPath != null && next.Error == null:
            case "failed" when before.OutputPath == next.OutputPath && next.Error != null && next.Warning == null:
                break;
            default: throw Invalid();
        }
    }

    private void ValidateTarget(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path != Path.GetFullPath(path) || reserved.Contains(path) ||
            (jpeg ? !RawFileAssociations.IsJpeg(Path.GetExtension(path)) : !PhotoExport.IsPng(path))) throw Invalid();
        string relative = Path.GetRelativePath(Task.OutputDirectory!, path);
        if (Path.IsPathRooted(relative) || relative is "." or ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw Invalid();
    }

    private void Apply(Change change, int length)
    {
        if (change.Item is { } item)
        {
            if (item.OutputPath != null) reserved.Add(item.OutputPath);
            Task.Items[change.Index] = item;
        }
        else finished = true;
        Task = Task with { UpdatedAt = change.Time };
        sequence = change.Sequence;
        BodyBytes += length;
    }

    internal void Save(int index, PhotoTaskItem? item, Action? beforeCommit = null, bool largeEntry = false)
    {
        var change = new Change(plan, sequence + 1, index, item, DateTimeOffset.UtcNow);
        Validate(change);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(change);
        if (largeEntry)
        {
            // Trailing JSON whitespace preserves the event, including a tiny finish marker.
            // Both arms write the same padded format and hash the actual stored bytes.
            int offset = body.Length;
            Array.Resize(ref body, checked(offset + (int)Scalar("PRAGMA page_size") * 2));
            body.AsSpan(offset).Fill((byte)' ');
        }
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE head SET last=last+1 WHERE id=$id AND last=$seq";
        command.Parameters.AddWithValue("$id", Task.Id);
        command.Parameters.AddWithValue("$seq", sequence);
        if (command.ExecuteNonQuery() != 1) throw Invalid();
        command.CommandText = "INSERT INTO entries VALUES ($seq+1,$body,$digest)";
        command.Parameters.AddWithValue("$body", body);
        command.Parameters.AddWithValue("$digest", SHA256.HashData(body));
        command.ExecuteNonQuery();
        beforeCommit?.Invoke();
        transaction.Commit();
        Apply(change, body.Length);
    }

    private long Scalar(string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }

    internal long PageCount => Scalar("PRAGMA page_count");
    internal (long Last, long Count) ReadCounts() =>
        (Scalar("SELECT last FROM head"), Scalar("SELECT count(*) FROM entries"));

    internal long PreparePagePressure(bool capped)
    {
        long pages = PageCount;
        long free = Scalar("PRAGMA freelist_count");
        long limit = Scalar(capped ? $"PRAGMA max_page_count={pages}" : "PRAGMA max_page_count");
        Console.WriteLine($"B12 pages={pages} free={free} limit={limit}");
        Assert.AreEqual(0L, free);
        Assert.AreEqual(limit, Scalar("PRAGMA max_page_count"));
        Assert.IsTrue(capped ? limit == pages : limit > pages);
        return pages;
    }

    public void Dispose() => db.Dispose();
}
