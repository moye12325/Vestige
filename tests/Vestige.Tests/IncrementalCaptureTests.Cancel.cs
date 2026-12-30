using System.Diagnostics;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

public sealed partial class IncrementalCaptureTests
{
    [TestMethod]
    [DataRow(RetryCase.BeforeRetry, 0)]
    [DataRow(RetryCase.BeforeResult, 1)]
    [DataRow(RetryCase.BeforeFinish, 2)]
    public async Task CancellationInsideWriteKeepsTheCurrentCommitAndStopsNewWork(RetryCase step, int completed)
    {
        using var ws = new TestWorkspace();
        var (legacy, targets, archive) = await BatchPlanCostTests.CreateAsync(ws, 2);
        var catalog = new ProcessedLibrary(Path.Join(ws.Root, "processed.db"));
        for (int i = 0; i < 2; i++)
        {
            var path = Path.Join(ws.Root, $"frame{i}.dng");
            SyntheticDng.Write(path);
            var raw = FinalOnlyExportTests.Photo(path);
            legacy.Items[i] = new(raw.RelativePath, raw.FullPath, raw.Length, raw.ModifiedTicks, "pending");
            targets[i] = ManagedPhotoSave.PlanTarget(legacy.OutputDirectory!, path, ProcessedKind.Develop,
                DevelopExport.Name(raw, false), catalog);
        }
        var frozen = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        var db = Path.Join(ws.Root, "cancel.db");
        var pending = frozen.Items.Select((item, i) => item with { OutputPath = targets[i] }).ToArray();
        using (var seed = BatchLedgerProbe.Create(db, frozen))
        {
            seed.Save(0, pending[0]);
            seed.Save(1, pending[1]);
            seed.Save(0, pending[0] with { Status = "failed", Error = "old error" });
        }

        var visits = new List<int>();
        async Task Run(bool interrupt)
        {
            using var ledger = BatchLedgerProbe.Open(db, frozen.Id);
            var saved = ledger.Task with { Items = ledger.Task.Items.ToArray() };
            var plan = DevelopExportPlan.Read(saved);
            using var stop = new CancellationTokenSource();
            long start = 0, committed = 0;
            void Save(int index, PhotoTaskItem? item)
            {
                bool target = (step, index, item?.Status) is (RetryCase.BeforeRetry, 0, "pending") or
                    (RetryCase.BeforeResult, 0, "succeeded") or (RetryCase.BeforeFinish, -1, null);
                if (!interrupt || !target) { ledger.Save(index, item); return; }
                Assert.AreEqual(0L, start);
                ledger.Save(index, item, () =>
                {
                    // Both SQL commands have run. Cancellation is cooperative, not a failed commit.
                    start = Stopwatch.GetTimestamp();
                    stop.Cancel();
                });
                committed = Stopwatch.GetTimestamp();
            }
            async Task<BatchOutput> Process(PhotoFile file, int number, CancellationToken token)
            {
                visits.Add(number);
                var item = saved.Items[number - 1];
                string? warning = null;
                var path = await new DevelopBatch(archive).ExportAsync(file, saved.OutputDirectory!, token,
                    expectedKey: DevelopArchive.Key(file.FullPath, item.SourceDigest!), managed: true,
                    preferredOutputPath: item.OutputPath, library: catalog, frozenSettings: plan.Get(file.FullPath),
                    warning: text => warning = text);
                return new(path, warning);
            }
            var batch = PhotoTaskRecovery.Rebuild(saved, Process);
            var probe = new IncrementalCaptureProbe(saved, batch, Save);
            TaskProgress? last = null;
            await batch.RunWithProgressAsync(stop.Token, saved.Operation, saved.OutputDirectory, progress =>
            {
                last = progress;
                if (progress.Phase == "处理中") probe.Begin(progress.CurrentFile!);
                if (progress.Phase == "项目已完成")
                    probe.Complete(visits[^1], batch.Snapshot()[visits[^1] - 1]);
            });
            probe.End(stop.IsCancellationRequested);
            long returned = Stopwatch.GetTimestamp();
            Assert.AreEqual(interrupt, stop.IsCancellationRequested);
            // Finish is written after the batch has already sent its terminal progress event.
            bool cancelledEarly = interrupt && step != RetryCase.BeforeFinish;
            Assert.AreEqual(cancelledEarly ? "已取消" : "已完成", last!.Phase);
            Assert.AreEqual(cancelledEarly, last.IsCancelling);
            AssertMatches(PhotoTaskRecovery.Capture(saved, batch), ledger.Task);
            AssertMatches(ledger.Task, probe.Checkpoint());
            if (interrupt)
                Console.WriteLine($"B12 {step} cancel-to-save={Stopwatch.GetElapsedTime(start, committed).TotalMilliseconds:F3} ms " +
                    $"cancel-to-end={Stopwatch.GetElapsedTime(start, returned).TotalMilliseconds:F3} ms");
        }

        void Verify(int count)
        {
            using var reopened = BatchLedgerProbe.Open(db, frozen.Id);
            var items = pending.Select((item, i) => i < count ? item with { Status = "succeeded" } : item).ToArray();
            AssertMatches(frozen with { Items = items }, reopened.Task);
            Assert.AreEqual(count == 2, reopened.Finished);
            Assert.AreEqual(count == 2 ? 8 : 5 + count, reopened.Writes);
            CollectionAssert.AreEqual(Enumerable.Range(1, count).ToArray(), visits);
            CollectionAssert.AreEquivalent(targets[..count], catalog.Search(null, ProcessedKind.Develop)
                .Select(entry => entry.OutputPath).ToArray());
            var folder = frozen.OutputDirectory!;
            CollectionAssert.AreEquivalent(targets[..count], Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : Array.Empty<string>());
        }

        await Run(interrupt: true);
        Verify(completed);
        var published = targets.Take(completed).Select(File.ReadAllBytes).ToArray();
        if (completed < 2) await Run(interrupt: false);
        Verify(2);
        for (int i = 0; i < completed; i++) CollectionAssert.AreEqual(published[i], File.ReadAllBytes(targets[i]));
        foreach (var item in pending)
            Assert.AreEqual(item.SourceDigest, await PhotoTaskFingerprint.ComputeAsync(item.FullPath, default));
    }
}
