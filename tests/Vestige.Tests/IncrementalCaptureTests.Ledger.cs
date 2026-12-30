using Microsoft.Data.Sqlite;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

public sealed partial class IncrementalCaptureTests
{
    [TestMethod]
    public async Task LedgerRejectsRebuiltSkipsBeforeAnyCommit()
    {
        using var ws = new TestWorkspace();
        var saved = await PrepareAsync(ws, 1);
        File.AppendAllText(saved.Items[0].FullPath, "changed");
        var batch = PhotoTaskRecovery.Rebuild(saved, (_, _, _) => throw new InvalidOperationException());
        Assert.AreEqual(1, batch.Skipped);
        Assert.ThrowsExactly<InvalidDataException>(() =>
            new IncrementalCaptureProbe(saved, batch, (_, _) => Assert.Fail("Unexpected commit.")));
    }

    public enum RetryCase { Success, Failure, Cancel, BeforeRetry, BeforeResult, BeforeFinish }

    [TestMethod]
    [DataRow(RetryCase.Success)]
    [DataRow(RetryCase.Failure)]
    [DataRow(RetryCase.Cancel)]
    [DataRow(RetryCase.BeforeRetry)]
    [DataRow(RetryCase.BeforeResult)]
    [DataRow(RetryCase.BeforeFinish)]
    public Task RetryCommitsInOrderAndReopensOnlyDurableResults(RetryCase scenario) => ExerciseRetry(scenario);

    [TestMethod]
    [DataRow(RetryCase.BeforeRetry)]
    [DataRow(RetryCase.BeforeResult)]
    [DataRow(RetryCase.BeforeFinish)]
    public async Task FullDatabasePreservesThePreviousCheckpoint(RetryCase step)
    {
        await ExerciseRetry(step, limitGrowth: false);
        await ExerciseRetry(step, limitGrowth: true);
    }

