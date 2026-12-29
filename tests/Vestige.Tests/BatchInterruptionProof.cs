using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

// Only called by tools/BatchCrashProof. Child workspaces are nested inside the parent's
// temporary directory. Neither the child nor the parent accepts any data paths from the CLI.
public static class BatchInterruptionProof
{
    private static readonly string[] Points = ["reserve", "occupied", "unindexed", "published", "result", "committed"];

    public static async Task WriteAsync(string point, Action exit)
    {
        if (!Points.Contains(point)) throw new ArgumentException(nameof(point));
        using var ws = new TestWorkspace();
        var files = Enumerable.Range(0, 3).Select(i => FramingTests.Sample(ws, $"card/{i}.jpg", ramp: i == 1)).ToArray();
        var now = DateTimeOffset.UtcNow;
        var payload = JsonSerializer.Serialize(new { Sync = false, Jpeg = false,
            Settings = Convert.ToBase64String(DevelopRecipe.Encode(new())) });
        string prints = Path.Combine(ws.Root, "prints");
        var legacy = new PhotoTaskRecord("legacy", "批量调色导出", prints, payload, now, now,
            files.Select(f => new PhotoTaskItem(f.RelativePath, f.FullPath, f.Length, f.ModifiedTicks, "pending")).ToArray());
        new PhotoTaskStore(Path.Combine(ws.Root, "tasks")).Save(legacy);
        var archive = new DevelopArchive(ws.DatabasePath);
        var task = await DevelopExportPlan.FreezeAsync(legacy with { Id = "probe" }, archive, default);
        var settings = DevelopExportPlan.Read(task);
        var library = new ProcessedLibrary(Path.Combine(ws.Root, "catalog.db"));
        using var ledger = BatchLedgerProbe.Create(Path.Combine(ws.Root, "ledger.db"), task);
        for (int i = 0; i < 2; i++)
        {
            var file = files[i];
            string target = ManagedPhotoSave.PlanTarget(prints, file.FullPath, ProcessedKind.Develop,
                DevelopExport.Name(file), library);
            var item = task.Items[i] with { OutputPath = target };
            ledger.Save(i, item, i == 1 && point == "reserve" ? exit : null);
            if (i == 1 && point == "occupied")
            {
                using (var foreign = new FileStream(target, FileMode.CreateNew)) foreign.Write([9, 8, 7]);
                exit();
            }
            // Use the actual publication path without the ManagedPhotoSave registration.
            if (i == 1 && point == "unindexed")
            {
                await DevelopExport.SaveAsync(file, settings.Get(file.FullPath), target, default, item.SourceDigest);
                exit();
            }
            await new DevelopBatch(archive).ExportAsync(file, prints, default,
                expectedKey: DevelopArchive.Key(file.FullPath, item.SourceDigest!), managed: true,
                preferredOutputPath: target, library: library, frozenSettings: settings.Get(file.FullPath),
                published: (_, _) => { if (i == 1 && point == "published") exit(); });
            ledger.Save(i, item with { Status = "succeeded" }, i == 1 && point == "result" ? exit : null);
            if (i == 1 && point == "committed") exit();
        }
        throw new InvalidOperationException("Missed the interruption.");
    }

    private static byte[] Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }

    public static async Task VerifyAsync(string executable)
    {
        foreach (string point in Points)
        {
            using var outer = new TestWorkspace();
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("--worker");
            start.ArgumentList.Add(point);
            start.Environment["TMP"] = start.Environment["TEMP"] = outer.Root;
            using var child = Process.Start(start) ?? throw new InvalidOperationException();
            await child.WaitForExitAsync();
            Assert.AreEqual(73, child.ExitCode);
            string root = Directory.GetDirectories(Path.Combine(outer.Root, "Vestige.Tests")).Single();
            await VerifyWorkspaceAsync(root, point);
            Console.WriteLine($"Exit and recovery passed: {point}");
        }
    }

    private static async Task VerifyWorkspaceAsync(string root, string point)
    {
        string path = Path.Combine(root, "ledger.db");
        Assert.IsGreaterThan(0L, new FileInfo(path + "-wal").Length);
        var store = new PhotoTaskStore(Path.Combine(root, "tasks"));
        string old = Path.Combine(store.DirectoryPath, "legacy.json");
        byte[] original = Hash(old);
        var library = new ProcessedLibrary(Path.Combine(root, "catalog.db"));
        var archive = new DevelopArchive(Path.Combine(root, "state", "review.db"));
        PhotoTaskRecord task;
        using (var ledger = BatchLedgerProbe.Open(path, "probe"))
        {
            task = ledger.Task;
            Assert.AreEqual(point switch { "reserve" => 3, "committed" => 5, _ => 4 }, ledger.Writes);
            Assert.IsFalse(ledger.Finished);
        }
        bool blocked = point is "occupied" or "unindexed" or "published" or "result";
        bool unregistered = point is "occupied" or "unindexed";
        Assert.AreEqual("succeeded", task.Items[0].Status);
        Assert.AreEqual(point == "committed" ? "succeeded" : "pending", task.Items[1].Status);
        Assert.AreEqual(point == "reserve", task.Items[1].OutputPath == null);
        Assert.AreEqual("pending", task.Items[2].Status);
        Assert.IsNull(task.Items[2].OutputPath);
        var existing = Directory.GetFiles(task.OutputDirectory!, "*", SearchOption.AllDirectories).ToDictionary(p => p, Hash);
        Assert.HasCount(point == "reserve" ? 1 : 2, existing);
        var catalog = library.Search(null, null).ToArray();
        Assert.HasCount(point == "reserve" || unregistered ? 1 : 2, catalog);
        // Bridge the verified snapshot into a disposable JSON store, not the live task store.
        store.Save(task);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var saved = store.LoadPending().Single(t => t.Id == "probe");
            var recovered = await PhotoTaskRecovery.ResumeAsync(saved, store, _ => { }, default, library, archive);
            Assert.AreEqual(blocked ? (2, 1) : (3, 0), (recovered.Succeeded, recovered.Failed));
            Assert.AreEqual(unregistered ? 2 : 3, library.CountAll());
            Assert.HasCount(3, Directory.GetFiles(task.OutputDirectory!, "*", SearchOption.AllDirectories));
            foreach (var pair in existing) CollectionAssert.AreEqual(pair.Value, Hash(pair.Key));
            foreach (var row in catalog) CollectionAssert.Contains(library.Search(null, null).ToArray(), row);
            foreach (var item in task.Items)
                Assert.AreEqual(item.SourceDigest, await PhotoTaskFingerprint.ComputeAsync(item.FullPath, default));
            CollectionAssert.AreEqual(original, Hash(old));
            Assert.IsTrue(DevelopExportPlan.IsLegacy(store.LoadPending().Single(t => t.Id == "legacy")));
            if (!blocked)
            {
                Assert.HasCount(1, store.LoadPending());
                break;
            }
            var next = store.LoadPending().Single(t => t.Id == "probe");
            Assert.AreEqual("failed", next.Items[1].Status);
            Assert.Contains(next.Items[1].OutputPath!, next.Items[1].Error!);
            Assert.AreEqual(task.Items[1].OutputPath, next.Items[1].OutputPath);
            Assert.AreEqual("succeeded", next.Items[2].Status);
        }
    }
}
