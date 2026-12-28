using System.Text.Json;
using Vestige.Imaging;
using Vestige.Library;
using static Vestige.Tests.FinalOnlyExportTests;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class LegacyBatchVersionTests
{
    [TestMethod]
    public async Task CorruptPlanCannotBecomeLegacyAndIntactPlanReopensAsJpeg()
    {
        using var ws = new TestWorkspace();
        PhotoTaskStore Store() => new(Path.Combine(ws.Root, "tasks"));
        var library = new ProcessedLibrary(Path.Combine(ws.Root, "library.db"));
        var archive = new DevelopArchive(Path.Combine(ws.Root, "edits.db"));
        var file = Source(ws);
        string output = Path.Combine(ws.Root, "out");
        string payload = JsonSerializer.Serialize(new { Sync = false, Jpeg = true,
            Settings = Convert.ToBase64String(DevelopRecipe.Encode(Edit)) });
        var now = DateTimeOffset.UtcNow;
        var frozen = await DevelopExportPlan.FreezeAsync(new("planned", "批量调色导出", output, payload, now, now,
            [new(file.RelativePath, file.FullPath, file.Length, file.ModifiedTicks, "pending")]), archive, default);
        var data = System.Text.Json.Nodes.JsonNode.Parse(frozen.Payload)!;
        data["Checksum"] = "damaged";
        Store().Save(frozen with { Payload = data.ToJsonString() });
        var broken = Store().LoadPending().Single();
        Assert.IsFalse(DevelopExportPlan.IsLegacy(broken));
        await Assert.ThrowsAsync<InvalidDataException>(() => PhotoTaskRecovery.ResumeAsync(broken, Store(),
            _ => Assert.Fail("Corrupt plan started"), default, library, archive));
        Assert.AreEqual(broken.Payload, Store().LoadPending().Single().Payload);
        Assert.IsEmpty(library.Search(null, null));
        Assert.IsFalse(Directory.Exists(output));

        // The encoder takes its format from the path. Mutable progress must not redirect the plan.
        foreach (string target in new[] { Path.Combine(output, "wrong.png"),
            Path.Combine(output, "..", "outside.jpg"), Path.Combine(ws.Root, "out2", "outside.jpg") })
        {
            var redirected = frozen with { Items = [frozen.Items[0] with { OutputPath = target }] };
            await Assert.ThrowsAsync<InvalidDataException>(() => PhotoTaskRecovery.ResumeAsync(redirected,
                Store(), _ => { }, default, library, archive));
            Assert.IsFalse(File.Exists(target));
            Assert.IsEmpty(library.Search(null, null));
        }

        Store().Save(frozen);
        var result = await PhotoTaskRecovery.ResumeAsync(Store().LoadPending().Single(), Store(), _ => { },
            default, library, archive);
        Assert.AreEqual(1, result.Succeeded, string.Join(" / ", result.Rows));
        string path = library.Search(null, null).Single().OutputPath;
        Assert.IsTrue(RawFileAssociations.IsJpeg(Path.GetExtension(path)));
        CollectionAssert.AreEqual(new byte[] { 0xff, 0xd8 }, File.ReadAllBytes(path)[..2]);
        Assert.IsEmpty(Store().LoadPending());
    }

    // Both new plans and explicitly rebuilt legacy items must survive further edits.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ResumePreservesCompletedOutputAndOnlyUsesConfirmedPlan(bool legacy)
    {
        using var ws = new TestWorkspace();
        PhotoTaskStore Tasks() => new(Path.Combine(ws.Root, "tasks"));
        ProcessedLibrary Library() => new(Path.Combine(ws.Root, "library.db"));
        DevelopArchive History() => new(Path.Combine(ws.Root, "edits.db"));
        string Output(string name) => Path.Combine(ws.Root, name + ".png");
        var a = Source(ws);
        string path = Path.Combine(ws.Root, "copy.dng");
        File.Copy(a.FullPath, path);
        var b = Photo(path);
        var raw = await RawDevelopDecoder.SelectAsync(b);
        string digest = raw.SourceDigest;
        string Key(PhotoFile file) => DevelopArchive.Key(file.FullPath, digest);
        var planned = Edit with { Exposure = 25 };
        var later = Edit with { Exposure = 75 };
        History().Save(Key(a), 0, new(Edit, [], [], []), a.FullPath, digest);
        History().Save(Key(b), 0, new(planned, [], [], []), b.FullPath, digest);
        PhotoTaskItem Item(PhotoFile file, string name) => new(file.RelativePath, file.FullPath, file.Length,
            file.ModifiedTicks, "pending", Output(name), SourceDigest: digest);
        var payload = JsonSerializer.Serialize(new { Sync = false, Groups = (int)SyncGroup.Tones, Jpeg = false,
            Settings = Convert.ToBase64String(DevelopRecipe.Encode(Edit)), Source = a.FullPath });
        var now = DateTimeOffset.UtcNow;
        var task = new PhotoTaskRecord(Guid.NewGuid().ToString("N"), "批量调色导出", ws.Root, payload, now, now,
            [Item(a, "first"), Item(b, "second")]);
        Tasks().Save(await DevelopExportPlan.FreezeAsync(task, History(), default));
        using var stop = new CancellationTokenSource();
        var first = await PhotoTaskRecovery.ResumeAsync(Tasks().LoadPending().Single(), Tasks(), update =>
        {
            if (update.Phase == "项目已完成") stop.Cancel();
        }, stop.Token, Library(), History());
        Assert.AreEqual((1, 1, 0), (first.Succeeded, first.Pending, first.Failed));
        var pending = Tasks().LoadPending().Single();
        Assert.AreEqual(("succeeded", "pending"), (pending.Items[0].Status, pending.Items[1].Status));
        Assert.IsFalse(File.Exists(Output("second")));
        byte[] original = File.ReadAllBytes(Output("first"));
        var row = Library().Search(null, null).Single();
        foreach (var file in new[] { a, b }) History().Save(Key(file), 1, new(later, [], [], []));
        if (legacy)
        {
            Tasks().Save(pending with { Payload = payload });
            pending = Tasks().LoadPending().Single();
            await Assert.ThrowsAsync<InvalidDataException>(() => PhotoTaskRecovery.ResumeAsync(pending, Tasks(),
                _ => Assert.Fail("Unconfirmed work started"), default, Library(), History()));
            Assert.AreEqual(payload, Tasks().LoadPending().Single().Payload);
            Assert.IsFalse(File.Exists(Output("second")));
            Assert.AreEqual(row, Library().Search(null, null).Single());
            Tasks().Save(await DevelopExportPlan.FreezeAsync(pending, History(), default));
            pending = Tasks().LoadPending().Single();
            History().Save(Key(b), 2, new(Edit, [], [], []));
        }
        var result = await PhotoTaskRecovery.ResumeAsync(pending, Tasks(), _ => { }, default, Library(), History());
        Assert.AreEqual((2, 0, 0), (result.Succeeded, result.Failed, result.Warnings), string.Join(" / ", result.Rows));
        Assert.IsEmpty(Tasks().LoadPending());
        var rows = Library().Search(null, null);
        Assert.AreEqual(2, rows.Count());
        Assert.AreEqual(row, rows.Single(r => r.OutputPath == Output("first")));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(Output("first")));
        static byte[] Pixels(string path)
        {
            var image = FramePhoto.Load(Photo(path)).Image;
            int stride = (image.PixelWidth * image.Format.BitsPerPixel + 7) / 8;
            var bytes = new byte[stride * image.PixelHeight];
            image.CopyPixels(bytes, stride, 0);
            return bytes;
        }
        async Task<byte[]> Render(DevelopSettings edit, string name) => Pixels(
            await DevelopExport.SaveRawAsync(raw, edit, Output(name), 128, 96, default));
        CollectionAssert.AreEqual(await Render(Edit, "batch"), Pixels(Output("first")));
        byte[] before = await Render(planned, "planned"), after = await Render(later, "later");
        CollectionAssert.AreNotEqual(before, after);
        var actual = Pixels(Output("second"));
        CollectionAssert.AreNotEqual(Pixels(Output("first")), actual);
        CollectionAssert.AreEqual(legacy ? after : before, actual);
    }
}
