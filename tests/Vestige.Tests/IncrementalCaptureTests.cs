using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed partial class IncrementalCaptureTests
{
    [TestMethod]
    public void IndexedCaptureStagesMatchRecoveryAndReportThreadAllocations()
    {
        foreach (int count in new[] { 100, 500, 1000 })
        {
            var files = Enumerable.Range(0, count).Select(i =>
                new PhotoFile($"{i}.jpg", Path.Join("input", $"{i}.jpg"), 4096, i)).ToArray();
            var batch = new PhotoBatch(files, (_, _, _) => throw new InvalidOperationException());
            var items = files.Select((f, i) => new PhotoTaskItem(f.RelativePath, f.FullPath, f.Length,
                f.ModifiedTicks, "pending", $"{i}.png", SourceDigest: $"digest-{i}")).ToArray();
            var task = new PhotoTaskRecord("probe", "批量调色导出", "output", "{}", default, default, items);
            var expected = PhotoTaskRecovery.Capture(task, batch);
            const int samples = 5;
            long index = 0, snapshot = 0, projection = 0, whole = 0;
            for (int i = 0; i <= samples; i++)
            {
                long start = GC.GetAllocatedBytesForCurrentThread();
                var saved = IndexedRecoveryProbe.Index(task);
                long indexed = GC.GetAllocatedBytesForCurrentThread();
                var states = batch.Snapshot();
                long captured = GC.GetAllocatedBytesForCurrentThread();
                var staged = IndexedRecoveryProbe.Project(task, states, saved);
                long projected = GC.GetAllocatedBytesForCurrentThread();
                var direct = IndexedRecoveryProbe.Capture(task, batch);
                long end = GC.GetAllocatedBytesForCurrentThread();

                AssertMatches(expected, staged);
                AssertMatches(expected, direct);
                if (i == 0) continue; // Warm up each size. Assertions are outside the measured spans.
                index += indexed - start;
                snapshot += captured - indexed;
                projection += projected - captured;
                whole += end - projected;
            }
            Console.WriteLine($"STAGES n={count} samples={samples} index={index / samples} " +
                $"snapshot={snapshot / samples} projection={projection / samples} whole={whole / samples}");
        }
    }

    private static void AssertMatches(PhotoTaskRecord expected, PhotoTaskRecord actual)
    {
        CollectionAssert.AreEqual(expected.Items, actual.Items);
        Assert.AreEqual(expected with { Items = actual.Items, UpdatedAt = actual.UpdatedAt }, actual);
    }

    private static async Task<PhotoTaskRecord> PrepareAsync(TestWorkspace ws, int count)
    {
        var (task, targets, archive) = await BatchPlanCostTests.CreateAsync(ws, count);
        var frozen = await DevelopExportPlan.FreezeAsync(task, archive, default);
        var reserved = frozen with
        {
            Items = frozen.Items.Select((item, i) => item with { OutputPath = targets[i] }).ToArray()
        };
        _ = DevelopExportPlan.Read(reserved);
        return reserved;
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task DeltasMatchEveryCompletionAndCancellationOfFailedRetry(bool cancelBeforeProcess)
    {
        using var ws = new TestWorkspace();
        var saved = await PrepareAsync(ws, 8);
        var items = saved.Items;
        items[0] = items[0] with { Status = "succeeded", Warning = "prior warning" };
        items[1] = items[1] with { Status = "skipped", Error = "prior skip" };
        items[6] = items[6] with { Status = "failed", Error = "not retried yet" };
        File.AppendAllText(items[2].FullPath, "changed");
        File.Delete(items[3].FullPath);
        var initial = items.ToArray();
        var visits = new List<int>();
        var history = new List<(PhotoTaskRecord Expected, PhotoTaskRecord Actual)>();
        for (int run = 0; run < 3; run++)
        {
            using var stop = new CancellationTokenSource();
            int ordinal = 0;
            PhotoBatch.ItemSnapshot? delta = null;
            Task<BatchOutput> Process(PhotoFile file, int number, CancellationToken token)
            {
                visits.Add(number);
                ordinal = number;
                if (run == 1)
                {
                    stop.Cancel();
                    token.ThrowIfCancellationRequested();
                }
                if (run == 0 && number == 6)
                {
                    var error = new IOException("first failure");
                    delta = new(file, false, null, error.Message);
                    throw error;
                }
                var output = new BatchOutput(items[number - 1].OutputPath, number == 5 ? "warning" : null);
                delta = new(file, false, output, null);
                return Task.FromResult(output);
            }

            _ = DevelopExportPlan.Read(saved);
            var batch = PhotoTaskRecovery.Rebuild(saved, Process);
            var probe = new IncrementalCaptureProbe(saved, batch);
            void Compare()
            {
                saved = PhotoTaskRecovery.Capture(saved, batch);
                var actual = probe.Checkpoint();
                AssertMatches(saved, actual);
                history.Add((saved, actual));
            }
            await batch.RunWithProgressAsync(stop.Token, saved.Operation, saved.OutputDirectory, progress =>
            {
                if (progress.Phase == "处理中")
                {
                    probe.Begin(progress.CurrentFile!);
                    if (run == 1 && cancelBeforeProcess) stop.Cancel();
                }
                if (progress.Phase != "项目已完成") return;
                Assert.AreEqual(delta!.File.FullPath, progress.CurrentFile);
                probe.Complete(ordinal, delta);
                delta = null;
                Compare();
                if (run == 0 && ordinal == 6) stop.Cancel();
            });
            probe.End(stop.IsCancellationRequested);
            Compare();
            Assert.AreEqual(run switch { 0 => "failed", 1 => "pending", _ => "succeeded" }, saved.Items[5].Status);
        }
        CollectionAssert.AreEqual(cancelBeforeProcess ? new[] { 5, 6, 6, 7, 8 } : new[] { 5, 6, 6, 6, 7, 8 }, visits);
        Assert.HasCount(8, history);
        foreach (var entry in history) AssertMatches(entry.Expected, entry.Actual);
        CollectionAssert.AreEqual(initial, items);
        Assert.IsFalse(Directory.Exists(saved.OutputDirectory));
    }

    [TestMethod]
    public async Task DeltasRejectMismatchedIdentityOrReservationAndProtectPublishedSnapshots()
    {
        using var ws = new TestWorkspace();
        var saved = await PrepareAsync(ws, 2);
        var batch = PhotoTaskRecovery.Rebuild(saved, (_, _, _) => throw new InvalidOperationException());
        var unreserved = saved with { Items = [saved.Items[0] with { OutputPath = null }, saved.Items[1]] };
        Assert.ThrowsExactly<InvalidDataException>(() => new IncrementalCaptureProbe(unreserved, batch));
        var reversed = saved with { Items = saved.Items.Reverse().ToArray() };
        Assert.ThrowsExactly<InvalidDataException>(() => new IncrementalCaptureProbe(reversed, batch));
        var probe = new IncrementalCaptureProbe(saved, batch);
        var file = batch.Snapshot()[0].File;
        var change = new PhotoBatch.ItemSnapshot(file, false, new(saved.Items[0].OutputPath), null);
        var previous = probe.Checkpoint();
        previous.Items[0] = saved.Items[1];
        Assert.ThrowsExactly<InvalidDataException>(() => probe.Begin(saved.Items[1].FullPath));
        probe.Begin(file.FullPath);
        Assert.ThrowsExactly<InvalidDataException>(() => probe.Complete(2, change));
        Assert.ThrowsExactly<InvalidDataException>(() => probe.Complete(1, change with { File = file with { Length = 0 } }));
        Assert.ThrowsExactly<InvalidDataException>(() => probe.Complete(1, change with { Output = new(saved.Items[1].OutputPath) }));
        AssertMatches(saved, probe.Checkpoint());
        probe.Complete(1, change);
        Assert.ThrowsExactly<InvalidDataException>(() => probe.Complete(1, change));
        probe.End(true);
        Assert.ThrowsExactly<InvalidDataException>(() => probe.Begin(saved.Items[1].FullPath));
        Assert.AreEqual(saved.Items[0] with { Status = "succeeded" }, probe.Checkpoint().Items[0]);
    }

    [TestMethod]
    public async Task IncrementalCaptureReportsDeltasSeparatelyFromFullCheckpoints()
    {
        await MeasureAsync(6);
        if (Environment.GetEnvironmentVariable("VESTIGE_BATCH_DELTAS") == "1")
            foreach (int count in new[] { 100, 500, 1000 }) await MeasureAsync(count);
    }

    private static async Task MeasureAsync(int count)
    {
        using var ws = new TestWorkspace();
        var reserved = await PrepareAsync(ws, count);
        var saved = reserved;
        long setup = 0, updates = 0, final = 0, copies = 0;
        int completions = 0;
        for (int run = 0; run < 2; run++)
        {
            using var stop = new CancellationTokenSource();
            int ordinal = 0;
            PhotoFile? source = null;
            BatchOutput? output = null;
            string? error = null;
            Task<BatchOutput> Process(PhotoFile file, int number, CancellationToken token)
            {
                ordinal = number;
                source = file;
                output = null;
                error = null;
                if (run == 0 && number == 2)
                {
                    error = "probe";
                    throw new IOException(error);
                }
                output = new(reserved.Items[number - 1].OutputPath, number == 1 ? "warning" : null);
                return Task.FromResult(output);
            }

            _ = DevelopExportPlan.Read(saved);
            var batch = IndexedRecoveryProbe.Rebuild(saved, Process);
            long start = GC.GetAllocatedBytesForCurrentThread();
            var probe = new IncrementalCaptureProbe(saved, batch);
            setup += GC.GetAllocatedBytesForCurrentThread() - start;
            await batch.RunWithProgressAsync(stop.Token, saved.Operation, saved.OutputDirectory, progress =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                if (progress.Phase == "处理中")
                {
                    probe.Begin(progress.CurrentFile!);
                    updates += GC.GetAllocatedBytesForCurrentThread() - before;
                    return;
                }
                if (progress.Phase != "项目已完成") return;
                probe.Complete(ordinal, new(source!, false, output, error));
                long changed = GC.GetAllocatedBytesForCurrentThread();
                updates += changed - before;
                // Optional full snapshot on every completion, measured separately from the update.
                var copy = probe.Checkpoint();
                copies += GC.GetAllocatedBytesForCurrentThread() - changed;
                Assert.AreEqual(error == null ? "succeeded" : "failed", copy.Items[ordinal - 1].Status);
                if (++completions == count / 2) stop.Cancel();
            });
            start = GC.GetAllocatedBytesForCurrentThread();
            probe.End(stop.IsCancellationRequested);
            var actual = probe.Checkpoint();
            final += GC.GetAllocatedBytesForCurrentThread() - start;
            AssertMatches(PhotoTaskRecovery.Capture(saved, batch), actual);
            saved = actual;
            Assert.AreEqual(run == 0, saved.Pending);
        }
        Assert.AreEqual(count + 1, completions);
        Assert.IsTrue(saved.Items.All(item => item.Status == "succeeded"));
        Assert.IsFalse(Directory.Exists(saved.OutputDirectory));
        Console.WriteLine($"DELTA n={count} completions={completions} setup={setup} updates={updates} " +
            $"final={final} total={setup + updates + final} extraCopies={copies}");
    }
}
