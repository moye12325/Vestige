using System.IO;
using System.Text.Json;

namespace Vestige.Library;

internal sealed record PhotoTaskItem(
    string RelativePath,
    string FullPath,
    long Length,
    long ModifiedTicks,
    string Status,
    string? OutputPath = null,
    string? Error = null,
    string? Warning = null);

internal sealed record PhotoTaskRecord(
    string Id,
    string Operation,
    string? OutputDirectory,
    string Payload,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    PhotoTaskItem[] Items)
{
    internal bool Pending => Items.Any(item => item.Status is "pending" or "failed");
}

internal sealed class PhotoTaskStore(string directory)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string root = Path.GetFullPath(directory);
    private readonly Lock gate = new();

    internal PhotoTaskStore() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vestige", "tasks")) { }

    internal string DirectoryPath => root;

    internal void Save(PhotoTaskRecord task)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(task.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(task.Operation);
        if (task.Id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("任务编号包含无效字符。", nameof(task));
        Directory.CreateDirectory(root);
        string target = Path.Combine(root, task.Id + ".json");
        string pending = target + $".{Guid.NewGuid():N}.tmp";
        lock (gate)
        {
            try
            {
                if (File.Exists(target))
                {
                    try
                    {
                        using var previous = File.OpenRead(target);
                        if (JsonSerializer.Deserialize<PhotoTaskRecord>(previous, Options) is { } existing &&
                            string.Equals(existing.Id, task.Id, StringComparison.Ordinal))
                            task = task with { CreatedAt = existing.CreatedAt };
                    }
                    catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { }
                }
                using (var output = File.Create(pending)) JsonSerializer.Serialize(output, task, Options);
                File.Move(pending, target, overwrite: true);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
    }

    internal PhotoTaskRecord[] LoadPending()
    {
        if (!Directory.Exists(root)) return [];
        var tasks = new List<PhotoTaskRecord>();
        foreach (string path in Directory.EnumerateFiles(root, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                using var input = File.OpenRead(path);
                if (JsonSerializer.Deserialize<PhotoTaskRecord>(input, Options) is { Pending: true } task)
                    tasks.Add(task);
            }
            catch (IOException) { }
            catch (JsonException) { }
            catch (UnauthorizedAccessException) { }
        }
        return tasks.OrderByDescending(task => task.UpdatedAt).ToArray();
    }

    internal void Remove(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        string path = Path.Combine(root, id + ".json");
        lock (gate)
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
