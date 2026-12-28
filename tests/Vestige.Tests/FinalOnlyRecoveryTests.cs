using System.Text.Json;
using Vestige.Imaging;
using Vestige.Library;
using static Vestige.Tests.FinalOnlyExportTests;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class FinalOnlyRecoveryTests
{
    // Open new instances on every read. No Local stores or in-memory substitutes.
    private static ProcessedLibrary Library(TestWorkspace ws) => new(Path.Combine(ws.Root, "processed.db"));
    private static DevelopArchive Archive(TestWorkspace ws) => new(Path.Combine(ws.Root, "develop.db"));
    private static PhotoTaskStore Tasks(TestWorkspace ws) => new(Path.Combine(ws.Root, "tasks"));
    private static FramePresets Presets(TestWorkspace ws) => new(Path.Combine(ws.Root, "presets.json"));
    private static string Prints(TestWorkspace ws) => Path.Combine(ws.Root, "prints");

    private static void OnlyPrints(TestWorkspace ws, params string[] paths) =>
        CollectionAssert.AreEquivalent(paths, Directory.GetFiles(Prints(ws), "*", SearchOption.AllDirectories));

    private static async Task<RawDevelopDecoder> SelectAndArchiveAsync(TestWorkspace ws, PhotoFile source)
    {
        var raw = await RawDevelopDecoder.SelectAsync(source);
        Archive(ws).Save(DevelopArchive.Key(source.FullPath, raw.SourceDigest), 0,
            new(Edit, [], [], []), source.FullPath, raw.SourceDigest);
        return raw;
    }

    private static void AssertHistory(TestWorkspace ws, string source, string digest)
    {
        string key = DevelopArchive.Key(source, digest);
        Assert.AreEqual(new DevelopArchive.Match(key, source, digest, 1), Archive(ws).FindByDigest(digest).Single());
        var entry = Archive(ws).Load(key)!;
        Assert.AreEqual(1L, entry.Revision);
        CollectionAssert.AreEqual(DevelopRecipe.Encode(Edit), DevelopRecipe.Encode(entry.State.Current));
    }

    private static ProcessedOutput AssertFrame(TestWorkspace ws, string source, string path)
    {
        var library = Library(ws);
        var row = library.Search(null, null).Single();
        Assert.AreEqual(ProcessedKind.Frame, row.Kind);
        Assert.AreEqual(path, row.OutputPath);
        Assert.AreEqual(source, row.InputPath);
        Assert.AreEqual(source, row.SourcePath);
        Assert.AreEqual(source, library.ResolveSource(path));
        return row;
    }

    private static Task<ManagedSaveResult> SaveAsync(TestWorkspace ws, PhotoFile source, RawDevelopDecoder raw,
        string? target = null, CancellationToken token = default) =>
        new ManagedPhotoSave(Library(ws)).SaveAsync(Prints(ws), source.FullPath, ProcessedKind.Frame,
            "source-装裱.png", (path, cancellation) => SaveFinalAsync(raw, path, cancellation), token, target);

    [TestMethod]
    public async Task ReopenResolvesRawButHistoryAndNamedPresetAreNotPinnedToPrint()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var raw = await SelectAndArchiveAsync(ws, source);
        Presets(ws).Save("gallery", Style);
        var saved = await SaveAsync(ws, source, raw);
        Assert.IsNull(saved.Warning);
        OnlyPrints(ws, saved.Path);
        ReadPrint(saved.Path, (await raw.DecodeAsync(32, 16)).Capture);

        var row = AssertFrame(ws, source.FullPath, saved.Path);
        string digest = await PhotoTaskFingerprint.ComputeAsync(row.SourcePath, CancellationToken.None);
        Assert.AreEqual(raw.SourceDigest, digest);
        AssertHistory(ws, row.SourcePath, digest);
        Assert.AreEqual(Style, Presets(ws).Get("gallery"));
        Assert.IsEmpty(Tasks(ws).LoadPending());

        // A later edit and a same-name preset replacement leave the very same index row.
        string key = DevelopArchive.Key(row.SourcePath, digest);
        var next = Edit with { Exposure = 20 };
        Archive(ws).Save(key, 1, new(next, [], [], []));
        Presets(ws).Save("gallery", Style with { Border = 3 });
        var latest = Archive(ws).Load(key)!;
        Assert.AreEqual(2L, latest.Revision);
        CollectionAssert.AreEqual(DevelopRecipe.Encode(next), DevelopRecipe.Encode(latest.State.Current));
        Assert.AreEqual(3, Presets(ws).Get("gallery").Border);
        Assert.AreEqual(row, AssertFrame(ws, source.FullPath, saved.Path));
    }

    [TestMethod]
    public async Task CancellationAfterEncodingAndOccupiedTargetLeavePriorPrintAndHistoryIntact()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var raw = await SelectAndArchiveAsync(ws, source);
        var prior = await SaveAsync(ws, source, raw);
        var row = AssertFrame(ws, source.FullPath, prior.Path);
        byte[] bytes = File.ReadAllBytes(prior.Path);
        string target = Path.Combine(Path.GetDirectoryName(prior.Path)!, $"{Guid.NewGuid():N}.png");
        using var cts = new CancellationTokenSource();
        var save = InterruptPublication(target, () => SaveAsync(ws, source, raw, target, cts.Token), cts.Cancel);
        await Assert.ThrowsAsync<OperationCanceledException>(() => save);
        AssertUnchanged();
        await Assert.ThrowsAsync<IOException>(() => SaveAsync(ws, source, raw, prior.Path));
        AssertUnchanged();

        void AssertUnchanged()
        {
            OnlyPrints(ws, prior.Path);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(prior.Path));
            Assert.AreEqual(row, AssertFrame(ws, source.FullPath, prior.Path));
            AssertHistory(ws, source.FullPath, raw.SourceDigest);
            Assert.IsEmpty(Tasks(ws).LoadPending());
        }
    }

    // Stop at the real boundary between the write delegate and RegisterPublished.
    private static async Task<byte[]> PublishWithoutRegistrationAsync(TestWorkspace ws, RawDevelopDecoder raw, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Assert.AreEqual(path, await SaveFinalAsync(raw, path));
        Assert.AreEqual(0, Library(ws).CountAll());
        OnlyPrints(ws, path);
        return File.ReadAllBytes(path);
    }

    [TestMethod]
    public async Task SinglePrintHasNoPendingTaskButExplicitRegistrationCanBeRepeatedWithKnownPaths()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var raw = await SelectAndArchiveAsync(ws, source);
        string target = FrameExport.ManagedDestination(source, Prints(ws), library: Library(ws));
        var bytes = await PublishWithoutRegistrationAsync(ws, raw, target);
        Assert.IsEmpty(Tasks(ws).LoadPending());
        Assert.AreNotEqual(target, ManagedPhotoSave.PlanTarget(Prints(ws), source.FullPath, ProcessedKind.Frame,
            Path.GetFileName(target), Library(ws)), "A fresh save plans a different name, not a repair.");

        using var pin = File.OpenRead(target);
        for (int retry = 0; retry < 2; retry++)
        {
            var save = new ManagedPhotoSave(Library(ws));
            Assert.IsNull(save.RegisterPublished(source.FullPath, target, ProcessedKind.Frame));
            AssertFrame(ws, source.FullPath, target);
            OnlyPrints(ws, target);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(target));
        }
        AssertHistory(ws, source.FullPath, raw.SourceDigest);
    }

    // Probe only the existing batch contract. The single-print path does NOT create this task.
    private static string SavePendingFrame(TestWorkspace ws, PhotoFile source, string digest)
    {
        string folder = Prints(ws);
        string target = FrameExport.ManagedDestination(source, folder, library: Library(ws));
        var now = DateTimeOffset.UtcNow;
        var payload = JsonSerializer.Serialize(new { Jpeg = false, Style, MarkPng = (string?)null, Folder = folder });
        Tasks(ws).Save(new("frame", "批量装裱导出", folder, payload, now, now,
            [new(source.RelativePath, source.FullPath, source.Length, source.ModifiedTicks, "pending",
                OutputPath: target, SourceDigest: digest)]));
        return target;
    }

    private static Task<PhotoBatch> ResumeAsync(TestWorkspace ws)
    {
        var store = Tasks(ws);
        var pending = store.LoadPending().Single();
        using var payload = JsonDocument.Parse(pending.Payload);
        Assert.AreEqual(Style, payload.RootElement.GetProperty("Style").Deserialize<FrameStyle>());
        return PhotoTaskRecovery.ResumeAsync(pending, store, _ => { }, CancellationToken.None, Library(ws), Archive(ws));
    }

    [TestMethod]
    public async Task PendingBatchCannotClaimEvenARealPrintWithoutProof()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var raw = await SelectAndArchiveAsync(ws, source);
        string target = SavePendingFrame(ws, source, raw.SourceDigest);
        var bytes = await PublishWithoutRegistrationAsync(ws, raw, target);
        using var pin = File.OpenRead(target);
        var resumed = await ResumeAsync(ws);
        Assert.AreEqual((0, 1, 0), (resumed.Succeeded, resumed.Failed, resumed.Warnings));
        StringAssert.Contains(resumed.Rows.Single(), "预留输出");
        var failed = Tasks(ws).LoadPending().Single().Items.Single();
        Assert.AreEqual(("failed", target), (failed.Status, failed.OutputPath));
        Assert.AreEqual(0, Library(ws).CountAll());
        OnlyPrints(ws, target);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(target));
        AssertHistory(ws, source.FullPath, raw.SourceDigest);
    }

    [TestMethod]
    public async Task PendingBatchCannotRenderMissingPrintFromDngAndHistory()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var raw = await SelectAndArchiveAsync(ws, source);
        string target = SavePendingFrame(ws, source, raw.SourceDigest);
        var resumed = await ResumeAsync(ws);
        Assert.AreEqual(1, resumed.Failed);
        StringAssert.Contains(resumed.Rows.Single(), "装裱仅支持 JPG / JPEG / PNG");
        var item = Tasks(ws).LoadPending().Single().Items.Single();
        Assert.AreEqual("failed", item.Status);
        Assert.AreEqual(target, item.OutputPath);
        Assert.AreEqual(0, Library(ws).CountAll());
        OnlyPrints(ws);
        AssertHistory(ws, source.FullPath, raw.SourceDigest);
    }

    [TestMethod]
    public async Task ChangedDngWithSameSizeAndTimeBlocksReconciliationAndKeepsOldRecords()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var raw = await SelectAndArchiveAsync(ws, source);
        var prior = await SaveAsync(ws, source, raw, Path.Combine(Prints(ws), "prior.png"));
        var row = AssertFrame(ws, source.FullPath, prior.Path);
        var previousBytes = File.ReadAllBytes(prior.Path);
        string target = SavePendingFrame(ws, source, raw.SourceDigest);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await SaveFinalAsync(raw, target);
        var bytes = File.ReadAllBytes(target);

        var changed = File.ReadAllBytes(source.FullPath);
        changed[^4] ^= 1;
        File.WriteAllBytes(source.FullPath, changed);
        File.SetLastWriteTimeUtc(source.FullPath, new DateTime(source.ModifiedTicks, DateTimeKind.Utc));
        Assert.AreEqual(source, Photo(source.FullPath));
        var resumed = await ResumeAsync(ws);
        Assert.AreEqual(1, resumed.Failed);
        StringAssert.Contains(resumed.Rows.Single(), "源文件内容在任务中断后发生变化");
        var item = Tasks(ws).LoadPending().Single().Items.Single();
        Assert.AreEqual("failed", item.Status);
        Assert.AreEqual(raw.SourceDigest, item.SourceDigest);
        Assert.AreEqual(target, item.OutputPath);
        Assert.AreEqual(row, AssertFrame(ws, source.FullPath, prior.Path));
        OnlyPrints(ws, prior.Path, target);
        CollectionAssert.AreEqual(previousBytes, File.ReadAllBytes(prior.Path));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(target));
        CollectionAssert.AreEqual(changed, File.ReadAllBytes(source.FullPath));
        AssertHistory(ws, source.FullPath, raw.SourceDigest);
        string digest = await PhotoTaskFingerprint.ComputeAsync(source.FullPath, CancellationToken.None);
        Assert.AreNotEqual(raw.SourceDigest, digest);
        Assert.IsNull(Archive(ws).Load(DevelopArchive.Key(source.FullPath, digest)));
    }

    [TestMethod]
    public async Task RecoveryPreservesAnotherSourcesRegisteredPrintAtPlannedPath()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var raw = await SelectAndArchiveAsync(ws, source);
        string target = SavePendingFrame(ws, source, raw.SourceDigest);

        // A different RAW wins the race after planning. Its print and index row are both real.
        var otherBytes = File.ReadAllBytes(source.FullPath);
        otherBytes[^4] ^= 1;
        var other = Photo(ws.CreateFile("other.dng", otherBytes));
        var winner = await SelectAndArchiveAsync(ws, other);
        Assert.AreNotEqual(raw.SourceDigest, winner.SourceDigest);
        var saved = await SaveAsync(ws, other, winner, target);
        Assert.IsNull(saved.Warning);
        var original = AssertFrame(ws, other.FullPath, target);
        var bytes = File.ReadAllBytes(target);

        for (int attempt = 0; attempt < 2; attempt++)
        {
            var resumed = await ResumeAsync(ws);
            Assert.AreEqual(0, resumed.Succeeded);
            Assert.AreEqual(1, resumed.Failed);
            StringAssert.Contains(resumed.Rows.Single(), "预留输出");
            var failed = Tasks(ws).LoadPending().Single().Items.Single();
            Assert.AreEqual("failed", failed.Status);
            Assert.AreEqual(target, failed.OutputPath);
            OnlyPrints(ws, target);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(target));
            Assert.AreEqual(original, AssertFrame(ws, other.FullPath, target));
        }
        AssertHistory(ws, source.FullPath, raw.SourceDigest);
        AssertHistory(ws, other.FullPath, winner.SourceDigest);
    }
}
