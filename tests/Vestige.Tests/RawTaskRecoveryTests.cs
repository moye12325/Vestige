using System.Text.Json;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class RawTaskRecoveryTests
{
    [TestMethod]
    public async Task CancelAfterSecondUnpackThenReopenAndFinishOnlyOutstandingRawExports()
    {
        using var ws = new TestWorkspace();
        string output = Path.Combine(ws.Root, "输出");
        string historyPath = Path.Combine(ws.Root, "develop.db");
        string libraryPath = Path.Combine(ws.Root, "processed.db");
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        var catalog = new ProcessedLibrary(libraryPath);
        var originals = new List<byte[]>();
        var items = new List<PhotoTaskItem>();
        for (int index = 1; index <= 3; index++)
        {
            string path = Path.Combine(ws.Root, $"合成 {index}.dng");
            SyntheticDng.Write(path);
            originals.Add(File.ReadAllBytes(path));
            var file = new FileInfo(path);
            items.Add(new(file.Name, path, file.Length, file.LastWriteTimeUtc.Ticks, "pending"));
        }
        string payload = JsonSerializer.Serialize(new
        {
            Sync = false, Groups = 0, Jpeg = false,
            Settings = Convert.ToBase64String(DevelopRecipe.Encode(new DevelopSettings()))
        });
        var now = DateTimeOffset.UtcNow;
        store.Save(await DevelopExportPlan.FreezeAsync(new("raw", "批量调色导出", output, payload, now, now,
            items.ToArray()), new DevelopArchive(historyPath), default));
        using var cancel = new CancellationTokenSource();
        var events = new List<TaskProgress>();
        PhotoTaskRecord? duringDecode = null;
        var paused = await PhotoTaskRecovery.ResumeAsync(store.LoadPending().Single(), store, update =>
        {
            events.Add(update);
            if (update.CurrentFile == items[1].FullPath && update.Phase == "正在显影 RAW")
            {
                duringDecode = store.LoadPending().Single();
                cancel.Cancel();
            }
        }, cancel.Token, catalog, new DevelopArchive(historyPath));

        Assert.AreEqual("已取消", events[^1].Phase, string.Join(Environment.NewLine, paused.Rows));
        Assert.AreEqual(1, events[^1].Completed);
        Assert.AreEqual(3, events[^1].Total);
        Assert.IsTrue(events.All(e => e.OutputDirectory == output));
        Assert.IsTrue(events.Any(e => e.Phase == "正在解码 RAW" && e.CurrentFile == items[1].FullPath));
        Assert.IsTrue(events.Any(e => e.Phase == "正在渲染并保存" && e.CurrentFile == items[0].FullPath));
        Assert.AreEqual(new TaskSummary("导出", 3, 1, 0, 0, 2, true, output), paused.GetSummary("导出", true, output));
        Assert.IsNotNull(duringDecode);
        Assert.AreEqual("succeeded", duringDecode.Items[0].Status, "Planning the next output must not revert a previous success.");

        var reopened = new PhotoTaskStore(store.DirectoryPath);
        var pending = reopened.LoadPending().Single();
        CollectionAssert.AreEqual(new[] { "succeeded", "pending", "pending" }, pending.Items.Select(i => i.Status).ToArray());
        var interrupted = pending.Items[1];
        Assert.IsNotNull(interrupted.OutputPath);
        Assert.IsFalse(File.Exists(interrupted.OutputPath));
        Assert.AreEqual(await PhotoTaskFingerprint.ComputeAsync(interrupted.FullPath, default), interrupted.SourceDigest);
        Assert.IsNull(pending.Items[2].OutputPath);
        var first = catalog.Search(null, ProcessedKind.Develop).Single();
        Assert.AreEqual(items[0].FullPath, first.SourcePath);
        Assert.AreEqual(first.OutputPath, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Single());
        var bytes = File.ReadAllBytes(first.OutputPath);
        Assert.IsNotEmpty(bytes);

        var resumedCatalog = new ProcessedLibrary(libraryPath);
        var resumedEvents = new List<TaskProgress>();
        var finished = await PhotoTaskRecovery.ResumeAsync(pending, reopened, resumedEvents.Add, default,
            resumedCatalog, new DevelopArchive(historyPath));
        Assert.AreEqual(3, finished.Succeeded, string.Join(Environment.NewLine, finished.Rows));
        Assert.AreEqual(0, finished.Remaining);
        Assert.AreEqual(2, resumedEvents[^1].Total);
        Assert.AreEqual(2, resumedEvents[^1].Completed);
        Assert.IsFalse(resumedEvents.Any(e => e.CurrentFile == first.SourcePath));
        Assert.IsEmpty(reopened.LoadPending());
        var outputs = resumedCatalog.Search(null, ProcessedKind.Develop);
        Assert.HasCount(3, outputs);
        Assert.AreEqual(first, outputs.Single(o => o.SourcePath == first.SourcePath));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(first.OutputPath));
        Assert.IsTrue(File.Exists(interrupted.OutputPath));
        CollectionAssert.AreEquivalent(outputs.Select(o => o.OutputPath).ToArray(),
            Directory.GetFiles(output, "*", SearchOption.AllDirectories));
        for (int i = 0; i < items.Count; i++)
            CollectionAssert.AreEqual(originals[i], File.ReadAllBytes(items[i].FullPath));
    }
}
