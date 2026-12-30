using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class BatchLedgerTests
{
    [TestMethod]
    public async Task InterruptedWritesDoNotAdvanceTheReservationOrInventSuccess()
    {
        using var ws = new TestWorkspace();
        var (legacy, targets, archive) = await BatchPlanCostTests.CreateAsync(ws, 2);
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        store.Save(legacy);
        var original = File.ReadAllBytes(Path.Combine(store.DirectoryPath, legacy.Id + ".json"));
        var task = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        string path = Path.Combine(store.DirectoryPath, "probe.db");
        var reserved = task.Items[0] with { OutputPath = targets[0] };
        var done = reserved with { Status = "succeeded", Warning = "模拟索引失败" };
        using (var first = BatchLedgerProbe.Create(path, task))
        {
            Assert.ThrowsExactly<OperationCanceledException>(() => first.Save(0, reserved, Interrupt));
            using var other = BatchLedgerProbe.Open(path, task.Id);
            Assert.AreEqual(task.Items[0], other.Task.Items[0]);
            first.Save(0, reserved);
            Assert.ThrowsExactly<InvalidDataException>(() => other.Save(0, reserved));
            Assert.ThrowsExactly<InvalidDataException>(() => other.Save(0, task.Items[0] with { OutputPath = targets[1] }));
            Assert.AreEqual((1L, 2L), other.ReadCounts());
            Assert.AreEqual(1, other.Writes);
            Assert.AreEqual(task.Items[0], other.Task.Items[0]);
            Assert.ThrowsExactly<OperationCanceledException>(() => first.Save(0, done, Interrupt));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(targets[0])!);
        File.WriteAllBytes(targets[0], [1, 2, 3]);
        using (var second = BatchLedgerProbe.Open(path, task.Id))
        {
            Assert.AreEqual(reserved, second.Task.Items[0]);
            Assert.AreEqual(task.CreatedAt, second.Task.CreatedAt);
            Assert.AreEqual(task.Payload, second.Task.Payload);
            Assert.AreEqual(20, DevelopExportPlan.Read(second.Task).Get(reserved.FullPath).Exposure);
            var failed = reserved with { Status = "failed", Error = "模拟冲突" };
            second.Save(0, failed);
        }
        using (var third = BatchLedgerProbe.Open(path, task.Id))
        {
            Assert.AreEqual("模拟冲突", third.Task.Items[0].Error);
            var next = task.Items[1] with { OutputPath = targets[1] };
            third.Save(1, next);
            third.Save(1, next with { Status = "succeeded", Warning = done.Warning });
            Assert.ThrowsExactly<InvalidDataException>(() => third.Save(1, next));
        }
        using var last = BatchLedgerProbe.Open(path, task.Id);
        Assert.AreEqual(reserved with { Status = "failed", Error = "模拟冲突" }, last.Task.Items[0]);
        Assert.AreEqual(task.Items[1] with { OutputPath = targets[1], Status = "succeeded", Warning = done.Warning }, last.Task.Items[1]);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(targets[0]));
        Assert.IsTrue(last.Task.Pending);
        Assert.IsTrue(DevelopExportPlan.IsLegacy(store.LoadPending().Single()));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(Path.Combine(store.DirectoryPath, legacy.Id + ".json")));
        static void Interrupt() => throw new OperationCanceledException();
    }

    [TestMethod]
    public async Task RejectWrongIdentityOrderAndResultWithoutReservation()
    {
        using var ws = new TestWorkspace();
        var (legacy, targets, archive) = await BatchPlanCostTests.CreateAsync(ws, 2);
        var task = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        string path = Path.Combine(ws.Root, "probe.db");
        Assert.ThrowsExactly<InvalidDataException>(() => BatchLedgerProbe.Create(path, legacy));
        Assert.IsFalse(File.Exists(path), "Unsupported input must not create an empty recovery database.");
        using var log = BatchLedgerProbe.Create(path, task);
        Assert.ThrowsExactly<IOException>(() => BatchLedgerProbe.Create(path, task));
        Assert.ThrowsExactly<InvalidDataException>(() => BatchLedgerProbe.Open(path, "different"));
        var reserve = task.Items[0] with { OutputPath = targets[0] };
        var done = reserve with { Status = "succeeded" };
        Assert.ThrowsExactly<InvalidDataException>(() => log.Save(1, reserve));
        Assert.ThrowsExactly<InvalidDataException>(() => log.Save(0, done));
        Assert.ThrowsExactly<InvalidDataException>(() => log.Save(0, reserve with { SourceDigest = task.Items[1].SourceDigest }));
        Assert.ThrowsExactly<InvalidDataException>(() => log.Save(0, reserve with { OutputPath = Path.Combine(ws.Root, "other.png") }));
        Assert.ThrowsExactly<InvalidDataException>(() => log.Save(0, reserve with { OutputPath = Path.ChangeExtension(targets[0], ".jpg") }));
        log.Save(0, reserve);
        Assert.ThrowsExactly<InvalidDataException>(() => log.Save(1, task.Items[1] with { OutputPath = targets[0] }));
        Assert.ThrowsExactly<InvalidDataException>(() => log.Save(0, done with { OutputPath = targets[1] }));
        Assert.ThrowsExactly<InvalidDataException>(() => log.Save(-1, null));
        using var other = BatchLedgerProbe.Open(path, task.Id);
        Assert.AreEqual(reserve, other.Task.Items[0]);
    }

    [TestMethod]
    [DataRow("UPDATE entries SET body=zeroblob(length(body)) WHERE seq=0")]
    [DataRow("UPDATE entries SET body=zeroblob(length(body)) WHERE seq=1")]
    [DataRow("DELETE FROM entries WHERE seq=1")]
    [DataRow("DELETE FROM entries WHERE seq=2")]
    [DataRow("UPDATE entries SET seq=3 WHERE seq=1")]
    public async Task DoNotAcceptPartialHistory(string change)
    {
        using var ws = new TestWorkspace();
        var (legacy, targets, archive) = await BatchPlanCostTests.CreateAsync(ws, 2);
        var task = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        string path = Path.Combine(ws.Root, "probe.db");
        using (var log = BatchLedgerProbe.Create(path, task))
        {
            var reserve = task.Items[0] with { OutputPath = targets[0] };
            log.Save(0, reserve);
            log.Save(0, reserve with { Status = "succeeded" });
        }
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var update = db.CreateCommand();
        update.CommandText = change;
        Assert.AreEqual(1, update.ExecuteNonQuery());
        var error = Assert.ThrowsExactly<InvalidDataException>(() => BatchLedgerProbe.Open(path, task.Id));
        StringAssert.Contains(error.Message, "无法核对实验计划和逐项进度");
    }

    [TestMethod]
    public async Task AnotherValidReservationCannotReplaceOneFromTheBoundPlan()
    {
        using var ws = new TestWorkspace();
        var (legacy, targets, archive) = await BatchPlanCostTests.CreateAsync(ws, 2);
        var task = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        string path = Path.Combine(ws.Root, "probe.db"), other = Path.Combine(ws.Root, "other.db");
        using (var first = BatchLedgerProbe.Create(path, task))
            first.Save(0, task.Items[0] with { OutputPath = targets[0] });
        // Same ID, order, directory and sources, but a different frozen edit. The copied entry has a valid checksum.
        var source = task.Items[0];
        archive.Save(DevelopArchive.Key(source.FullPath, source.SourceDigest!), 1,
            new(new DevelopSettings(Exposure: 75), [], [], []));
        var another = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        Assert.AreNotEqual(task.Payload, another.Payload);
        using (var second = BatchLedgerProbe.Create(other, another))
            second.Save(0, another.Items[0] with { OutputPath = targets[0] });
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var update = db.CreateCommand();
        update.CommandText = "ATTACH DATABASE $other AS unrelated;";
        update.Parameters.AddWithValue("$other", other);
        update.ExecuteNonQuery();
        update.CommandText = "REPLACE INTO entries SELECT * FROM unrelated.entries WHERE seq=1";
        Assert.AreEqual(1, update.ExecuteNonQuery());
        Assert.ThrowsExactly<InvalidDataException>(() => BatchLedgerProbe.Open(path, task.Id));
    }

    [TestMethod]
    public async Task AppendEachReservationAndResultWithoutRewritingThePlan()
    {
        await ExerciseAsync(4);
        if (Environment.GetEnvironmentVariable("VESTIGE_BATCH_LEDGER") != "1") return;
        foreach (int count in new[] { 10, 50, 100, 500, 1000 }) await ExerciseAsync(count);
    }

    private static async Task ExerciseAsync(int count)
    {
        using var ws = new TestWorkspace();
        var (legacy, targets, archive) = await BatchPlanCostTests.CreateAsync(ws, count);
        string path = Path.Combine(ws.Root, "probe.db");
        var clock = Stopwatch.StartNew();
        var task = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        double freezeMs = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        long start = GC.GetAllocatedBytesForCurrentThread();
        var log = BatchLedgerProbe.Create(path, task);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        var times = new List<double> { clock.Elapsed.TotalMilliseconds };
        double reopenMs, replayMs = 0;
        long wal;
        using (log)
        {
            void Save(int index, PhotoTaskItem? item)
            {
                clock.Restart();
                long prior = GC.GetAllocatedBytesForCurrentThread();
                log.Save(index, item);
                allocated += GC.GetAllocatedBytesForCurrentThread() - prior;
                times.Add(clock.Elapsed.TotalMilliseconds);
            }

            clock.Restart();
            using (var first = BatchLedgerProbe.Open(path, task.Id))
            {
                reopenMs = clock.Elapsed.TotalMilliseconds;
                Assert.AreEqual(task.Payload, first.Task.Payload);
                Assert.AreEqual(task.CreatedAt, first.Task.CreatedAt);
                Assert.AreEqual(20, DevelopExportPlan.Read(first.Task).Get(task.Items[0].FullPath).Exposure);
            }
            for (int i = 0; i < count; i++)
            {
                var reserved = task.Items[i] with { OutputPath = targets[i] };
                Save(i, reserved);
                if (i == count - 1)
                {
                    clock.Restart();
                    using var reopened = BatchLedgerProbe.Open(path, task.Id);
                    replayMs = clock.Elapsed.TotalMilliseconds;
                    Assert.AreEqual(count - 1, reopened.Task.Items.Count(item => item.Status == "succeeded"));
                    Assert.AreEqual(reserved, reopened.Task.Items[i]);
                    Assert.AreEqual(0, DevelopExportPlan.Read(reopened.Task).Get(reserved.FullPath).Exposure);
                }
                Save(i, reserved with { Status = "succeeded" });
            }
            Save(-1, null);
            wal = new FileInfo(path + "-wal").Length;
            clock.Restart();
        }
        double closeMs = clock.Elapsed.TotalMilliseconds;
        long database = new FileInfo(path).Length;
        using var last = BatchLedgerProbe.Open(path, task.Id);
        Assert.AreEqual(2 * count + 2, last.Writes);
        Assert.AreEqual(times.Count, last.Writes);
        Assert.IsTrue(last.Finished);
        Assert.IsFalse(last.Task.Pending);
        Assert.AreEqual(task.Payload, last.Task.Payload);
        Assert.IsFalse(Directory.Exists(task.OutputDirectory));
        CollectionAssert.AreEqual(log.Task.Items, last.Task.Items);
        Assert.AreEqual(log.BodyBytes, last.BodyBytes);
        Console.WriteLine(FormattableString.Invariant($"BATCH_LEDGER n={count} allocated={allocated} freezeMs={freezeMs:F2} initialMs={times[0]:F2} reserveMs={times[1]:F2} reopenMs={reopenMs:F2} replayMs={replayMs:F2} writes={last.Writes} body={last.BodyBytes} wal={wal} db={database} saveMs={times.Sum():F2} maxMs={times.Max():F2} closeMs={closeMs:F2}"));
    }
}
