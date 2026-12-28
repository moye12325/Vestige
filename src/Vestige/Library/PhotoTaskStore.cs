using System.IO;
using System.Text.Json;
using System.Security.Cryptography;
using Vestige.Imaging;

namespace Vestige.Library;

internal sealed record PhotoTaskItem(
    string RelativePath,
    string FullPath,
    long Length,
    long ModifiedTicks,
    string Status,
    string? OutputPath = null,
    string? Error = null,
    string? Warning = null,
    string? SourceDigest = null);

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

    internal static string DefaultDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vestige", "tasks");

    internal PhotoTaskStore() : this(DefaultDirectory) { }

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

internal static class PhotoTaskFingerprint
{
    internal static async Task<string> ComputeAsync(string path, CancellationToken token)
    {
        var before = new FileInfo(path);
        before.Refresh();
        if (!before.Exists) throw new FileNotFoundException("源文件不存在。", path);
        long length = before.Length, modified = before.LastWriteTimeUtc.Ticks;
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        string digest = Convert.ToHexString(await SHA256.HashDataAsync(input, token));
        var after = new FileInfo(path);
        after.Refresh();
        if (!after.Exists || after.Length != length || after.LastWriteTimeUtc.Ticks != modified)
            throw new IOException("计算任务摘要期间源文件发生变化。");
        return digest;
    }
}