    private static async Task ExerciseRetry(RetryCase step, bool? limitGrowth = null)
    {
        var scenario = limitGrowth == false ? RetryCase.Success : step;
        using var ws = new TestWorkspace();
        var (legacy, targets, archive) = await BatchPlanCostTests.CreateAsync(ws, 2);
        var catalog = new ProcessedLibrary(Path.Join(ws.Root, "processed.db"));
        var raw = FinalOnlyExportTests.Source(ws);
        legacy.Items[1] = new(raw.RelativePath, raw.FullPath, raw.Length, raw.ModifiedTicks, "pending");
        targets[1] = ManagedPhotoSave.PlanTarget(legacy.OutputDirectory!, raw.FullPath, ProcessedKind.Develop,
            DevelopExport.Name(raw, false), catalog);
        var frozen = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        var db = Path.Join(ws.Root, "isolated.db");
        var earlier = frozen.Items[0] with { OutputPath = targets[0], Status = "succeeded", Warning = "prior warning" };
        var pending = frozen.Items[1] with { OutputPath = targets[1] };
        var failed = pending with { Status = "failed", Error = "prior failure" };
        var success = pending with { Status = "succeeded" };
        using (var seed = BatchLedgerProbe.Create(db, frozen))
        {
            seed.Save(0, frozen.Items[0] with { OutputPath = targets[0] });
            seed.Save(0, earlier);
            seed.Save(1, pending);
            seed.Save(1, failed);
            Assert.ThrowsExactly<InvalidDataException>(() => seed.Save(1, success));
        }

        using var stop = new CancellationTokenSource();
        int calls = 0, number = 0;
        using (var ledger = BatchLedgerProbe.Open(db, frozen.Id))
        {
            var saved = ledger.Task with { Items = ledger.Task.Items.ToArray() };
            var plan = DevelopExportPlan.Read(saved);
            async Task<BatchOutput> Process(PhotoFile file, int ordinal, CancellationToken token)
            {
                calls++;
                number = ordinal;
                if (scenario == RetryCase.Failure) throw new IOException("new failure");
                string? warning = null;
                var path = await new DevelopBatch(archive).ExportAsync(file, saved.OutputDirectory!, token,
                    expectedKey: DevelopArchive.Key(file.FullPath, pending.SourceDigest!), managed: true,
                    preferredOutputPath: pending.OutputPath, library: catalog, frozenSettings: plan.Get(file.FullPath),
                    warning: text => warning = text);
                return new(path, warning);
            }

            var batch = PhotoTaskRecovery.Rebuild(saved, Process);
            bool reached = false;
            void Save(int index, PhotoTaskItem? item)
            {
                bool target = (step, item?.Status) is (RetryCase.BeforeRetry, "pending") or
                    (RetryCase.BeforeResult, "succeeded") or (RetryCase.BeforeFinish, null);
                if (!target) { ledger.Save(index, item); return; }
                reached = true;
                if (limitGrowth is not bool capped)
                {
                    ledger.Save(index, item, () => throw new IOException("before commit"));
                    return;
                }
                long pages = ledger.PreparePagePressure(capped);
                var snapshot = ledger.Task with { Items = ledger.Task.Items.ToArray() };
                var counters = (ledger.Writes, ledger.Finished, ledger.BodyBytes);
                Assert.AreEqual(((long)ledger.Writes - 1, (long)ledger.Writes), ledger.ReadCounts());
                if (!capped)
                {
                    ledger.Save(index, item, largeEntry: true);
                    Assert.IsGreaterThan(pages, ledger.PageCount, "Control must really allocate new pages.");
                    Console.WriteLine($"B12 {step} control pages={pages}->{ledger.PageCount}");
                    return;
                }
                try
                {
                    ledger.Save(index, item, largeEntry: true);
                    Assert.Fail("No database error at the selected transaction.");
                }
                catch (SqliteException error) when (error.SqliteErrorCode == 13)
                {
                    Console.WriteLine($"B12 {step} SQLITE_FULL writes={ledger.Writes}");
                    Assert.AreEqual(pages, ledger.PageCount);
                    Unchanged(ledger);
                    using var reader = BatchLedgerProbe.Open(db, frozen.Id);
                    Unchanged(reader);
                    throw;
                }

                void Unchanged(BatchLedgerProbe actual)
                {
                    AssertMatches(snapshot, actual.Task);
                    Assert.AreEqual(snapshot.UpdatedAt, actual.Task.UpdatedAt);
                    Assert.AreEqual(counters, (actual.Writes, actual.Finished, actual.BodyBytes));
                    Assert.AreEqual(((long)counters.Writes - 1, (long)counters.Writes), actual.ReadCounts());
                }
            }
            var probe = new IncrementalCaptureProbe(saved, batch, Save);
            void Progress(TaskProgress progress)
            {
                if (progress.Phase == "处理中")
                {
                    probe.Begin(progress.CurrentFile!);
                    using var started = BatchLedgerProbe.Open(db, frozen.Id);
                    AssertMatches(frozen with { Items = [earlier, pending] }, started.Task);
                    AssertMatches(started.Task, probe.Checkpoint());
                    Assert.IsFalse(started.Finished);
                    if (scenario == RetryCase.Cancel) stop.Cancel();
                }
                if (progress.Phase != "项目已完成") return;
                Assert.AreEqual((1, 2), (progress.CurrentNumber, number));
                // The snapshot supplies the real item for this test only. TaskProgress does not carry it.
                probe.Complete(number, batch.Snapshot()[number - 1]);
                using var completed = BatchLedgerProbe.Open(db, frozen.Id);
                AssertMatches(PhotoTaskRecovery.Capture(saved, batch), completed.Task);
                AssertMatches(completed.Task, probe.Checkpoint());
                Assert.IsFalse(completed.Finished);
            }
            async Task Run()
            {
                await batch.RunWithProgressAsync(stop.Token, saved.Operation, saved.OutputDirectory, Progress);
                probe.End(stop.IsCancellationRequested);
                AssertMatches(PhotoTaskRecovery.Capture(saved, batch), ledger.Task);
            }
            if (limitGrowth == true)
            {
                // Stop the caller at the failed commit, just as on a real IO error.
                var error = await Assert.ThrowsExactlyAsync<SqliteException>(Run);
                Assert.AreEqual(13, error.SqliteErrorCode);
            }
            else if (scenario is RetryCase.BeforeRetry or RetryCase.BeforeResult or RetryCase.BeforeFinish)
            {
                var error = await Assert.ThrowsExactlyAsync<IOException>(Run);
                Assert.AreEqual("before commit", error.Message);
            }
            else await Run();
            if (limitGrowth.HasValue) Assert.IsTrue(reached);
            AssertMatches(ledger.Task, probe.Checkpoint());
        }

        var expected = scenario switch
        {
            RetryCase.BeforeRetry => failed,
            RetryCase.Cancel or RetryCase.BeforeResult => pending,
            RetryCase.Failure => pending with { Status = "failed", Error = "new failure" },
            _ => success
        };
        using var reopened = BatchLedgerProbe.Open(db, frozen.Id);
        AssertMatches(frozen with { Items = [earlier, expected] }, reopened.Task);
        Assert.AreEqual(scenario is RetryCase.BeforeRetry or RetryCase.Cancel ? 0 : 1, calls);
        Assert.AreEqual(scenario == RetryCase.Success, reopened.Finished);
        Assert.AreEqual(pending.SourceDigest, await PhotoTaskFingerprint.ComputeAsync(raw.FullPath, default));
        bool published = scenario is RetryCase.Success or RetryCase.BeforeFinish or RetryCase.BeforeResult;
        Assert.AreEqual(published, File.Exists(targets[1]));
        if (limitGrowth == true && scenario == RetryCase.BeforeRetry)
        {
            Assert.IsEmpty(catalog.Search(null, ProcessedKind.Develop));
            reopened.Save(1, pending, largeEntry: true);
            using var retried = BatchLedgerProbe.Open(db, frozen.Id);
            AssertMatches(frozen with { Items = [earlier, pending] }, retried.Task);
            Assert.AreEqual(6, retried.Writes);
            Assert.IsFalse(retried.Finished);
        }
        if (!published) return;
        var output = File.ReadAllBytes(targets[1]);
        var entry = catalog.Search(null, ProcessedKind.Develop).Single();
        Assert.AreEqual((raw.FullPath, targets[1]), (entry.SourcePath, entry.OutputPath));
        if (scenario == RetryCase.BeforeResult)
        {
            // Hand a copy to the existing JSON recovery path, never the real task store.
            var store = new PhotoTaskStore(Path.Join(ws.Root, "replay"));
            store.Save(reopened.Task);
            for (int retry = 0; retry < 2; retry++)
            {
                var batch = await PhotoTaskRecovery.ResumeAsync(store.LoadPending().Single(), store,
                    _ => { }, default, catalog, archive);
                Assert.AreEqual((1, 1), (batch.Succeeded, batch.Failed));
                var retryTask = store.LoadPending().Single();
                Assert.AreEqual(earlier, retryTask.Items[0]);
                StringAssert.Contains(retryTask.Items[1].Error!, "预留输出");
                Assert.AreEqual(pending with { Status = "failed", Error = retryTask.Items[1].Error }, retryTask.Items[1]);
            }
            using var original = BatchLedgerProbe.Open(db, frozen.Id);
            AssertMatches(reopened.Task, original.Task);
            Assert.IsFalse(original.Finished);
        }
        if (scenario == RetryCase.BeforeFinish)
        {
            Assert.IsFalse(reopened.Task.Pending);
            reopened.Save(-1, null, largeEntry: limitGrowth == true);
            using var last = BatchLedgerProbe.Open(db, frozen.Id);
            Assert.IsTrue(last.Finished);
            Assert.AreEqual(8, last.Writes);
            AssertMatches(frozen with { Items = [earlier, success] }, last.Task);
        }
        Assert.AreEqual(pending.SourceDigest, await PhotoTaskFingerprint.ComputeAsync(raw.FullPath, default));
        CollectionAssert.AreEqual(output, File.ReadAllBytes(targets[1]));
        Assert.AreEqual(entry, catalog.Search(null, ProcessedKind.Develop).Single());
        Assert.AreEqual(targets[1], Directory.GetFiles(frozen.OutputDirectory!, "*", SearchOption.AllDirectories).Single());
    }
}
