using System.Diagnostics;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class BatchCaptureTests
{
    [TestMethod]
    public async Task CaptureAtEachCompletionRetainsIdentityThroughFailureAndCancel()
    {
        await ExerciseAsync(6);
        string? mode = Environment.GetEnvironmentVariable("VESTIGE_BATCH_CAPTURE");
        if (mode is "1" or "reverse")
            foreach (int n in new[] { 100, 500, 1000 }) await ExerciseAsync(n, mode == "reverse");
    }

    [TestMethod]
    public async Task IndexedRecoveryMatchesSkippedMissingChangedAndCompletedItems()
    {
        using var ws = new TestWorkspace();
        var (task, targets, _) = await BatchPlanCostTests.CreateAsync(ws, 5);
        var items = task.Items;
        items[0] = items[0] with { Status = "succeeded", OutputPath = targets[0], Warning = "warning" };
        items[1] = items[1] with { Status = "failed", Error = "prior failure" };
        items[2] = items[2] with { Status = "skipped", Error = "prior skip" };
        items[3] = items[3] with { Length = items[3].Length + 1 };
        items[4] = items[4] with { FullPath = Path.Combine(ws.Root, "missing.jpg") };
        var expected = PhotoTaskRecovery.Rebuild(task, NeverRun).Snapshot();
        var actual = IndexedRecoveryProbe.Rebuild(task, NeverRun).Snapshot();
        CollectionAssert.AreEqual(expected, actual);
        CollectionAssert.AreEqual(new[] { false, false, true, true, true }, actual.Select(x => x.Skipped).ToArray());
    }

    [TestMethod]
    public async Task CaptureMatchesByPathNotOrdinalAndRejectsAmbiguousRecords()
    {
        using var ws = new TestWorkspace();
        var (task, targets, _) = await BatchPlanCostTests.CreateAsync(ws, 3);
        var a = task.Items[0] with { OutputPath = targets[0], SourceDigest = "first" };
        var b = task.Items[1] with { OutputPath = targets[1], SourceDigest = "second" };
        var c = task.Items[2];
        var alias = a with { FullPath = a.FullPath.ToUpperInvariant() };
        var batch = new PhotoBatch(new[] { b, alias, c }.Select(item => new PhotoFile(
            item.RelativePath, item.FullPath, item.Length, item.ModifiedTicks)), NeverRun);
        var saved = task with { Items = [a, b] };
        var actual = IndexedRecoveryProbe.Capture(saved, batch);
        CollectionAssert.AreEqual(PhotoTaskRecovery.Capture(saved, batch).Items, actual.Items);
        CollectionAssert.AreEqual(new[] { b, alias, c }, actual.Items);
        var duplicate = task with { Items = [a, alias] };
        Assert.ThrowsExactly<ArgumentException>(() => PhotoTaskRecovery.Rebuild(duplicate, NeverRun));
        Assert.ThrowsExactly<ArgumentException>(() => IndexedRecoveryProbe.Rebuild(duplicate, NeverRun));
        Assert.ThrowsExactly<ArgumentException>(() => PhotoTaskRecovery.Capture(duplicate, batch));
        Assert.ThrowsExactly<ArgumentException>(() => IndexedRecoveryProbe.Capture(duplicate, batch));
    }

    private static Task<BatchOutput> NeverRun(PhotoFile file, int number, CancellationToken token) =>
        throw new InvalidOperationException("No processing during snapshot comparison.");

    private sealed class Cost
    {
        public long Allocated { get; private set; }
        public int Calls { get; private set; }
        public double Maximum { get; private set; }
        public double Total { get; private set; }

        public T Measure<T>(Func<T> operation)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            var result = operation();
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Allocated += GC.GetAllocatedBytesForCurrentThread() - bytes;
            Calls++;
            Total += ms;
            Maximum = Math.Max(ms, Maximum);
            return result;
        }

        public override string ToString() => FormattableString.Invariant(
            $"calls={Calls} total={Total:F3}ms max={Maximum:F3}ms allocated={Allocated}");
    }

    private static async Task ExerciseAsync(int count, bool indexedFirst = false)
    {
        using var ws = new TestWorkspace();
        var (legacy, targets, archive) = await BatchPlanCostTests.CreateAsync(ws, count);
        var frozen = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        var planned = frozen with { Items = frozen.Items.Select((item, i) => item with { OutputPath = targets[i] }).ToArray() };
        await MeasureAsync(planned, targets, indexedFirst);
        await MeasureAsync(planned, targets, !indexedFirst);
    }

    private static async Task MeasureAsync(PhotoTaskRecord frozen, string[] targets, bool indexed)
    {
        int count = targets.Length;
        var task = frozen;
        var rebuild = new Cost();
        var capture = new Cost();
        using var stop = new CancellationTokenSource();
        int half = count / 2;
        var visits = new int[count];

        async Task RunAsync(bool retry)
        {
            Task<BatchOutput> Process(PhotoFile file, int number, CancellationToken token)
            {
                int i = number - 1;
                visits[i]++;
                if (!retry && i == 1) throw new IOException("probe");
                return Task.FromResult(new BatchOutput(targets[i], i == 0 ? "warning" : null));
            }
            var batch = rebuild.Measure(() => indexed ? IndexedRecoveryProbe.Rebuild(task, Process)
                : PhotoTaskRecovery.Rebuild(task, Process));
            void Snapshot()
            {
                var previous = task;
                task = capture.Measure(() => indexed ? IndexedRecoveryProbe.Capture(previous, batch)
                    : PhotoTaskRecovery.Capture(previous, batch));
                if (indexed && count == 6)
                {
                    var expected = PhotoTaskRecovery.Capture(previous, batch);
                    CollectionAssert.AreEqual(expected.Items, task.Items);
                    Assert.AreEqual(expected with { Items = task.Items, UpdatedAt = task.UpdatedAt }, task);
                }
            }
            await batch.RunWithProgressAsync(retry ? default : stop.Token, task.Operation, task.OutputDirectory, progress =>
            {
                if (progress.Phase != "项目已完成") return;
                Snapshot();
                if (!retry && capture.Calls == half) stop.Cancel();
            });
            Snapshot();
            Assert.AreEqual(frozen.Payload, task.Payload);
            Assert.AreEqual(frozen.CreatedAt, task.CreatedAt);
            Assert.AreEqual(!retry, task.Pending);
            for (int i = 0; i < count; i++)
            {
                string status = retry ? "succeeded" : i >= half ? "pending" : i == 1 ? "failed" : "succeeded";
                var expected = frozen.Items[i] with { OutputPath = targets[i], Status = status,
                    Error = status == "failed" ? "probe" : null, Warning = i == 0 ? "warning" : null };
                Assert.AreEqual(expected, task.Items[i]);
            }
        }
        await RunAsync(false);
        await RunAsync(true);
        Assert.AreEqual(count + 3, capture.Calls);
        Assert.AreEqual(2, rebuild.Calls);
        Assert.AreEqual(2, visits[1]);
        Assert.IsTrue(visits.Where((_, i) => i != 1).All(v => v == 1));
        Assert.IsFalse(Directory.Exists(task.OutputDirectory));
        Console.WriteLine($"CAPTURE n={count} indexed={indexed} rebuild={rebuild} capture={capture}");
    }
}
