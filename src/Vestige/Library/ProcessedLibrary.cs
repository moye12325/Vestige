using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Vestige.Library;

internal enum ProcessedKind
{
    Develop,
    Frame
}

internal sealed record ProcessedOutput(string SourcePath, string InputPath, string OutputPath, ProcessedKind Kind, DateTimeOffset CreatedAt);

internal sealed class ProcessedLibrarySettings
{
    private readonly string path;
    private readonly string defaultRoot;
    private readonly Lock gate = new();
    private sealed record SettingsDocument(int Version, string Root);

    internal static ProcessedLibrarySettings Local { get; set; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vestige", "processed-settings.json"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify), "Vestige"));

    internal ProcessedLibrarySettings(string path, string defaultRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultRoot);
        this.path = Path.GetFullPath(path);
        this.defaultRoot = Path.GetFullPath(defaultRoot);
    }

    internal string Root
    {
        get
        {
            lock (gate)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        var document = JsonSerializer.Deserialize<SettingsDocument>(File.ReadAllText(path));
                        if (document is { Version: 1 } && !string.IsNullOrWhiteSpace(document.Root))
                            return Path.GetFullPath(document.Root);
                    }
                }
                catch (IOException) { }
                catch (JsonException) { }
                catch (UnauthorizedAccessException) { }
                return defaultRoot;
            }
        }
    }

    internal event Action<string>? RootChanged;

    internal void SetRoot(string root)
    {
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(path)!);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string full = Path.GetFullPath(root.Trim());
        lock (gate)
        {
            string directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);
            string pending = Path.Combine(directory, $".processed-{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(pending, JsonSerializer.Serialize(new SettingsDocument(1, full)));
                File.Move(pending, path, overwrite: true);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
        RootChanged?.Invoke(full);
    }
}

internal sealed class ProcessedLibrary
{
    private readonly string databasePath;
    private static readonly Lock InitializationGate = new();
    private bool initialized;

