using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Vestige.Imaging;

namespace Vestige.Library;

internal sealed class VestigeBackup(string dataDirectory, Action<string>? afterRestoreComponent = null)
{
    private static readonly string[] Components = [
        "review.db", "develop.db", "processed.db", "processed-settings.json", "photoshop.path", "frame-presets.json"];
    private readonly string root = Path.GetFullPath(dataDirectory);
    private sealed record FileEntry(string Name, string Sha256, long Length, long Records);
    private sealed record Manifest(int Version, DateTimeOffset CreatedAt, FileEntry[] Files);
    internal sealed record Contents(DateTimeOffset CreatedAt, IReadOnlyList<(string Name, long Records, long Bytes)> Files)
    {
        internal string Describe() => string.Join(Environment.NewLine,
            Files.Select(file => Ui.Format($"{file.Name}：{file.Records:N0} 项，{file.Bytes:N0} 字节")));
    }

    internal sealed record Progress(string Operation, string Phase, string? Component, int Completed, int Total);
    internal sealed record RestoreComponent(string Name, long Incoming, long Existing, long Added, long Conflicts);
    internal sealed record RestoreResult(string SafetyArchive, IReadOnlyList<RestoreComponent> Components, bool Merged)
    {
        internal string Describe() => string.Join(Environment.NewLine,
            Components.Select(item => Merged
                ? Ui.Format($"{item.Name}：导入 {item.Added:N0}，冲突/保留 {item.Conflicts:N0}")
                : Ui.Format($"{item.Name}：导入 {item.Added:N0}，替换本机 {item.Existing:N0}")));
    }

