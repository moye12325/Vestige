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
        if (Environment.GetEnvironmentVariable("VESTIGE_BATCH_CAPTURE") == "1")
            foreach (int n in new[] { 100, 500, 1000 }) await ExerciseAsync(n);
    }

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

    private static async Task ExerciseAsync(int count)
    {
        using var ws = new TestWorkspace();
        var (legacy, targets, archive) = await BatchPlanCostTests.CreateAsync(ws, count);
        var frozen = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        var task = frozen with { Items = frozen.Items.Select((item, i) => item with { OutputPath = targets[i] }).ToArray() };
        var rebuild = new Cost();
        var capture = new Cost();
        using var stop = new CancellationTokenSource();
        int half = count / 2;
        var visits = new int[count];

        async Task RunAsync(bool retry)
        {
            var batch = rebuild.Measure(() => PhotoTaskRecovery.Rebuild(task, (file, number, _) =>
            {
                int i = number - 1;
                visits[i]++;
                if (!retry && i == 1) throw new IOException("probe");
                return Task.FromResult(new BatchOutput(targets[i], i == 0 ? "warning" : null));
            }));
            await batch.RunWithProgressAsync(retry ? default : stop.Token, task.Operation, task.OutputDirectory, progress =>
            {
                if (progress.Phase != "项目已完成") return;
                task = capture.Measure(() => PhotoTaskRecovery.Capture(task, batch));
                if (!retry && capture.Calls == half) stop.Cancel();
            });
            task = capture.Measure(() => PhotoTaskRecovery.Capture(task, batch));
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
        Console.WriteLine($"CAPTURE n={count} rebuild={rebuild} capture={capture}");
    }
}
