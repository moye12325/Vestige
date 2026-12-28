using System.Security.Cryptography;
using System.Text.Json;
using Vestige.Imaging;
using Vestige.Library;
using static Vestige.Tests.FinalOnlyExportTests;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PublicationIdentityTests
{
    private static readonly DevelopSettings OtherEdit = Edit with { Exposure = 20 };
    private static readonly FrameStyle OtherStyle = Style with { Border = 3 };

    private static DevelopArchive Archive(TestWorkspace ws) => new(Path.Combine(ws.Root, "edits.db"));
    private static ProcessedLibrary Library(TestWorkspace ws) => new(Path.Combine(ws.Root, "processed.db"));
    private static PhotoTaskStore Tasks(TestWorkspace ws) => new(Path.Combine(ws.Root, "tasks"));

    private static string FramePayload(string folder, FrameStyle style, string? mark) =>
        JsonSerializer.Serialize(new { Jpeg = false, Style = style, MarkPng = mark, Folder = folder });

    private static PhotoTaskRecord Plan(PhotoFile input, string digest, string target, bool frame)
    {
        string folder = Path.GetDirectoryName(target)!;
        string payload = frame
            ? FramePayload(folder, Style, null)
            : JsonSerializer.Serialize(new { Sync = false, Groups = (int)SyncGroup.Tones, Jpeg = false,
                Settings = Convert.ToBase64String(DevelopRecipe.Encode(Edit)), Source = input.FullPath });
        var now = DateTimeOffset.UtcNow;
        return new(Guid.NewGuid().ToString("N"), frame ? "批量装裱导出" : "批量调色导出", folder, payload, now, now,
            [new(input.RelativePath, input.FullPath, input.Length, input.ModifiedTicks, "pending",
                OutputPath: target, SourceDigest: digest)]);
    }

    private static Task<PhotoBatch> ResumeAsync(TestWorkspace ws, CancellationToken token = default)
    {
        var store = Tasks(ws);
        return PhotoTaskRecovery.ResumeAsync(store.LoadPending().Single(), store, _ => { },
            token, Library(ws), Archive(ws));
    }

    private static async Task ResumeOneAsync(TestWorkspace ws)
    {
        var result = await ResumeAsync(ws);
        Assert.AreEqual((1, 0, 0), (result.Succeeded, result.Failed, result.Warnings), result.Rows.Single());
        Assert.IsEmpty(Tasks(ws).LoadPending());
    }

    private static byte[] Pixels(string path)
    {
        var image = FramePhoto.Load(Photo(path)).Image;
        int stride = (image.PixelWidth * image.Format.BitsPerPixel + 7) / 8;
        var bytes = new byte[stride * image.PixelHeight];
        image.CopyPixels(bytes, stride, 0);
        return bytes;
    }

    // Characterization, not the desired recovery policy. The no-collision control really renders.
    [TestMethod]
    [DataRow(false, "non-image")]
    [DataRow(true, "non-image")]
    [DataRow(false, "unregistered")]
    [DataRow(true, "unregistered")]
    [DataRow(false, "registered")]
    [DataRow(true, "registered")]
    public async Task DevelopRefusesOccupiedTargetsWhileFrameStillCreditsUnprovenFiles(bool frame, string occupant)
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var raw = await RawDevelopDecoder.SelectAsync(source);
        string key = DevelopArchive.Key(source.FullPath, raw.SourceDigest);
        Archive(ws).Save(key, 0, new(Edit, [], [], []), source.FullPath, raw.SourceDigest);
        var input = frame ? Photo(await DevelopExport.SaveRawAsync(raw, Edit, Path.Combine(ws.Root, "input.png"),
            128, 96, default)) : source;
        string digest = await PhotoTaskFingerprint.ComputeAsync(input.FullPath, default);
        string control = Path.Combine(ws.Root, "control.png");
        string target = Path.Combine(ws.Root, "reserved.png");
        var plan = Plan(input, digest, target, frame);
        var reference = Plan(input, digest, control, frame);
        if (!frame)
        {
            reference = await DevelopExportPlan.FreezeAsync(reference, Archive(ws), default);
            plan = await DevelopExportPlan.FreezeAsync(plan, Archive(ws), default);
        }
        Tasks(ws).Save(reference);
        await ResumeOneAsync(ws);
        var controlRow = Library(ws).Search(null, null).Single();
        Assert.AreEqual(control, controlRow.OutputPath);

        Tasks(ws).Save(plan);
        var kind = frame ? ProcessedKind.Frame : ProcessedKind.Develop;
        if (occupant == "non-image") File.WriteAllBytes(target, [1, 2, 3]);
        else
        {
            if (frame) await FrameExport.SaveToAsync(input, OtherStyle, target, default, digest);
            else await DevelopExport.SaveRawAsync(raw, OtherEdit, target, 128, 96, default);
            Assert.IsFalse(Pixels(control).SequenceEqual(Pixels(target)));
            if (occupant == "registered")
                Assert.IsNull(new ManagedPhotoSave(Library(ws)).RegisterPublished(input.FullPath, target, kind));
        }
        var prior = Library(ws).Search(null, null).SingleOrDefault(row => row.OutputPath == target);
        Assert.AreEqual(occupant == "registered", prior != null);
        byte[] before = File.ReadAllBytes(target);
        using var pin = File.OpenRead(target);
        if (!frame)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var blocked = await ResumeAsync(ws);
                Assert.AreEqual((0, 1), (blocked.Succeeded, blocked.Failed));
                var remaining = Library(ws).Search(null, null);
                Assert.Contains(controlRow, remaining);
                Assert.AreEqual(prior, remaining.SingleOrDefault(row => row.OutputPath == target));
                CollectionAssert.AreEqual(before, File.ReadAllBytes(target));
            }
            return;
        }
        await ResumeOneAsync(ws);

        var rows = Library(ws).Search(null, null);
        Assert.HasCount(2, rows);
        Assert.Contains(controlRow, rows);
        var credited = rows.Single(row => row.OutputPath == target);
        Assert.AreEqual((input.FullPath, input.FullPath, kind), (credited.SourcePath, credited.InputPath, credited.Kind));
        if (prior != null) Assert.AreEqual(prior, credited);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(target));
        Assert.AreEqual(digest, await PhotoTaskFingerprint.ComputeAsync(input.FullPath, default));
        var history = Archive(ws).Load(key)!;
        Assert.AreEqual(1L, history.Revision);
        CollectionAssert.AreEqual(DevelopRecipe.Encode(Edit), DevelopRecipe.Encode(history.State.Current));
    }

    [TestMethod]
    public async Task MissingDevelopOutputUsesFrozenEditNotLatestHistory()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var raw = await RawDevelopDecoder.SelectAsync(source);
        string key = DevelopArchive.Key(source.FullPath, raw.SourceDigest);
        string target = Path.Combine(ws.Root, "reserved.png");
        Archive(ws).Save(key, 0, new(Edit, [], [], []), source.FullPath, raw.SourceDigest);
        Tasks(ws).Save(await DevelopExportPlan.FreezeAsync(Plan(source, raw.SourceDigest, target, frame: false), Archive(ws), default));
        Archive(ws).Save(key, 1, new(OtherEdit, [], [], []));
        string first = await DevelopExport.SaveRawAsync(raw, Edit, Path.Combine(ws.Root, "first.png"), 128, 96, default);
        string next = await DevelopExport.SaveRawAsync(raw, OtherEdit, Path.Combine(ws.Root, "next.png"), 128, 96, default);
        await ResumeOneAsync(ws);
        Assert.IsFalse(Pixels(next).SequenceEqual(Pixels(target)));
        CollectionAssert.AreEqual(Pixels(first), Pixels(target));
    }

    // Test measurements only. No change to task JSON, no substitute for reconciliation.
    private sealed record FileEvidence(KeptRawFiles.FileId Id, long Length, string Sha256);
    private sealed record Publication(string TaskId, int Ordinal, string Operation, string Target,
        string Original, string OriginalDigest, string Input, string InputDigest, string Recipe,
        string Payload, FileEvidence Output)
    {
        public string Fingerprint() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this)));
    }

    private static FileEvidence Measure(string path)
    {
        string folder = Path.GetDirectoryName(path)!;
        using var pins = new KeptRawFiles();
        pins.PinDirectory(folder);
        var snapshot = KeptRawFiles.Snapshot(folder, path);
        using var stream = KeptRawFiles.OpenVerified(folder, snapshot);
        return new(snapshot.Id, stream.Length, Convert.ToHexString(SHA256.HashData(stream)));
    }

    [TestMethod]
    public async Task PendingAfterCancellationRefusesAByteIdenticalCopyOnRetry()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        string digest = await PhotoTaskFingerprint.ComputeAsync(source.FullPath, default);
        string folder = Directory.CreateDirectory(Path.Combine(ws.Root, "prints")).FullName;
        string target = Path.Combine(folder, $"{Guid.NewGuid():N}.png");
        var plan = Plan(source, digest, target, frame: false);
        Archive(ws).Save(DevelopArchive.Key(source.FullPath, digest), 0, new(Edit, [], [], []), source.FullPath, digest);
        Tasks(ws).Save(await DevelopExportPlan.FreezeAsync(plan, Archive(ws), default));
        using var cancel = new CancellationTokenSource();
        FileEvidence? staged = null;
        var result = await InterruptPublication(target, () => ResumeAsync(ws, cancel.Token), () =>
        {
            string path = Directory.GetFiles(folder, ".vestige-*.tmp").Single();
            staged = Measure(path);
            File.Copy(path, target);
            cancel.Cancel();
        });
        Assert.AreEqual((0, 0, 1), (result.Succeeded, result.Failed, result.Pending));
        Assert.AreEqual(plan.Items.Single(), Tasks(ws).LoadPending().Single().Items.Single());
        Assert.AreEqual(0, Library(ws).CountAll());
        Assert.IsEmpty(Directory.GetFiles(folder, ".vestige-*.tmp"));
        Assert.IsNotNull(staged);
        var competitor = Measure(target);
        Assert.AreEqual(staged.Sha256, competitor.Sha256);
        Assert.AreNotEqual(staged.Id, competitor.Id);

        var retry = await ResumeAsync(ws);
        Assert.AreEqual((0, 1), (retry.Succeeded, retry.Failed));
        Assert.AreEqual(competitor, Measure(target));
        Assert.IsEmpty(Library(ws).Search(null, ProcessedKind.Develop));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task StagedEvidenceBindsTaskAndFrozenEditsButDigestAloneCannotIdentifyPublisher(bool copyWins)
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        string digest = await PhotoTaskFingerprint.ComputeAsync(source.FullPath, default);
        string key = DevelopArchive.Key(source.FullPath, digest);
        Archive(ws).Save(key, 0, new(Edit, [], [], []), source.FullPath, digest);
        string? recipe = null;
        string developed = await new DevelopBatch(Archive(ws)).ExportAsync(source, ws.Root, default,
            managed: true, library: Library(ws), published: (_, applied) =>
                recipe = Convert.ToBase64String(DevelopRecipe.Encode(applied)));
        Assert.IsNotNull(recipe);
        var input = Photo(developed);
        string inputDigest = await PhotoTaskFingerprint.ComputeAsync(developed, default);
        string folder = Directory.CreateDirectory(Path.Combine(ws.Root, "prints")).FullName;
        string target = Path.Combine(folder, $"{Guid.NewGuid():N}.png");
        string presets = Path.Combine(ws.Root, "presets.json");
        var style = Style with { BottomLeft = FrameSlotContent.Mark, Mark = FrameMark.Load(developed) };
        new FramePresets(presets).Save("gallery", style);
        string mark = Convert.ToBase64String(FrameMark.Encode(style.Mark));
        var plan = Plan(input, inputDigest, target, frame: true) with { Payload = FramePayload(folder, style, mark) };
        Tasks(ws).Save(plan);

        // Observe the closed, flushed encoder output behind the real per-stem publish mutex.
        // The test owns the only writer in this directory. Production must not glob for staging files.
        string evidence = Path.Combine(ws.Root, "measurement.json");
        string? expected = null;
        var result = await InterruptPublication(target, () => ResumeAsync(ws), () =>
        {
            var task = Tasks(ws).LoadPending().Single();
            var item = task.Items.Single();
            string staging = Directory.GetFiles(folder, ".vestige-*.tmp").Single();
            var staged = new Publication(task.Id, 1, task.Operation, item.OutputPath!, source.FullPath,
                digest, item.FullPath, item.SourceDigest!, recipe, task.Payload, Measure(staging));
            expected = staged.Fingerprint();
            File.WriteAllBytes(evidence, JsonSerializer.SerializeToUtf8Bytes(staged));
            if (copyWins) File.Copy(staging, target);
        });
        Assert.IsEmpty(Directory.GetFiles(folder, ".vestige-*.tmp"));
        var saved = JsonSerializer.Deserialize<Publication>(File.ReadAllBytes(evidence))!;
        Assert.AreEqual(expected, saved.Fingerprint());
        var observed = Measure(target);
        Assert.AreEqual((saved.Output.Length, saved.Output.Sha256), (observed.Length, observed.Sha256));
        if (copyWins)
        {
            Assert.AreNotEqual(saved.Output.Id, observed.Id);
            Assert.AreNotEqual(expected, (saved with { Output = observed }).Fingerprint());
            Assert.AreEqual((0, 1), (result.Succeeded, result.Failed));
            Assert.AreEqual("failed", Tasks(ws).LoadPending().Single().Items.Single().Status);
            var retry = await ResumeAsync(ws);
            Assert.AreEqual((0, 1), (retry.Succeeded, retry.Failed));
            Assert.AreEqual(observed, Measure(target));
            Assert.IsEmpty(Library(ws).Search(null, ProcessedKind.Frame));
            return;
        }

        Assert.AreEqual((1, 0, 0), (result.Succeeded, result.Failed, result.Warnings));
        Assert.IsEmpty(Tasks(ws).LoadPending());
        var row = Library(ws).Search(null, ProcessedKind.Frame).Single();
        var actual = new Publication(plan.Id, 1, plan.Operation, row.OutputPath, row.SourcePath,
            await PhotoTaskFingerprint.ComputeAsync(row.SourcePath, default), row.InputPath,
            await PhotoTaskFingerprint.ComputeAsync(row.InputPath, default), recipe, plan.Payload, observed);
        Assert.AreEqual(saved, actual);

        AssertFrozenSettings(ws, key, presets, style, mark, evidence, actual);
        AssertInPlaceChange(actual);
    }

    private static void AssertFrozenSettings(TestWorkspace ws, string key, string presets, FrameStyle style,
        string mark, string evidence, Publication actual)
    {
        Archive(ws).Save(key, 1, new(OtherEdit, [], [], []));
        new FramePresets(presets).Save("gallery", OtherStyle);
        var current = Archive(ws).Load(key)!.State.Current;
        var currentStyle = new FramePresets(presets).Get("gallery");
        Assert.AreEqual(OtherEdit.Exposure, current.Exposure);
        Assert.AreEqual(OtherStyle.Border, currentStyle.Border);
        var frozen = JsonSerializer.Deserialize<Publication>(File.ReadAllBytes(evidence))!;
        using var settings = new MemoryStream(Convert.FromBase64String(frozen.Recipe));
        CollectionAssert.AreEqual(DevelopRecipe.Encode(Edit), DevelopRecipe.Encode(DevelopRecipe.Decode(settings)));
        using var payload = JsonDocument.Parse(frozen.Payload);
        Assert.AreEqual(style with { Mark = null }, payload.RootElement.GetProperty("Style").Deserialize<FrameStyle>());
        Assert.AreEqual(mark, payload.RootElement.GetProperty("MarkPng").GetString());

        // Vary one component at a time while holding the real published file fixed.
        string folder = Path.GetDirectoryName(actual.Target)!;
        string expected = frozen.Fingerprint();
        Assert.AreEqual(expected, actual.Fingerprint());
        void Differs(Publication changed) => Assert.AreNotEqual(expected, changed.Fingerprint());
        Differs(actual with { TaskId = Guid.NewGuid().ToString("N") });
        Differs(actual with { Ordinal = 2 });
        Differs(actual with { Target = actual.Input });
        Differs(actual with { OriginalDigest = actual.InputDigest });
        Differs(actual with { InputDigest = actual.OriginalDigest });
        Differs(actual with { Recipe = Convert.ToBase64String(DevelopRecipe.Encode(current)) });
        Differs(actual with { Payload = FramePayload(folder, style with { Border = currentStyle.Border }, mark) });
        Differs(actual with { Payload = FramePayload(folder, style, null) });
    }

    private static void AssertInPlaceChange(Publication actual)
    {
        string target = actual.Target;
        // File ID, length and last-write time survive an in-place byte change.
        var before = Photo(target);
        var bytes = File.ReadAllBytes(target);
        bytes[^1] ^= 1;
        File.WriteAllBytes(target, bytes);
        File.SetLastWriteTimeUtc(target, new DateTime(before.ModifiedTicks, DateTimeKind.Utc));
        Assert.AreEqual(before, Photo(target));
        var changed = Measure(target);
        Assert.AreEqual(actual.Output.Id, changed.Id);
        Assert.AreNotEqual(actual.Output.Sha256, changed.Sha256);
        Assert.AreNotEqual(actual.Fingerprint(), (actual with { Output = changed }).Fingerprint());
    }
}
