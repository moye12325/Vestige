using System.Text.Json;
using Vestige.Imaging;
using Vestige.Library;
using static Vestige.Tests.FinalOnlyExportTests;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DevelopExportPlanTests
{
    private static PhotoTaskRecord TaskFor(TestWorkspace ws, PhotoFile source)
    {
        var now = DateTimeOffset.UtcNow;
        return new("batch", "批量调色导出", ws.Root, JsonSerializer.Serialize(new
        {
            Sync = false, Groups = 0, Jpeg = false, Settings = Convert.ToBase64String(DevelopRecipe.Encode(Edit))
        }), now, now, [new(source.Name, source.FullPath, source.Length, source.ModifiedTicks, "pending")]);
    }

    [TestMethod]
    public async Task PlannedPixelsSurviveReopenAndLaterEdits()
    {
        using var ws = new TestWorkspace();
        var file = Source(ws);
        var archive = new DevelopArchive(ws.DatabasePath);
        string digest = await PhotoTaskFingerprint.ComputeAsync(file.FullPath, default);
        string key = DevelopArchive.Key(file.FullPath, digest);
        archive.Save(key, 0, new(Edit, [], [], []));
        var batch = new DevelopBatch(archive);
        string folder = Path.Combine(ws.Root, "control");
        Directory.CreateDirectory(folder);
        byte[] expected = Pixels(await batch.ExportAsync(file, folder, default));
        var saved = await DevelopExportPlan.FreezeAsync(TaskFor(ws, file), archive, default);
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        store.Save(saved);
        archive.Save(key, 1, new(new(Exposure: 75), [], [], []));
        var task = store.LoadPending().Single();
        Assert.AreEqual(digest, task.Items.Single().SourceDigest);
        var plan = DevelopExportPlan.Read(task);
        Assert.IsFalse(plan.Jpeg);
        Assert.AreEqual(-12, plan.Get(file.FullPath).Exposure);
        var inaccessible = new DevelopBatch(new DevelopArchive(file.FullPath));
        CollectionAssert.AreEqual(expected, Pixels(await inaccessible.ExportAsync(file, ws.Root, default,
            frozenSettings: plan.Get(file.FullPath))));
        static byte[] Pixels(string path)
        {
            var image = FramePhoto.Load(Photo(path)).Image;
            int stride = (image.PixelWidth * image.Format.BitsPerPixel + 7) / 8;
            var bytes = new byte[stride * image.PixelHeight];
            image.CopyPixels(bytes, stride, 0);
            return bytes;
        }
    }

    [TestMethod]
    public async Task PlanBindsIdentityNotMutableProgressAndCannotBeReplacedWithNewHistory()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var archive = new DevelopArchive(ws.DatabasePath);
        var legacy = TaskFor(ws, source);
        var done = legacy.Items[0] with { FullPath = Path.Combine(ws.Root, "done.dng"), Status = "succeeded" };
        legacy = legacy with { Items = [done, legacy.Items[0]] };
        var saved = await DevelopExportPlan.FreezeAsync(legacy, archive, default);
        Assert.AreEqual(done, saved.Items[0]);
        var pending = saved.Items[1];
        var retry = saved with { Items = [done, pending with { Status = "failed", Error = "retry" }] };
        Assert.AreEqual(0, DevelopExportPlan.Read(retry).Get(source.FullPath).Exposure);
        foreach (var invalid in new[] { legacy, saved with { Id = "other" }, saved with { OutputDirectory = "other" },
            saved with { Payload = "{}" }, saved with { Payload = saved.Payload[..^4] },
            saved with { Items = [pending, done] }, saved with { Items = [done, pending with { SourceDigest = null }] },
            saved with { Items = [done with { Status = "pending" }, pending] },
            saved with { Items = [done, pending with { FullPath = done.FullPath }] } })
            Assert.Throws<InvalidDataException>(() => DevelopExportPlan.Read(invalid));
        await Assert.ThrowsAsync<InvalidDataException>(() => DevelopExportPlan.FreezeAsync(saved, archive, default));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => DevelopExportPlan.FreezeAsync(legacy, archive, cancel.Token));
        await Assert.ThrowsAsync<IOException>(() => DevelopExportPlan.FreezeAsync(legacy with
            { Items = [pending with { SourceDigest = "different" }] }, archive, default));
    }
}