    internal static ProcessedLibrary Local { get; set; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vestige", "processed.db"));

    internal ProcessedLibrary(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        this.databasePath = Path.GetFullPath(databasePath);
    }

    internal static string SourceFolderName(string sourcePath)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(sourcePath))!;
        string name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(name)) name = "照片";
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        string safe = string.Concat(name.Select(character => invalid.Contains(character) || char.IsControl(character) ? '_' : character)).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(safe)) safe = "照片";
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())))[..8];
        return $"{safe} [{key}]";
    }

    internal static string OutputName(string sourcePath, ProcessedKind kind, string fileName)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string extension = Path.GetExtension(fileName);
        string sourceExtension = Path.GetExtension(sourcePath);
        if (RawFormats.Supports(sourceExtension))
        {
            string tag = "-" + sourceExtension[1..].ToUpperInvariant();
            if (!stem.Contains(tag + "-", StringComparison.OrdinalIgnoreCase))
            {
                string suffix = kind == ProcessedKind.Develop ? "-调色" : "-装裱";
                if (stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) stem = stem[..^suffix.Length] + tag + suffix;
                else stem += tag;
            }
        }
        string expected = kind == ProcessedKind.Develop ? "-调色" : "-装裱";
        if (!stem.EndsWith(expected, StringComparison.OrdinalIgnoreCase)) stem += expected;
        return stem + extension;
    }
    internal static string Destination(string root, string sourcePath, ProcessedKind kind, string fileName, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (kind is not (ProcessedKind.Develop or ProcessedKind.Frame)) throw new ArgumentOutOfRangeException(nameof(kind));
        fileName = OutputName(sourcePath, kind, fileName);
        string safeName = Path.GetFileNameWithoutExtension(fileName);
        string safeExtension = extension.StartsWith('.') ? extension : "." + extension;
        if (safeName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || safeExtension.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("输出文件名包含无效字符。", nameof(fileName));
        string type = kind == ProcessedKind.Develop ? "调色" : "装裱";
        return Path.Combine(Path.GetFullPath(root), SourceFolderName(sourcePath), type, safeName + safeExtension);
    }

    // Recovery has not just written this file. It must never take ownership from another export.
    internal bool TryRegisterRecovered(string inputPath, string outputPath, ProcessedKind kind)
    {
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(databasePath)!);
        string input = Path.GetFullPath(inputPath), output = Path.GetFullPath(outputPath);
        string source = ResolveSource(input);
        using var db = Open();
        // SQLite NOCASE folds ASCII only. Match Windows paths, including non-ASCII file names.
        db.CreateCollation("VESTIGE_PATH", StringComparer.OrdinalIgnoreCase.Compare);
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT source_path, input_path, kind FROM processed_outputs
            WHERE output_path = $output COLLATE VESTIGE_PATH;
            """;
        command.Parameters.AddWithValue("$output", output);
        using (var rows = command.ExecuteReader())
        {
            if (rows.Read())
                return string.Equals(rows.GetString(0), source, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(rows.GetString(1), input, StringComparison.OrdinalIgnoreCase) &&
                    rows.GetInt32(2) == (int)kind && !rows.Read();
        }
        command.CommandText = """
            INSERT INTO processed_outputs(source_path, input_path, output_path, kind, created_at)
            VALUES ($source, $input, $output, $kind, $created);
            """;
        command.Parameters.AddWithValue("$source", source);
        command.Parameters.AddWithValue("$input", input);
        command.Parameters.AddWithValue("$kind", (int)kind);
        command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }

    internal void Register(string sourcePath, string outputPath, ProcessedKind kind, DateTimeOffset? createdAt = null) =>
        Register(sourcePath, outputPath, outputPath, kind, createdAt);

    internal void Register(string sourcePath, string inputPath, string outputPath, ProcessedKind kind, DateTimeOffset? createdAt = null)
    {
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(databasePath)!);
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO processed_outputs(source_path, input_path, output_path, kind, created_at)
            VALUES ($source, $input, $output, $kind, $created)
            ON CONFLICT(output_path) DO UPDATE SET source_path=excluded.source_path, input_path=excluded.input_path, kind=excluded.kind, created_at=excluded.created_at;
            """;
        command.Parameters.AddWithValue("$source", ResolveSource(sourcePath));
        command.Parameters.AddWithValue("$input", Path.GetFullPath(inputPath));
        command.Parameters.AddWithValue("$output", Path.GetFullPath(outputPath));
        command.Parameters.AddWithValue("$kind", (int)kind);
        command.Parameters.AddWithValue("$created", (createdAt ?? DateTimeOffset.UtcNow).ToString("O"));
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<ProcessedOutput> Search(string? query, ProcessedKind? kind)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT source_path, input_path, output_path, kind, created_at FROM processed_outputs
            WHERE ($query IS NULL OR source_path LIKE $query ESCAPE '\' OR input_path LIKE $query ESCAPE '\' OR output_path LIKE $query ESCAPE '\')
              AND ($kind IS NULL OR kind=$kind)
            ORDER BY created_at DESC, output_path COLLATE NOCASE;
            """;
        string? term = string.IsNullOrWhiteSpace(query) ? null : "%" + query.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        command.Parameters.AddWithValue("$query", (object?)term ?? DBNull.Value);
        command.Parameters.AddWithValue("$kind", kind.HasValue ? (object)(int)kind.Value : DBNull.Value);
        var results = new List<ProcessedOutput>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) results.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), (ProcessedKind)reader.GetInt32(3),
            DateTimeOffset.Parse(reader.GetString(4), System.Globalization.CultureInfo.InvariantCulture)));
        return results;
    }


    internal int CountAll()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM processed_outputs";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    internal int RemoveMissing()
    {
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(databasePath)!);
        using var db = Open();
        var missing = new List<string>();
        using (var query = db.CreateCommand())
        {
            query.CommandText = "SELECT output_path FROM processed_outputs";
            using var reader = query.ExecuteReader();
            while (reader.Read())
            {
                string output = reader.GetString(0);
                if (!File.Exists(output))
                    missing.Add(output);
            }
        }
        if (missing.Count == 0) return 0;
        using var tx = db.BeginTransaction();
        using var delete = db.CreateCommand();
        delete.Transaction = tx;
        delete.CommandText = "DELETE FROM processed_outputs WHERE output_path=$path";
        var param = delete.CreateParameter();
        param.ParameterName = "$path";
        delete.Parameters.Add(param);
        int removed = 0;
        foreach (string path in missing)
        {
            param.Value = path;
            removed += delete.ExecuteNonQuery();
        }
        tx.Commit();
        return removed;
    }

    internal string? ParentShootFolder(string sourcePath)
    {
        string source = Path.GetFullPath(sourcePath);
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT source_path FROM processed_outputs WHERE output_path=$path";
        command.Parameters.AddWithValue("$path", source);
        string? prior = command.ExecuteScalar() as string;
        return prior == null ? null : Path.GetDirectoryName(Path.GetFullPath(prior));
    }

    internal string ResolveSource(string path)
    {
        string current = Path.GetFullPath(path);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int depth = 0; depth < 32 && visited.Add(current); depth++)
        {
            using var db = Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT source_path FROM processed_outputs WHERE output_path=$path";
            command.Parameters.AddWithValue("$path", current);
            string? source = command.ExecuteScalar() as string;
            if (source == null) break;
            current = Path.GetFullPath(source);
        }
        return current;
    }

    private SqliteConnection Open()
    {
        string directory = Path.GetDirectoryName(databasePath)!;
        Directory.CreateDirectory(directory);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false, DefaultTimeout = 2 }.ToString());
        try
        {
            db.Open();
            lock (InitializationGate)
            {
                if (!initialized)
                {
                    using var init = db.CreateCommand();
                    init.CommandText = """
                        CREATE TABLE IF NOT EXISTS processed_outputs (
                            id INTEGER PRIMARY KEY,
                            source_path TEXT NOT NULL,
                            input_path TEXT NOT NULL,
                            output_path TEXT NOT NULL UNIQUE,
                            kind INTEGER NOT NULL CHECK(kind IN (0, 1)),
                            created_at TEXT NOT NULL
                        );
                        CREATE INDEX IF NOT EXISTS processed_outputs_created ON processed_outputs(created_at DESC);
                        """;
                    init.ExecuteNonQuery();
                    using var columns = db.CreateCommand();
                    columns.CommandText = "PRAGMA table_info(processed_outputs)";
                    using var reader = columns.ExecuteReader();
                    bool hasInputPath = false;
                    while (reader.Read()) if (reader.GetString(1) == "input_path") hasInputPath = true;
                    reader.Close();
                    if (!hasInputPath)
                    {
                        using var migration = db.CreateCommand();
                        migration.CommandText = "ALTER TABLE processed_outputs ADD COLUMN input_path TEXT NOT NULL DEFAULT ''; UPDATE processed_outputs SET input_path=output_path";
                        migration.ExecuteNonQuery();
                    }
                    initialized = true;
                }
            }
            return db;
        }
        catch { db.Dispose(); throw; }
    }
}
