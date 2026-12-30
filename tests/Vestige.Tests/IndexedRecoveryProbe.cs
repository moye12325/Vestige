using Vestige.Library;

namespace Vestige.Tests;

// Isolated B9 comparison. No persistence, source decoding, or changes to the recovery entry point.
internal static class IndexedRecoveryProbe
{
    internal static PhotoBatch Rebuild(PhotoTaskRecord task,
        Func<PhotoFile, int, CancellationToken, Task<BatchOutput>> process)
    {
        var snapshots = new PhotoBatch.ItemSnapshot[task.Items.Length];
        for (int i = 0; i < snapshots.Length; i++)
        {
            var item = task.Items[i];
            var file = new PhotoFile(item.RelativePath, item.FullPath, item.Length, item.ModifiedTicks);
            string? invalid = item.Status is "pending" or "failed" ? CheckSource(item) : null;
            snapshots[i] = new(file, item.Status == "skipped" || invalid != null,
                item.Status == "succeeded" ? new BatchOutput(item.OutputPath, item.Warning) : null,
                invalid ?? item.Error);
        }
        var batch = new PhotoBatch(snapshots.Select(item => item.File), process);
        // Restore builds an OrdinalIgnoreCase dictionary and rejects duplicate paths.
        batch.Restore(snapshots);
        return batch;
    }

    private static string? CheckSource(PhotoTaskItem item)
    {
        try
        {
            var info = new FileInfo(item.FullPath);
            if (!info.Exists) return Ui.Text("源文件已不存在，已跳过。");
            if (info.Length != item.Length || info.LastWriteTimeUtc.Ticks != item.ModifiedTicks)
                return Ui.Text("源文件在任务中断后发生变化，已跳过。");
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { return Ui.Format($"无法核对源文件，已跳过：{error.Message}"); }
    }

    internal static PhotoTaskRecord Capture(PhotoTaskRecord task, PhotoBatch batch)
    {
        var saved = Index(task);
        return Project(task, batch.Snapshot(), saved);
    }

    internal static Dictionary<string, PhotoTaskItem> Index(PhotoTaskRecord task) =>
        task.Items.ToDictionary(item => item.FullPath, StringComparer.OrdinalIgnoreCase);

    internal static PhotoTaskRecord Project(PhotoTaskRecord task, PhotoBatch.ItemSnapshot[] states,
        Dictionary<string, PhotoTaskItem> saved)
    {
        var items = states.Select(item => ProjectItem(item, saved.GetValueOrDefault(item.File.FullPath))).ToArray();
        return task with { UpdatedAt = DateTimeOffset.UtcNow, Items = items };
    }

    internal static PhotoTaskItem ProjectItem(PhotoBatch.ItemSnapshot item, PhotoTaskItem? prior)
    {
        var file = item.File;
        return new PhotoTaskItem(file.RelativePath, file.FullPath, file.Length, file.ModifiedTicks,
            item.Skipped ? "skipped" : item.Output != null ? "succeeded" : item.Error != null ? "failed" : "pending",
            item.Output?.Path ?? prior?.OutputPath, item.Error, item.Output?.Warning, prior?.SourceDigest);
    }
}
