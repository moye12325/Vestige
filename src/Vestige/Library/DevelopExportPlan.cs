using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Vestige.Imaging;

namespace Vestige.Library;

// A snapshot of editing intent, not proof that a file at a reserved path was published.
internal sealed class DevelopExportPlan
{
    private sealed record Entry(string Path, long Length, long Ticks, string? Digest, byte[]? Recipe);
    private sealed record Snapshot(int Version, string Id, string Directory, bool Jpeg, Entry[] Entries);
    private sealed record Envelope(byte[] ExportPlan, string Checksum);
    private readonly Dictionary<string, DevelopSettings> edits = new(StringComparer.OrdinalIgnoreCase);
    private DevelopExportPlan(bool jpeg) => Jpeg = jpeg;
    internal bool Jpeg { get; }
    internal DevelopSettings Get(string fullPath) => edits.TryGetValue(fullPath, out var value) ? value : throw Invalid();
    private static InvalidDataException Invalid() => new(Ui.Text("无法确认逐张调色配方，请保留已完成的成片并重新创建导出任务。"));

    internal static bool IsLegacy(PhotoTaskRecord task)
    {
        if (task.Operation != "批量调色导出") return false;
        try
        {
            using var json = JsonDocument.Parse(task.Payload);
            var root = json.RootElement;
            return root.ValueKind == JsonValueKind.Object && !root.TryGetProperty("ExportPlan", out _) &&
                !root.TryGetProperty("Checksum", out _) &&
                root.TryGetProperty("Sync", out var sync) && sync.ValueKind == JsonValueKind.False &&
                root.TryGetProperty("Jpeg", out var format) && format.ValueKind is JsonValueKind.True or JsonValueKind.False &&
                root.TryGetProperty("Settings", out var recipe) && recipe.ValueKind == JsonValueKind.String;
        }
        catch (JsonException) { return false; }
    }

    // Called before the first render, or after explicit consent to rebuild unfinished legacy items.
    internal static Task<PhotoTaskRecord> FreezeAsync(PhotoTaskRecord task, DevelopArchive archive,
        CancellationToken token) => Task.Run(async () =>
    {
        if (!IsLegacy(task) || string.IsNullOrWhiteSpace(task.OutputDirectory)) throw Invalid();
        using var json = JsonDocument.Parse(task.Payload);
        bool jpeg = json.RootElement.GetProperty("Jpeg").GetBoolean();
        var items = task.Items.ToArray();
        var entries = new Entry[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var item = items[i];
            byte[]? recipe = null;
            if (item.Status is "pending" or "failed")
            {
                var info = new FileInfo(item.FullPath);
                if (!info.Exists || info.Length != item.Length || info.LastWriteTimeUtc.Ticks != item.ModifiedTicks)
                    throw new IOException(Ui.Format($"{info.Name} 已不存在或发生变化，请重新选择照片。"));
                string digest = await PhotoTaskFingerprint.ComputeAsync(item.FullPath, token);
                if (item.SourceDigest != null && item.SourceDigest != digest)
                    throw new IOException(Ui.Format($"{info.Name} 的内容已变化，请重新选择照片。"));
                items[i] = item = item with { SourceDigest = digest };
                var current = archive.Load(DevelopArchive.Key(item.FullPath, digest))?.State.Current;
                recipe = DevelopRecipe.Encode(current ?? new DevelopSettings());
            }
            entries[i] = new(item.FullPath, item.Length, item.ModifiedTicks, item.SourceDigest, recipe);
        }
        token.ThrowIfCancellationRequested();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Snapshot(1, task.Id, task.OutputDirectory, jpeg, entries));
        var payload = JsonSerializer.Serialize(new Envelope(bytes, Convert.ToHexString(SHA256.HashData(bytes))));
        return task with { Items = items, Payload = payload, UpdatedAt = DateTimeOffset.UtcNow };
    }, token);

    internal static DevelopExportPlan Read(PhotoTaskRecord task)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<Envelope>(task.Payload);
            if (task.Operation != "批量调色导出" || saved is not { ExportPlan.Length: > 0 } ||
                saved.Checksum != Convert.ToHexString(SHA256.HashData(saved.ExportPlan))) throw Invalid();
            var plan = JsonSerializer.Deserialize<Snapshot>(saved.ExportPlan);
            if (plan is not { Version: 1, Entries.Length: > 0 } || plan.Id != task.Id ||
                !Path.IsPathFullyQualified(plan.Directory) || plan.Directory != task.OutputDirectory ||
                plan.Entries.Length != task.Items.Length) throw Invalid();
            var result = new DevelopExportPlan(plan.Jpeg);
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < task.Items.Length; i++)
            {
                var item = task.Items[i];
                var entry = plan.Entries[i];
                if (entry == null || entry.Path != item.FullPath || !paths.Add(entry.Path) ||
                    entry.Digest != item.SourceDigest || entry.Length != item.Length || entry.Ticks != item.ModifiedTicks)
                    throw Invalid();
                if (item.Status is "succeeded" or "skipped") continue;
                if (item.Status is not ("pending" or "failed") || entry.Digest == null || entry.Recipe == null) throw Invalid();
                // Progress reserves the name later, but may not change the format or output root.
                if (item.OutputPath is { } target)
                {
                    if (!Path.IsPathFullyQualified(target) || (plan.Jpeg
                        ? !RawFileAssociations.IsJpeg(Path.GetExtension(target)) : !PhotoExport.IsPng(target))) throw Invalid();
                    string relative = Path.GetRelativePath(plan.Directory, target);
                    if (Path.IsPathRooted(relative) || relative is "." or ".." ||
                        relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw Invalid();
                }
                using var input = new MemoryStream(entry.Recipe, writable: false);
                result.edits.Add(entry.Path, DevelopRecipe.Decode(input));
            }
            return result;
        }
        catch (JsonException error) { throw new InvalidDataException(Ui.Text("批量调色导出计划损坏，无法继续。"), error); }
    }
}
