using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class PhotoBatchTests
{
    private static PhotoFile FileAt(int i) => new($"{i}.jpg", $@"C:\photos\{i}.jpg", 0, 0);

    [TestMethod]
    public async Task RetryKeepsOriginalNumbersAndDoesNotRepeatSuccessWarningsOrConflicts()
    {
        using var cancellation = new CancellationTokenSource();
        var calls = new List<int>();
        var batch = new PhotoBatch(Enumerable.Range(1, 5).Select(FileAt), (photo, number, token) =>
        {
            calls.Add(number);
            if (number == 1) return Task.FromResult(new BatchOutput("saved (2).png", "索引失败"));
            if (number == 2 && token.CanBeCanceled) throw new IOException("磁盘写入失败");
            if (number == 3 && token.CanBeCanceled)
            {
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
            }
            return Task.FromResult(new BatchOutput(photo.Name));
        }, photo => photo.Name == "4.jpg");

        await batch.RunAsync(cancellation.Token, (_, _, _) => { });
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, calls);
        Assert.AreEqual(1, batch.Succeeded);
        Assert.AreEqual(1, batch.Warnings);
        Assert.AreEqual(1, batch.Failed);
        Assert.AreEqual(1, batch.Skipped);
        Assert.AreEqual(2, batch.Pending);
        Assert.AreEqual(3, batch.Remaining);
        StringAssert.Contains(batch.Rows[0], "saved (2).png");
        StringAssert.Contains(batch.Rows[1], "磁盘写入失败");
        StringAssert.Contains(batch.Rows[4], "未处理");
        var progress = new List<(int, int)>();
        await batch.RunAsync(default, (index, total, _) => progress.Add((index, total)));
        await batch.RunAsync(default, (_, _, _) => Assert.Fail());
        CollectionAssert.AreEqual(new[] { 1, 2, 3, 2, 3, 5 }, calls);
        CollectionAssert.AreEqual(new[] { (1, 3), (2, 3), (3, 3) }, progress);
        Assert.AreEqual(4, batch.Succeeded);
        Assert.AreEqual(0, batch.Remaining);
        Assert.AreEqual(1, batch.Warnings);
        Assert.AreEqual(1, batch.Skipped);
    }

    [TestMethod]
    public async Task SnapshotCanRestoreCompletedItems()
    {
        var batch = new PhotoBatch([FileAt(1), FileAt(2)],
            (_, _, _) => Task.FromResult(new BatchOutput("saved.png")));
        await batch.RunAsync(default, (_, _, _) => { });
        var saved = batch.Snapshot();
        var restored = new PhotoBatch([FileAt(1), FileAt(2)],
            (_, _, _) => Task.FromResult(new BatchOutput("new.png")));

        restored.Restore(saved);

        Assert.HasCount(2, restored.Snapshot());
        Assert.AreEqual(0, restored.Remaining);
        Assert.AreEqual(2, restored.Succeeded);
    }

    [TestMethod]
    public async Task UnifiedProgressReportsCurrentItemAndFinalCounts()
    {
        var batch = new PhotoBatch([FileAt(1), FileAt(2)],
            (photo, _, _) => Task.FromResult(new BatchOutput(photo.Name)));
        var progress = new List<TaskProgress>();

        await batch.RunWithProgressAsync(default, "调色导出", @"C:\output", progress.Add);

        Assert.IsTrue(progress.Any(item => item.CurrentFile == @"C:\photos\1.jpg"));
        var final = progress[^1];
        Assert.AreEqual("已完成", final.Phase);
        Assert.AreEqual(2, final.Completed);
        Assert.AreEqual(2, final.Succeeded);
        Assert.AreEqual(@"C:\output", final.OutputDirectory);
    }

    [TestMethod]
    public async Task CancellationAfterSuccessfulWriteDoesNotQueueItAgain()
    {
        using var cancel = new CancellationTokenSource();
        var batch = new PhotoBatch([FileAt(1), FileAt(2)], (_, _, _) =>
        {
            cancel.Cancel();
            return Task.FromResult(new BatchOutput("saved.png"));
        });
        await batch.RunAsync(cancel.Token, (_, _, _) => { });
        Assert.AreEqual(1, batch.Succeeded);
        Assert.AreEqual(1, batch.Pending);
        Assert.AreEqual(0, batch.Failed);
    }
}
