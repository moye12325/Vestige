namespace Vestige.Library;

internal sealed record BatchOutput(string? Path = null, string? Warning = null);

// One window, one immutable selection. The original ordinal is also the number printed on a frame.
internal sealed class PhotoBatch
{
    internal sealed record ItemSnapshot(PhotoFile File, bool Skipped, BatchOutput? Output, string? Error);

    private sealed class Item(PhotoFile file, int number, bool skip)
    {
        public PhotoFile File { get; } = file;
        public int Number { get; } = number;
        public bool Skip { get; set; } = skip;
        public BatchOutput? Output { get; set; }
        public string? Error { get; set; }
        public bool NeedsWork => !Skip && Output == null;

        public string Describe()
        {
            if (Skip) return Error == null ? Ui.Format($"冲突，跳过    {File.FullPath}") : Ui.Format($"跳过    {File.FullPath}    {Error}");
            if (Error != null) return Ui.Format($"失败    {File.FullPath}    {Error}");
            if (Output == null) return Ui.Format($"未处理    {File.FullPath}");
            string description = Output.Path == null ? Ui.Format($"已同步    {File.FullPath}") : Ui.Format($"已保存    {File.FullPath}   →   {Output.Path}");
            return Output.Warning == null ? description : $"{description}    {Output.Warning}";
        }
    }

    private readonly Item[] items;
    private readonly Func<PhotoFile, int, CancellationToken, Task<BatchOutput>> process;

    public PhotoBatch(IEnumerable<PhotoFile> files, Func<PhotoFile, int, CancellationToken, Task<BatchOutput>> process,
        Func<PhotoFile, bool>? skip = null)
    {
        items = files.Select((file, index) => new Item(file, index + 1, skip?.Invoke(file) == true)).ToArray();
        this.process = process;
    }

    public int Succeeded => items.Count(i => i.Output != null);
    public int Skipped => items.Count(i => i.Skip);
    public int Warnings => items.Count(i => i.Output?.Warning != null);
    public int Failed => items.Count(i => i.NeedsWork && i.Error != null);
    public int Remaining => items.Count(i => i.NeedsWork);
    public int Pending => Remaining - Failed;
    public string[] Rows => items.Select(i => i.Describe()).ToArray();

    internal ItemSnapshot[] Snapshot() => items.Select(item => new ItemSnapshot(item.File, item.Skip, item.Output, item.Error)).ToArray();

    internal void Restore(IEnumerable<ItemSnapshot> snapshots)
    {
        var saved = snapshots.ToDictionary(item => item.File.FullPath, StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (!saved.TryGetValue(item.File.FullPath, out var snapshot)) continue;
            item.Skip = snapshot.Skipped;
            item.Output = snapshot.Output;
            item.Error = snapshot.Error;
        }
    }

    public string Summary(bool sync, bool cancelled, string? outputDirectory = null) =>
        (cancelled && Remaining > 0 ? Ui.Text("已取消 · ") : "") +
        Ui.Format($"{(sync ? Ui.Text("已同步") : Ui.Text("已保存"))} {Succeeded} 张 · {(sync ? Ui.Text("同步失败") : Ui.Text("未保存"))} {Failed} 张 · 未处理 {Pending} 张") +
        (Skipped > 0 ? Ui.Format($" · 跳过 {Skipped} 张") : "") +
        (Warnings > 0 ? Ui.Format($" · 其中 {Warnings} 张已保存但索引登记失败") : "") +
        (!sync && !string.IsNullOrWhiteSpace(outputDirectory) ? Ui.Format($"    输出目录 {outputDirectory}") : "");

    internal TaskSummary GetSummary(string operation, bool cancelled, string? outputDirectory = null) =>
        new(operation, items.Length, Succeeded, Skipped, Failed, Pending, cancelled, outputDirectory);

    public Task RunAsync(CancellationToken token, Action<int, int, PhotoFile> progress) =>
        RunWithProgressAsync(token, "批量处理", null, item =>
        {
            if (item.Phase == "处理中" && item.CurrentFile != null)
            {
                var photo = items.First(i => string.Equals(i.File.FullPath, item.CurrentFile, StringComparison.OrdinalIgnoreCase)).File;
                progress(item.CurrentNumber, item.Total, photo);
            }
        });

    internal async Task RunWithProgressAsync(CancellationToken token, string operation, string? outputDirectory,
        Action<TaskProgress> progress)
    {
        var remaining = items.Where(i => i.NeedsWork).ToArray();
        int completed = 0;
        for (int index = 0; index < remaining.Length && !token.IsCancellationRequested; index++)
        {
            var item = remaining[index];
            progress(new(operation, "处理中", item.File.FullPath, index, remaining.Length,
                Succeeded, Skipped, Failed, Pending, token.IsCancellationRequested, outputDirectory));
            item.Error = null;
            try
            {
                token.ThrowIfCancellationRequested();
                item.Output = await process(item.File, item.Number, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception error) { item.Error = error.Message; }
            completed++;
            progress(new(operation, "项目已完成", item.File.FullPath, completed, remaining.Length,
                Succeeded, Skipped, Failed, Pending, token.IsCancellationRequested, outputDirectory));
        }
        progress(new(operation, token.IsCancellationRequested ? "已取消" : "已完成", null,
            completed, remaining.Length, Succeeded, Skipped, Failed, Pending,
            token.IsCancellationRequested, outputDirectory));
    }
}