    internal static VestigeBackup Local { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vestige"));

    internal string DataDirectory => root;

    internal void Create(string archivePath, CancellationToken cancellationToken = default, Action<Progress>? progress = null)
    {
        using var dataLock = VestigeDataLock.Acquire(root);
        const int total = 6;
        int completed = 0;
        progress?.Invoke(new("导出", "准备备份", null, completed, total));
        string target = Path.GetFullPath(archivePath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string stage = Path.Combine(Path.GetTempPath(), $"vestige-backup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);
        try
        {
            var files = new List<FileEntry>();
            foreach (string name in Components)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(new("导出", "复制数据", name, completed, total));
                string source = Path.Combine(root, name);
                string copy = Path.Combine(stage, name);
                if (File.Exists(source))
                {
                    if (name.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                    {
                        SnapshotDatabase(source, copy);
                        NormalizeDatabase(copy, name);
                    }
                    else File.Copy(source, copy);
                }
                else if (name.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                    CreateEmptyDatabase(name, copy);
                else File.WriteAllText(copy, name == "frame-presets.json" ? "{}" : "");
                files.Add(new(name, Hash(copy), new FileInfo(copy).Length, CountRecords(name, copy)));
                completed++;
                progress?.Invoke(new("导出", "已完成", name, completed, total));
            }
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Invoke(new("导出", "压缩备份", null, completed, total));
            var manifest = new Manifest(1, DateTimeOffset.UtcNow, files.ToArray());
            string stagedArchive = target + $".{Guid.NewGuid():N}.tmp";
            try
            {
                using (var stream = File.Create(stagedArchive))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    foreach (var file in files)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var entry = zip.CreateEntry(file.Name, CompressionLevel.Optimal);
                        using var output = entry.Open();
                        using var input = File.OpenRead(Path.Combine(stage, file.Name));
                        input.CopyTo(output);
                    }
                    var manifestEntry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                    using var manifestStream = manifestEntry.Open();
                    JsonSerializer.Serialize(manifestStream, manifest);
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(stagedArchive, target, overwrite: true);
                progress?.Invoke(new("导出", "备份完成", null, total, total));
            }
            finally { if (File.Exists(stagedArchive)) File.Delete(stagedArchive); }
        }
        finally { Directory.Delete(stage, recursive: true); }
    }

    internal Contents Inspect(string archivePath)
    {
        using var zip = ZipFile.OpenRead(Path.GetFullPath(archivePath));
        if (zip.Entries.Count != Components.Length + 1 ||
            zip.Entries.Select(entry => entry.FullName).Distinct(StringComparer.Ordinal).Count() != zip.Entries.Count ||
            !zip.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).SequenceEqual(
                Components.Append("manifest.json").Order(StringComparer.Ordinal)))
            throw new InvalidDataException(Ui.Text("备份包含缺失、重复或无法识别的文件。"));
        var manifestEntry = zip.GetEntry("manifest.json") ?? throw new InvalidDataException(Ui.Text("备份缺少清单。"));
        if (manifestEntry.Length > 1024 * 1024) throw new InvalidDataException(Ui.Text("备份清单过大。"));
        Manifest manifest;
        using (var input = manifestEntry.Open())
            manifest = JsonSerializer.Deserialize<Manifest>(input) ?? throw new InvalidDataException(Ui.Text("备份清单无法读取。"));
        if (manifest.Version != 1 || manifest.Files is null || manifest.Files.Length != Components.Length ||
            !manifest.Files.Select(file => file.Name).Order(StringComparer.Ordinal).SequenceEqual(Components.Order(StringComparer.Ordinal)))
            throw new InvalidDataException(Ui.Text("备份清单版本或内容无效。"));
        var summary = new List<(string, long, long)>();
        foreach (var file in manifest.Files)
        {
            var entry = zip.GetEntry(file.Name) ?? throw new InvalidDataException(Ui.Format($"备份缺少 {file.Name}。"));
            if (file.Length < 0 || entry.Length != file.Length || file.Records < 0 ||
                file.Sha256 is null || file.Sha256.Length != 64 || file.Name.Contains('/') || file.Name.Contains('\\'))
                throw new InvalidDataException(Ui.Format($"备份文件信息无效：{file.Name}。"));
            using var input = entry.Open();
            if (!string.Equals(Hash(input), file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Ui.Format($"备份文件校验失败：{file.Name}。"));
            summary.Add((file.Name, file.Records, file.Length));
        }
        return new(manifest.CreatedAt, summary);
    }

    internal string Restore(string archivePath, bool merge) => RestoreDetailed(archivePath, merge).SafetyArchive;

    internal RestoreResult RestoreDetailed(string archivePath, bool merge, CancellationToken cancellationToken = default, Action<Progress>? progress = null)
    {
        using var dataLock = VestigeDataLock.Acquire(root);
        const int total = 6;
        int completed = 0;
        progress?.Invoke(new("恢复", "检查备份", null, completed, total));
        cancellationToken.ThrowIfCancellationRequested();
        var contents = Inspect(archivePath);
        Directory.CreateDirectory(root);
        string stage = Path.Combine(root, $".restore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);
        try
        {
            using (var zip = ZipFile.OpenRead(Path.GetFullPath(archivePath)))
                foreach (string name in Components)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    zip.GetEntry(name)!.ExtractToFile(Path.Combine(stage, name));
                    completed++;
                    progress?.Invoke(new("恢复", "准备数据", name, completed, total));
                }
            foreach (string name in Components.Where(name => name.EndsWith(".db", StringComparison.OrdinalIgnoreCase)))
            {
                NormalizeDatabase(Path.Combine(stage, name), name);
                ValidateDatabase(Path.Combine(stage, name), name);
            }
            ValidateJson(Path.Combine(stage, "frame-presets.json"));

            cancellationToken.ThrowIfCancellationRequested();
            string safety = Path.Combine(root, $"Vestige-before-restore-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.vbackup");
            Create(safety, cancellationToken, progress);
            var summaries = new List<RestoreComponent>();
            try
            {
                foreach (string name in Components)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Invoke(new("恢复", merge ? "合并数据" : "覆盖数据", name, completed, total));
                    string incoming = Path.Combine(stage, name);
                    string current = Path.Combine(root, name);
                    long existing = File.Exists(current) ? CountRecords(name, current) : 0;
                    long incomingRecords = CountRecords(name, incoming);
                    if (!merge && name.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                        OverwriteDatabase(current, incoming);
                    else if (!merge)
                    {
                        string replacement = current + $".{Guid.NewGuid():N}.tmp";
                        File.Copy(incoming, replacement, overwrite: false);
                        File.Move(replacement, current, overwrite: true);
                    }
                    else if (name.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                        MergeDatabase(current, incoming, name);
                    else if (name == "frame-presets.json")
                        FramePresets.MergeMissing(current, incoming);
                    else if (!File.Exists(current) || new FileInfo(current).Length == 0)
                        File.Copy(incoming, current, overwrite: true);
                    long after = File.Exists(current) ? CountRecords(name, current) : 0;
                    long added = merge ? Math.Max(0, after - existing) : incomingRecords;
                    long conflicts = merge ? Math.Max(0, incomingRecords - added) : 0;
                    summaries.Add(new(name, incomingRecords, existing, added, conflicts));
                    completed++;
                    progress?.Invoke(new("恢复", "已完成", name, completed, total));
                    afterRestoreComponent?.Invoke(name);
                }
            }
            catch
            {
                using var rollback = ZipFile.OpenRead(safety);
                foreach (string name in Components)
                {
                    string prior = Path.Combine(stage, "rollback-" + name);
                    rollback.GetEntry(name)!.ExtractToFile(prior, overwrite: true);
                    string current = Path.Combine(root, name);
                    if (name.EndsWith(".db", StringComparison.OrdinalIgnoreCase)) OverwriteDatabase(current, prior);
                    else File.Copy(prior, current, overwrite: true);
                }
                throw;
            }
            progress?.Invoke(new("恢复", "恢复完成", null, total, total));
            return new(safety, summaries, merge);
        }
        finally { Directory.Delete(stage, recursive: true); }
    }

    private static void OverwriteDatabase(string current, string incoming)
    {
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = incoming, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = current, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        source.Open(); target.Open(); source.BackupDatabase(target);
    }

    private static void SnapshotDatabase(string source, string target)
    {
        using var input = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        using var output = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = target, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        input.Open(); output.Open(); input.BackupDatabase(output);
    }

    private static void CreateEmptyDatabase(string name, string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = name switch
        {
            "review.db" => "CREATE TABLE review_position(folder TEXT PRIMARY KEY, rows INTEGER NOT NULL, columns INTEGER NOT NULL, filter INTEGER NOT NULL, page INTEGER NOT NULL, image TEXT, include_raw INTEGER NOT NULL DEFAULT 0); CREATE TABLE review_decision(folder TEXT NOT NULL, image TEXT NOT NULL, bytes INTEGER NOT NULL, modified INTEGER NOT NULL, decision INTEGER NOT NULL, PRIMARY KEY(folder,image,bytes,modified));",
            "develop.db" => "CREATE TABLE develop_history(id TEXT PRIMARY KEY, revision INTEGER NOT NULL, payload BLOB NOT NULL, source_path TEXT, digest TEXT);",
            _ => "CREATE TABLE processed_outputs(id INTEGER PRIMARY KEY, source_path TEXT NOT NULL, input_path TEXT NOT NULL, output_path TEXT NOT NULL UNIQUE, kind INTEGER NOT NULL, created_at TEXT NOT NULL);"
        };
        command.ExecuteNonQuery();
    }

    private static long CountRecords(string name, string path)
    {
        if (name.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = name switch { "review.db" => "SELECT (SELECT COUNT(*) FROM review_decision)+(SELECT COUNT(*) FROM review_position)", "develop.db" => "SELECT COUNT(*) FROM develop_history", _ => "SELECT COUNT(*) FROM processed_outputs" };
            return Convert.ToInt64(command.ExecuteScalar());
        }
        if (name == "frame-presets.json")
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.EnumerateObject().Count() : 0;
        }
        return File.Exists(path) && new FileInfo(path).Length > 0 ? 1 : 0;
    }

    private static void NormalizeDatabase(string path, string name)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info($table)";
        command.Parameters.AddWithValue("$table", name switch { "review.db" => "review_position", "develop.db" => "develop_history", _ => "processed_outputs" });
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = command.ExecuteReader()) while (reader.Read()) columns.Add(reader.GetString(0));
        if (name == "review.db" && !columns.Contains("include_raw"))
        { using var migration = db.CreateCommand(); migration.CommandText = "ALTER TABLE review_position ADD COLUMN include_raw INTEGER NOT NULL DEFAULT 0"; migration.ExecuteNonQuery(); }
        if (name == "develop.db")
        {
            if (!columns.Contains("source_path")) { using var migration = db.CreateCommand(); migration.CommandText = "ALTER TABLE develop_history ADD COLUMN source_path TEXT"; migration.ExecuteNonQuery(); }
            if (!columns.Contains("digest")) { using var migration = db.CreateCommand(); migration.CommandText = "ALTER TABLE develop_history ADD COLUMN digest TEXT"; migration.ExecuteNonQuery(); }
        }
        if (name == "processed.db" && !columns.Contains("input_path"))
        { using var migration = db.CreateCommand(); migration.CommandText = "ALTER TABLE processed_outputs ADD COLUMN input_path TEXT NOT NULL DEFAULT ''; UPDATE processed_outputs SET input_path=output_path WHERE input_path=''"; migration.ExecuteNonQuery(); }
    }

    private static void ValidateDatabase(string path, string name)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        db.Open(); using var command = db.CreateCommand(); command.CommandText = "PRAGMA integrity_check";
        if (!string.Equals(Convert.ToString(command.ExecuteScalar()), "ok", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Ui.Format($"{name} 完整性检查失败。"));
        string[] required = name switch
        {
            "review.db" => ["review_position:folder", "review_position:rows", "review_position:columns", "review_position:filter", "review_position:page", "review_position:image", "review_position:include_raw", "review_decision:folder", "review_decision:image", "review_decision:bytes", "review_decision:modified", "review_decision:decision"],
            "develop.db" => ["develop_history:id", "develop_history:revision", "develop_history:payload", "develop_history:source_path", "develop_history:digest"],
            _ => ["processed_outputs:source_path", "processed_outputs:input_path", "processed_outputs:output_path", "processed_outputs:kind", "processed_outputs:created_at"]
        };
        foreach (string column in required)
        {
            string[] pair = column.Split(':');
            command.CommandText = "SELECT COUNT(*) FROM pragma_table_info($table) WHERE name=$column COLLATE NOCASE";
            command.Parameters.Clear(); command.Parameters.AddWithValue("$table", pair[0]); command.Parameters.AddWithValue("$column", pair[1]);
            if (Convert.ToInt32(command.ExecuteScalar()) != 1) throw new InvalidDataException(Ui.Format($"{name} 缺少必要字段 {column}。"));
        }
        command.Parameters.Clear();
        if (name == "review.db") command.CommandText = "SELECT COUNT(*) FROM review_decision WHERE decision NOT BETWEEN 0 AND 2 UNION ALL SELECT COUNT(*) FROM review_position WHERE rows NOT BETWEEN 1 AND 5 OR columns NOT BETWEEN 1 AND 6 OR filter NOT BETWEEN 0 AND 3 OR page < 0";
        else if (name == "processed.db") command.CommandText = "SELECT COUNT(*) FROM processed_outputs WHERE kind NOT BETWEEN 0 AND 1 OR source_path='' OR input_path='' OR output_path=''";
        else command.CommandText = "SELECT COUNT(*) FROM develop_history WHERE revision < 1 OR length(payload) < 4 OR (digest IS NOT NULL AND length(digest) <> 64)";
        using var rows = command.ExecuteReader();
        while (rows.Read()) if (rows.GetInt64(0) != 0) throw new InvalidDataException(Ui.Format($"{name} 包含无效记录。"));
    }

    private static void MergeDatabase(string current, string imported, string name)
    {
        if (!File.Exists(current)) { File.Copy(imported, current); return; }
        NormalizeDatabase(current, name);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = current, Pooling = false }.ToString());
        db.Open();
        using (var attach = db.CreateCommand()) { attach.CommandText = "ATTACH DATABASE $path AS imported"; attach.Parameters.AddWithValue("$path", imported); attach.ExecuteNonQuery(); }
        try
        {
            using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.CommandText = name switch
            {
                "review.db" => "INSERT OR IGNORE INTO review_position(folder,rows,columns,filter,page,image,include_raw) SELECT folder,rows,columns,filter,page,image,include_raw FROM imported.review_position; INSERT OR IGNORE INTO review_decision(folder,image,bytes,modified,decision) SELECT folder,image,bytes,modified,decision FROM imported.review_decision;",
                // History identity includes both the normalized source path and content digest.
                // Equal bytes at different paths are distinct photos and must remain separate;
                // only an exact identity collision should preserve the local history.
                "develop.db" => "INSERT INTO develop_history(id,revision,payload,source_path,digest) SELECT i.id,i.revision,i.payload,i.source_path,i.digest FROM imported.develop_history i WHERE NOT EXISTS(SELECT 1 FROM develop_history d WHERE d.id=i.id);",
                _ => "INSERT OR IGNORE INTO processed_outputs(source_path,input_path,output_path,kind,created_at) SELECT source_path,input_path,output_path,kind,created_at FROM imported.processed_outputs;"
            };
            command.ExecuteNonQuery(); transaction.Commit();
        }
        finally { using var detach = db.CreateCommand(); detach.CommandText = "DETACH DATABASE imported"; detach.ExecuteNonQuery(); }
    }

    private static void ValidateJson(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException(Ui.Text("装裱预设格式无效。"));
    }

    private static string Hash(string path) { using var input = File.OpenRead(path); return Hash(input); }
    private static string Hash(Stream input) => Convert.ToHexString(SHA256.HashData(input));
}
