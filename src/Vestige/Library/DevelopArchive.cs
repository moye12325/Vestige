using Microsoft.Data.Sqlite;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Vestige.Imaging;

namespace Vestige.Library;

// The index contains only a hashed source identity. The payload contains versioned
// recipes, never paths, image data, camera metadata or the review decision.
internal sealed class DevelopArchive(string databasePath)
{
    internal static DevelopArchive Local { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vestige", "develop.db"));

    internal static string Key(string path, string digest) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant() + "\0" + digest)));

    internal sealed record Entry(long Revision, DevelopSession.State State);
    internal sealed record Match(string Key, string? SourcePath, string? Digest, long Revision);

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = databasePath, Pooling = false, DefaultTimeout = 1 }.ToString());
        try
        {
            db.Open();
            using var init = db.CreateCommand();
            init.CommandText = """
                CREATE TABLE IF NOT EXISTS develop_history (
                    id TEXT PRIMARY KEY, revision INTEGER NOT NULL, payload BLOB NOT NULL,
                    source_path TEXT, digest TEXT
                );
                """;
            init.ExecuteNonQuery();
            using var columns = db.CreateCommand();
            columns.CommandText = "SELECT name FROM pragma_table_info('develop_history')";
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var reader = columns.ExecuteReader()) while (reader.Read()) found.Add(reader.GetString(0));
            if (!found.Contains("source_path")) { using var migration = db.CreateCommand(); migration.CommandText = "ALTER TABLE develop_history ADD COLUMN source_path TEXT"; migration.ExecuteNonQuery(); }
            if (!found.Contains("digest")) { using var migration = db.CreateCommand(); migration.CommandText = "ALTER TABLE develop_history ADD COLUMN digest TEXT"; migration.ExecuteNonQuery(); }
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    internal Entry? Load(string key, string? sourcePath = null, string? digest = null)
    {
        using var db = Open();
        byte[]? payload = ReadPayload(db, "SELECT revision, payload FROM develop_history WHERE id=$key", "$key", key, out long revision);
        if (payload == null) return null;
        if (sourcePath != null && digest != null)
        {
            using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(databasePath)!);
            using var annotate = db.CreateCommand();
            annotate.CommandText = "UPDATE develop_history SET source_path=COALESCE(source_path,$path), digest=COALESCE(digest,$digest) WHERE id=$key";
            annotate.Parameters.AddWithValue("$key", key);
            annotate.Parameters.AddWithValue("$path", Path.GetFullPath(sourcePath));
            annotate.Parameters.AddWithValue("$digest", digest);
            annotate.ExecuteNonQuery();
        }
        using var input = new MemoryStream(payload, writable: false);
        using var reader = new BinaryReader(input);
        if (reader.ReadByte() != 1) throw new InvalidDataException(Ui.Text("无法读取此版本的调色历史。"));
        int undo = reader.ReadByte(), redo = reader.ReadByte(), snapshots = reader.ReadByte();
        if (undo + redo > 100 || snapshots > 20) throw new InvalidDataException(Ui.Text("调色历史长度无效。"));
        DevelopSettings Read()
        {
            int size = reader.ReadInt32();
            if (size is <= 0 or > 2 * 1024 * 1024) throw new InvalidDataException(Ui.Text("调色历史记录大小无效。"));
            byte[] bytes = reader.ReadBytes(size);
            if (bytes.Length != size) throw new EndOfStreamException();
            using var recipe = new MemoryStream(bytes);
            return DevelopRecipe.Decode(recipe);
        }
        DevelopSettings[] ReadMany(int count) => Enumerable.Range(0, count).Select(_ => Read()).ToArray();
        var state = new DevelopSession.State(Read(), ReadMany(undo), ReadMany(redo), ReadMany(snapshots));
        if (input.ReadByte() != -1) throw new InvalidDataException(Ui.Text("调色历史包含多余数据。"));
        return new(revision, state);
    }

    internal IReadOnlyList<Match> FindByDigest(string digest)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT id, source_path, digest, revision
            FROM develop_history
            WHERE digest=$digest AND source_path IS NOT NULL
            ORDER BY source_path COLLATE NOCASE, id;
            """;
        command.Parameters.AddWithValue("$digest", digest);
        using var rows = command.ExecuteReader();
        var matches = new List<Match>();
        while (rows.Read())
            matches.Add(new(rows.GetString(0), rows.IsDBNull(1) ? null : rows.GetString(1),
                rows.IsDBNull(2) ? null : rows.GetString(2), rows.GetInt64(3)));
        return matches;
    }

    internal void Migrate(string oldKey, long expectedRevision, string newKey, string sourcePath, string digest)
    {
        if (string.Equals(oldKey, newKey, StringComparison.Ordinal)) return;
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(databasePath)!);
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE develop_history
            SET id=$newKey, source_path=$path, digest=$digest
            WHERE id=$oldKey
              AND digest=$digest
              AND revision=$revision
              AND source_path IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM develop_history WHERE id=$newKey)
              AND NOT EXISTS (
                  SELECT 1 FROM develop_history
                  WHERE digest=$digest AND source_path IS NOT NULL AND id<>$oldKey
              );
            """;
        command.Parameters.AddWithValue("$oldKey", oldKey);
        command.Parameters.AddWithValue("$newKey", newKey);
        command.Parameters.AddWithValue("$revision", expectedRevision);
        command.Parameters.AddWithValue("$path", Path.GetFullPath(sourcePath));
        command.Parameters.AddWithValue("$digest", digest);
        if (command.ExecuteNonQuery() != 1)
            throw new IOException(Ui.Text("调色历史未迁移：目标已有记录、原历史已变化或同内容历史不再唯一。请重新打开照片核对。"));
        transaction.Commit();
    }

    private static byte[]? ReadPayload(SqliteConnection db, string sql, string name, string value, out long revision)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue(name, value);
        using var row = command.ExecuteReader();
        if (!row.Read()) { revision = 0; return null; }
        revision = row.GetInt64(0);
        using var stream = new MemoryStream();
        row.GetStream(1).CopyTo(stream);
        row.Close();
        return stream.ToArray();
    }

    internal void Save(string key, long revision, DevelopSession.State state, string? sourcePath = null, string? digest = null)
    {
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(databasePath)!);
        if (state.Undo.Length + state.Redo.Length > 100 || state.Snapshots.Length > 20)
            throw new InvalidDataException(Ui.Text("调色历史长度无效。"));
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write((byte)1);
        writer.Write((byte)state.Undo.Length);
        writer.Write((byte)state.Redo.Length);
        writer.Write((byte)state.Snapshots.Length);
        foreach (var item in state.Undo.Prepend(state.Current).Concat(state.Redo).Concat(state.Snapshots))
        {
            byte[] recipe = DevelopRecipe.Encode(item);
            writer.Write(recipe.Length);
            writer.Write(recipe);
        }
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = revision == 0
            ? "INSERT OR IGNORE INTO develop_history(id,revision,payload,source_path,digest) VALUES($key,1,$payload,$path,$digest)"
            : "UPDATE develop_history SET revision=revision+1, payload=$payload, source_path=COALESCE($path,source_path), digest=COALESCE($digest,digest) WHERE id=$key AND revision=$revision";
        if (revision != 0) command.Parameters.AddWithValue("$revision", revision);
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$payload", buffer.ToArray());
        command.Parameters.AddWithValue("$path", (object?)(sourcePath == null ? null : Path.GetFullPath(sourcePath)) ?? DBNull.Value);
        command.Parameters.AddWithValue("$digest", (object?)digest ?? DBNull.Value);
        if (command.ExecuteNonQuery() != 1) throw new IOException(Ui.Text("其他窗口已更改这张照片的历史。请另存配方。"));
    }
}
