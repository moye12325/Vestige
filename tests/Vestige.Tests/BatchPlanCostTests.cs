using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class BatchPlanCostTests
{
    // Normal CI exercises the entire small schedule. Only an explicit local run samples large batches.
    [TestMethod]
    public async Task ExportSnapshotsPreserveThePlanThroughReservationsAndProgress()
    {
        await ExerciseAsync(4);
        string? mode = Environment.GetEnvironmentVariable("VESTIGE_BATCH_COST");
        if (mode is not ("1" or "full")) return;
        foreach (int count in new[] { 10, 50, 100, 500, 1000 }) await ExerciseAsync(count, mode == "full");
    }

    internal static async Task<(PhotoTaskRecord Task, string[] Targets, DevelopArchive Archive)> CreateAsync(
        TestWorkspace ws, int count)
    {
        var archive = new DevelopArchive(ws.DatabasePath);
        string folder = Path.Combine(ws.Root, "prints");
        var inputs = new PhotoTaskItem[count];
        string[] targets = new string[count];
        byte[] data = new byte[4096];
        for (int i = 0; i < count; i++)
        {
            BitConverter.TryWriteBytes(data, i);
            string name = $"DSC_{i:0000}.jpg";
            var file = new FileInfo(ws.CreateFile(Path.Combine("shoot", name), data));
            inputs[i] = new(name, file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, "pending");
            targets[i] = ProcessedLibrary.Destination(folder, file.FullName, ProcessedKind.Develop,
                $"DSC_{i:0000}-调色.png", ".png");
        }
        var edit = new DevelopSettings(Exposure: 20);
        var digest = await PhotoTaskFingerprint.ComputeAsync(inputs[0].FullPath, default);
        archive.Save(DevelopArchive.Key(inputs[0].FullPath, digest), 0, new(edit, [], [], []));
        var legacy = JsonSerializer.Serialize(new { Sync = false, Jpeg = false,
            Settings = Convert.ToBase64String(DevelopRecipe.Encode(edit)) });
        var now = DateTimeOffset.UtcNow;
        var task = new PhotoTaskRecord(Guid.NewGuid().ToString("N"), "批量调色导出", folder, legacy, now, now, inputs);
        return (task, targets, archive);
    }

    private static async Task ExerciseAsync(int count, bool full = false)
    {
        using var ws = new TestWorkspace();
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        var (task, targets, archive) = await CreateAsync(ws, count);
        var inputs = task.Items;
        var folder = task.OutputDirectory!;
        var watch = Stopwatch.StartNew();
        var frozen = await DevelopExportPlan.FreezeAsync(task, archive, default);
        double freezeMs = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        var plan = DevelopExportPlan.Read(frozen);
        double readMs = watch.Elapsed.TotalMilliseconds;
        Assert.AreEqual(20, plan.Get(inputs[0].FullPath).Exposure);
        Assert.AreEqual(0, plan.Get(inputs[^1].FullPath).Exposure);
        Assert.IsTrue(frozen.Items.All(i => i.SourceDigest?.Length == 64));

        // Mirror DevelopBatchWindow's initial save, two saves per successful output and final save.
        // The probe never decodes these synthetic inputs or creates a print. Only Save is timed here.
        var items = frozen.Items.ToArray();
        var filePath = Path.Combine(store.DirectoryPath, task.Id + ".json");
        int saves = 0, projectedSaves = 0;
        long bytes = 0, projectedBytes = 0;
        double projectedMs = 0;
        var times = new List<double>();
        long Save(int weight = 1)
        {
            var record = frozen with { Items = items, UpdatedAt = DateTimeOffset.UtcNow };
            watch.Restart();
            store.Save(record);
            double ms = watch.Elapsed.TotalMilliseconds;
            long length = new FileInfo(filePath).Length;
            saves++;
            bytes += length;
            times.Add(ms);
            projectedSaves += weight;
            projectedBytes += length * weight;
            projectedMs += ms * weight;
            return length;
        }

        long initial = Save();
        long payload = Encoding.UTF8.GetByteCount(frozen.Payload);
        Assert.IsGreaterThan(payload, initial);
        watch.Restart();
        var reopened = DevelopExportPlan.Read(store.LoadPending().Single());
        double reopenMs = watch.Elapsed.TotalMilliseconds;
        Assert.AreEqual(20, reopened.Get(inputs[0].FullPath).Exposure);
        int stride = full || count <= 100 ? 1 : count / 10;
        for (int i = 0; i < count; i++)
        {
            int weight = SampleWeight(i, count, stride);
            items[i] = items[i] with { OutputPath = targets[i] };
            if (weight > 0) Save(weight);
            if (i == count - 1)
            {
                var pending = store.LoadPending().Single();
                Assert.AreEqual(frozen.Payload, pending.Payload);
                Assert.AreEqual(frozen.CreatedAt, pending.CreatedAt);
                Assert.AreEqual(count - 1, pending.Items.Count(row => row.Status == "succeeded"));
                Assert.AreEqual(items[i], pending.Items[i]);
                Assert.AreEqual(0, DevelopExportPlan.Read(pending).Get(inputs[i].FullPath).Exposure);
            }
            items[i] = items[i] with { Status = "succeeded" };
            if (weight > 0) Save(weight);
        }
        long final = Save();
        Assert.AreEqual(2 * count + 2, projectedSaves);
        Assert.AreEqual(stride == 1 ? 2 * count + 2 : 26, saves);
        if (stride == 1) Assert.AreEqual(bytes, projectedBytes);
        Assert.IsEmpty(store.LoadPending());
        Assert.IsEmpty(Directory.GetFiles(store.DirectoryPath, "*.tmp"));
        Assert.IsFalse(Directory.Exists(folder));
        store.Remove(task.Id);
        Assert.IsFalse(File.Exists(filePath));
        Console.WriteLine(FormattableString.Invariant($"BATCH_COST n={count} freezeMs={freezeMs:F2} readMs={readMs:F2} reopenMs={reopenMs:F2} initialMs={times[0]:F2} reserveMs={times[1]:F2} payload={payload} initial={initial} final={final} saves={saves} bytes={bytes} saveMs={times.Sum():F2} maxMs={times.Max():F2} projectedSaves={projectedSaves} projectedBytes={projectedBytes} projectedMs={projectedMs:F2}"));
        if (count >= 500) await CancelDuringFreezeAsync(ws, task);
    }

    // Each midpoint estimates its bucket. The first and last pairs are actually measured,
    // so their buckets have one fewer pair to estimate.
    private static int SampleWeight(int index, int count, int stride)
    {
        if (stride == 1 || index == 0 || index == count - 1) return 1;
        if (index % stride != stride / 2) return 0;
        return index < stride || index >= count - stride ? stride - 1 : stride;
    }

    private static async Task CancelDuringFreezeAsync(TestWorkspace ws, PhotoTaskRecord task)
    {
        // Opening the fresh archive means at least the first source hash was computed.
        string database = Path.Combine(ws.Root, "cancel.db");
        using var source = new CancellationTokenSource();
        var freeze = DevelopExportPlan.FreezeAsync(task, new DevelopArchive(database), source.Token);
        while (!File.Exists(database) && !freeze.IsCompleted) await Task.Delay(1);
        if (freeze.IsCompleted)
        {
            await freeze;
            Console.WriteLine($"BATCH_CANCEL n={task.Items.Length} missed");
            return;
        }
        var watch = Stopwatch.StartNew();
        source.Cancel();
        try
        {
            await freeze;
            Console.WriteLine($"BATCH_CANCEL n={task.Items.Length} missed");
        }
        catch (OperationCanceledException) when (freeze.IsCanceled)
        {
            double ms = watch.Elapsed.TotalMilliseconds;
            Assert.IsTrue(task.Items.All(i => i.SourceDigest == null && i.OutputPath == null));
            Console.WriteLine(FormattableString.Invariant($"BATCH_CANCEL n={task.Items.Length} afterRequestMs={ms:F2}"));
        }
    }
}