internal static class PhotoTaskRecovery
{
    internal static PhotoBatch Rebuild(PhotoTaskRecord task,
        Func<PhotoFile, int, CancellationToken, Task<BatchOutput>> process)
    {
        var saved = task.Items.ToDictionary(item => item.FullPath, StringComparer.OrdinalIgnoreCase);
        var files = task.Items.Select(item => new PhotoFile(item.RelativePath, item.FullPath,
            item.Length, item.ModifiedTicks)).ToArray();
        var invalid = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (PhotoTaskItem item in task.Items.Where(item => item.Status is "pending" or "failed"))
        {
            try
            {
                var info = new FileInfo(item.FullPath);
                if (!info.Exists) invalid[item.FullPath] = "源文件已不存在，已跳过。";
                else if (info.Length != item.Length || info.LastWriteTimeUtc.Ticks != item.ModifiedTicks)
                    invalid[item.FullPath] = "源文件在任务中断后发生变化，已跳过。";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            { invalid[item.FullPath] = $"无法核对源文件，已跳过：{error.Message}"; }
        }

        var batch = new PhotoBatch(files, process, file => saved[file.FullPath].Status == "skipped" ||
            invalid.ContainsKey(file.FullPath));
        batch.Restore(task.Items.Select(item => new PhotoBatch.ItemSnapshot(
            files.Single(file => string.Equals(file.FullPath, item.FullPath, StringComparison.OrdinalIgnoreCase)),
            item.Status == "skipped" || invalid.ContainsKey(item.FullPath),
            item.Status == "succeeded" ? new BatchOutput(item.OutputPath, item.Warning) : null,
            invalid.GetValueOrDefault(item.FullPath) ?? item.Error)));
        return batch;
    }

    internal static PhotoTaskRecord Capture(PhotoTaskRecord task, PhotoBatch batch)
    {
        var saved = task.Items.ToDictionary(item => item.FullPath, StringComparer.OrdinalIgnoreCase);
        var sourceDigests = saved.ToDictionary(item => item.Key, item => item.Value.SourceDigest,
            StringComparer.OrdinalIgnoreCase);
        var items = batch.Snapshot().Select(item => new PhotoTaskItem(
            item.File.RelativePath, item.File.FullPath, item.File.Length, item.File.ModifiedTicks,
            item.Skipped ? "skipped" : item.Output != null ? "succeeded" : item.Error != null ? "failed" : "pending",
            item.Output?.Path ?? saved.GetValueOrDefault(item.File.FullPath)?.OutputPath,
            item.Error, item.Output?.Warning, sourceDigests.GetValueOrDefault(item.File.FullPath))).ToArray();
        return task with { UpdatedAt = DateTimeOffset.UtcNow, Items = items };
    }

    internal static async Task<PhotoBatch> ResumeAsync(PhotoTaskRecord task, PhotoTaskStore store,
        Action<TaskProgress> progress, CancellationToken token, ProcessedLibrary? library = null,
        DevelopArchive? archive = null)
    {
        library ??= ProcessedLibrary.Local;
        var plan = task.Operation == "批量调色导出" ? DevelopExportPlan.Read(task) : null;
        using var payload = plan == null ? JsonDocument.Parse(task.Payload) : null;
        var root = payload?.RootElement ?? default;
        TaskProgress? current = null;
        Func<PhotoFile, int, CancellationToken, string?, Task<BatchOutput>> process;
        if (task.Operation is "批量调色同步" or "批量调色导出")
        {
            var batch = new DevelopBatch(archive ?? DevelopArchive.Local);
            if (plan == null)
            {
                if (!root.GetProperty("Sync").GetBoolean()) throw new InvalidDataException("调色任务类型不匹配。");
                SyncGroup groups = (SyncGroup)root.GetProperty("Groups").GetInt32();
                using var recipe = new MemoryStream(Convert.FromBase64String(root.GetProperty("Settings").GetString()!));
                DevelopSettings settings = DevelopRecipe.Decode(recipe);
                process = async (file, _, cancellation, _) =>
                {
                    await batch.SyncAsync(file, settings, groups, cancellation);
                    return new BatchOutput();
                };
            }
            else process = async (file, _, cancellation, preferredOutputPath) =>
            {
                var itemProgress = current;
                string? warning = null;
                string output = await batch.ExportAsync(file, task.OutputDirectory!, cancellation,
                    jpeg: plan.Jpeg, managed: true, preferredOutputPath: preferredOutputPath, library: library,
                    expectedKey: DevelopArchive.Key(file.FullPath, task.Items.Single(item => item.FullPath == file.FullPath).SourceDigest!),
                    frozenSettings: plan.Get(file.FullPath),
                    warning: message => warning = message,
                    progress: phase =>
                    {
                        if (itemProgress != null) progress(itemProgress with { Phase = phase });
                    });
                return new BatchOutput(output, warning);
            };
        }
        else if (task.Operation == "批量装裱导出")
        {
            bool jpeg = root.GetProperty("Jpeg").GetBoolean();
            FrameStyle style = root.GetProperty("Style").Deserialize<FrameStyle>()
                ?? throw new InvalidDataException("装裱任务样式记录无效，请重新创建任务。");
            if (root.TryGetProperty("MarkPng", out JsonElement markElement) && markElement.ValueKind == JsonValueKind.String &&
                markElement.GetString() is { Length: > 0 } encodedMark)
            {
                byte[] markBytes = Convert.FromBase64String(encodedMark);
                using var markStream = new MemoryStream(markBytes, writable: false);
                style = style with { Mark = FrameMark.Decode(markStream) };
            }
            string directory = root.GetProperty("Folder").GetString() ?? task.OutputDirectory
                ?? throw new InvalidDataException("装裱任务缺少输出目录。");
            var save = new ManagedPhotoSave(library);
            process = async (file, number, cancellation, preferredOutputPath) =>
            {
                string name = Path.GetFileName(preferredOutputPath ?? FrameExport.ManagedDestination(file, directory, jpeg, library));
                var result = await save.SaveAsync(directory, file.FullPath, ProcessedKind.Frame, name,
                    (target, saveToken) => FrameExport.SaveToAsync(file, style with { Number = number },
                        target, saveToken), cancellation, preferredOutputPath);
                return new BatchOutput(result.Path, result.Warning);
            };
        }
        else throw new InvalidDataException($"不支持恢复此类任务：{task.Operation}");

        PhotoTaskRecord durableTask = await ReconcilePublishedOutputsAsync(task, store, token, library);
        Func<PhotoFile, int, CancellationToken, string?, Task<BatchOutput>> operation = process;
        process = async (file, number, cancellation, preferredOutputPath) =>
        {
            string digest = await PhotoTaskFingerprint.ComputeAsync(file.FullPath, cancellation);
            PhotoTaskItem item = durableTask.Items.Single(item =>
                string.Equals(item.FullPath, file.FullPath, StringComparison.OrdinalIgnoreCase));
            string? expected = item.SourceDigest;
            if (expected != null && !string.Equals(expected, digest, StringComparison.Ordinal))
                throw new IOException("源文件内容在任务中断后发生变化，已停止处理此项。");
            // A confirmed publication was already taken out of the work queue by reconciliation.
            // Never retry an occupied reservation as a fresh export, including on later restarts.
            if (task.Operation is "批量调色导出" or "批量装裱导出" && File.Exists(item.OutputPath))
                throw new IOException("预留输出已存在，无法确认属于本任务。请核对成片和索引后另选目标。");
            string? target = preferredOutputPath;
            if (plan != null && target == null)
            {
                target = item.OutputPath ?? ManagedPhotoSave.PlanTarget(task.OutputDirectory!, file.FullPath,
                    ProcessedKind.Develop, DevelopExport.Name(file, plan.Jpeg), library);
            }
            else if (task.Operation == "批量装裱导出" && target == null)
            {
                bool jpeg = root.GetProperty("Jpeg").GetBoolean();
                string directory = root.GetProperty("Folder").GetString() ?? task.OutputDirectory
                    ?? throw new InvalidDataException("装裱任务缺少输出目录。");
                target = item.OutputPath ?? FrameExport.ManagedDestination(file, directory, jpeg, library);
            }
            if (item.OutputPath != target || expected == null)
            {
                var items = durableTask.Items.Select(saved => saved == item
                    ? saved with { OutputPath = target, SourceDigest = digest } : saved).ToArray();
                durableTask = durableTask with { UpdatedAt = DateTimeOffset.UtcNow, Items = items };
                store.Save(durableTask);
            }
            return await operation(file, number, cancellation, target);
        };

        PhotoBatch recovered = Rebuild(durableTask, (file, number, cancellation) =>
            process(file, number, cancellation, null));
        await recovered.RunWithProgressAsync(token, task.Operation, task.OutputDirectory, update =>
        {
            current = update;
            if (update.Phase == "项目已完成")
            {
                // Plan the next output from the latest committed results, not the startup snapshot.
                durableTask = Capture(durableTask, recovered);
                store.Save(durableTask);
            }
            progress(update);
        });
        store.Save(Capture(durableTask, recovered));
        return recovered;
    }

    internal static async Task<PhotoTaskRecord> ReconcilePublishedOutputsAsync(PhotoTaskRecord task,
        PhotoTaskStore store, CancellationToken token, ProcessedLibrary? library = null)
    {
        library ??= ProcessedLibrary.Local;
        // Neither a matching source nor an existing catalog row proves which edit was published.
        if (task.Operation == "批量调色导出") return task;
        var items = task.Items.ToArray();
        bool changed = false;
        foreach (int index in Enumerable.Range(0, items.Length))
        {
            PhotoTaskItem item = items[index];
            if (item.Status != "pending" || string.IsNullOrWhiteSpace(item.OutputPath) ||
                !File.Exists(item.OutputPath)) continue;
            token.ThrowIfCancellationRequested();
            if (new FileInfo(item.OutputPath).Length <= 0) continue;
            if (item.SourceDigest != null)
            {
                string current = await PhotoTaskFingerprint.ComputeAsync(item.FullPath, token);
                if (!string.Equals(current, item.SourceDigest, StringComparison.Ordinal)) continue;
            }
            ProcessedKind? kind = task.Operation switch
            {
                "批量装裱导出" => ProcessedKind.Frame,
                _ => null
            };
            if (kind is { } processedKind)
            {
                try
                {
                    if (!library.TryRegisterRecovered(item.FullPath, item.OutputPath, processedKind)) continue;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
                {
                    // Unknown ownership is not a successful save. Fail this item, not the whole batch.
                    continue;
                }
            }
            items[index] = item with { Status = "succeeded", Error = null };
            changed = true;
        }
        if (!changed) return task;
        var reconciled = task with { UpdatedAt = DateTimeOffset.UtcNow, Items = items };
        store.Save(reconciled);
        return reconciled;
    }
}
