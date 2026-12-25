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
    public async Task CancelledRoundCountsFailedAttemptButDoesNotCountTheInterruptedItem()
    {
        using var request = new CancellationTokenSource();
        var batch = new PhotoBatch(Enumerable.Range(1, 5).Select(FileAt), (photo, index, token) =>
        {
            if (index == 2) throw new IOException("无法解码");
            if (index == 3)
            {
                request.Cancel();
                token.ThrowIfCancellationRequested();
            }
            return Task.FromResult(new BatchOutput(photo.Name));
        }, photo => photo.Name == "4.jpg");
        var events = new List<TaskProgress>();
        await batch.RunWithProgressAsync(request.Token, "导出", null, events.Add);

        var last = events[^1];
        Assert.AreEqual("已取消", last.Phase);
        Assert.AreEqual(2, last.Completed);
        Assert.AreEqual(4, last.Total);
        Assert.AreEqual(3, batch.Remaining);
        Assert.AreEqual(new TaskSummary("导出", 5, 1, 1, 1, 2, true), batch.GetSummary("导出", true));
        Assert.IsTrue(events.Zip(events.Skip(1)).All(pair => pair.First.Completed <= pair.Second.Completed));
    }

    [TestMethod]
    public async Task ProgressLabelsNeverAdvanceToTheNextPhotoOnCompletion()
    {
        var batch = new PhotoBatch([FileAt(1), FileAt(2)],
            (file, _, _) => Task.FromResult(new BatchOutput(file.Name)));
        var events = new List<TaskProgress>();
        await batch.RunWithProgressAsync(default, "导出", "output", events.Add);
        CollectionAssert.AreEqual(new[] { 1, 1, 2, 2 }, events.Where(e => e.CurrentFile != null)
            .Select(e => e.CurrentNumber).ToArray());
        StringAssert.Contains(batch.Summary(false, false, "output"), "输出目录 output");
        Assert.DoesNotContain("输出目录", batch.Summary(true, false, "output"));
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
    public async Task SnapshotRestoresConflictAndWarningStatesWithoutRepeatingThem()
    {
        var original = new PhotoBatch([FileAt(1), FileAt(2)],
            (photo, _, _) => Task.FromResult(new BatchOutput(photo.Name, "索引警告")),
            photo => photo.Name == "2.jpg");
        await original.RunAsync(default, (_, _, _) => { });
        var restored = new PhotoBatch([FileAt(1), FileAt(2)],
            (_, _, _) => throw new InvalidOperationException("已处理项目不可重跑"));

        restored.Restore(original.Snapshot());

        Assert.AreEqual(1, restored.Succeeded);
        Assert.AreEqual(1, restored.Skipped);
        Assert.AreEqual(1, restored.Warnings);
        Assert.AreEqual(0, restored.Remaining);
        Assert.IsTrue(restored.Rows[0].Contains("索引警告", StringComparison.Ordinal));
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
    public async Task ProgressReportsEachItemAfterItsResultIsCommittedInMemory()
    {
        var batch = new PhotoBatch([FileAt(1), FileAt(2)],
            (photo, _, _) => Task.FromResult(new BatchOutput(photo.Name)));
        var snapshots = new List<(TaskProgress Progress, int Succeeded)>();

        await batch.RunWithProgressAsync(default, "导出", null, progress =>
            snapshots.Add((progress, batch.Succeeded)));

        var committed = snapshots.Where(item => item.Progress.Phase == "项目已完成").ToArray();
        Assert.HasCount(2, committed);
        Assert.AreEqual(1, committed[0].Succeeded);
        Assert.AreEqual(2, committed[1].Succeeded);
        Assert.IsNotNull(committed[0].Progress.CurrentFile);
        Assert.IsNotNull(committed[1].Progress.CurrentFile);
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
