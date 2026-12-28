using System.Security.Cryptography;
using System.Text.Json;
using Vestige.Imaging;
using Vestige.Library;
using static Vestige.Tests.FinalOnlyExportTests;

namespace Vestige.Tests;

// Test-only versioned, two-stage PNG plan. Not read by PhotoTaskRecovery.
[TestClass]
[DoNotParallelize]
public sealed class FrozenEditSnapshotTests
{
    private sealed record Snapshot(int Version, string TaskId, int Ordinal, string Operation,
        string Input, string Digest, string Target, byte[] Recipe, FrameStyle Style, byte[] MarkPng);
    private sealed record Entry(string Digest, byte[] Bytes);
    private static Entry Pack(Snapshot value)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        return new(Convert.ToHexString(SHA256.HashData(bytes)), bytes);
    }

    private static PhotoTaskStore Store(TestWorkspace ws) => new(Path.Combine(ws.Root, "tasks"));
    private static DevelopArchive History(TestWorkspace ws) => new(Path.Combine(ws.Root, "edits.db"));
    private static FramePresets Presets(TestWorkspace ws) => new(Path.Combine(ws.Root, "presets.json"));
    private static string Key(PhotoTaskItem item) => DevelopArchive.Key(item.FullPath, item.SourceDigest!);
    private static string FileAt(TestWorkspace ws, string name) => Path.Combine(ws.Root, name + ".png");
    private static DevelopSettings Planned(int i) => Edit with { Exposure = i == 0 ? -12 : 25 };

    private static async Task PlanAsync(TestWorkspace ws)
    {
        var first = Source(ws);
        string copy = Path.Combine(ws.Root, "second.dng");
        File.Copy(first.FullPath, copy);
        var mark = SignatureArt.Create("ABC", SignatureKind.Seal, 1, 100, 128);
        Presets(ws).Save("print", Style with { BottomLeft = FrameSlotContent.Mark,
            BottomRight = FrameSlotContent.Number, Mark = mark });
        var items = new List<PhotoTaskItem>();
        var entries = new List<Entry>();
        string id = Guid.NewGuid().ToString("N");
        const string operation = "test-only:raw-frame-png-v1";
        foreach (var file in new[] { first, Photo(copy) })
        {
            int i = items.Count;
            string digest = await PhotoTaskFingerprint.ComputeAsync(file.FullPath, default);
            string target = FileAt(ws, $"out{i}");
            var item = new PhotoTaskItem(file.RelativePath, file.FullPath, file.Length, file.ModifiedTicks,
                "pending", target, SourceDigest: digest);
            items.Add(item);
            History(ws).Save(Key(item), 0, new(Planned(i), [], [], []), file.FullPath, digest);
            var edit = History(ws).Load(Key(item), file.FullPath, digest)!.State.Current;
            var style = Presets(ws).Get("print") with { Number = i + 1 };
            entries.Add(Pack(new(1, id, i + 1, operation, file.FullPath, digest, target,
                DevelopRecipe.Encode(edit), style, FrameMark.Encode(style.Mark!))));
            var raw = await RawDevelopDecoder.SelectAsync(file);
            string developed = await DevelopExport.SaveRawAsync(raw, edit, FileAt(ws, $"control{i}"), 128, 96, default);
            await FrameExport.SaveToAsync(Photo(developed), style, FileAt(ws, $"print{i}"), default);
        }
        var now = DateTimeOffset.UtcNow;
        Store(ws).Save(new(id, operation, ws.Root, JsonSerializer.Serialize(entries), now, now, items.ToArray()));
    }

    private static (DevelopSettings Edit, FrameStyle Style) Read(PhotoTaskRecord task, int index)
    {
        try
        {
            var entries = JsonSerializer.Deserialize<Entry[]>(task.Payload);
            if (entries == null || entries.Length != task.Items.Length ||
                entries[index] is not { Bytes.Length: > 0 } entry ||
                Convert.ToHexString(SHA256.HashData(entry.Bytes)) != entry.Digest)
                throw new InvalidDataException("Missing or damaged snapshot");
            var item = task.Items[index];
            var saved = JsonSerializer.Deserialize<Snapshot>(entry.Bytes);
            if (saved is not { Version: 1, Recipe.Length: > 0, MarkPng.Length: > 0, Style: not null } ||
                saved.TaskId != task.Id || saved.Ordinal != index + 1 || saved.Style.Number != saved.Ordinal ||
                saved.Operation != task.Operation || saved.Input != item.FullPath || saved.Digest != item.SourceDigest ||
                saved.Target != item.OutputPath)
                throw new InvalidDataException("Incomplete or mismatched snapshot");
            using var recipe = new MemoryStream(saved.Recipe, writable: false);
            using var mark = new MemoryStream(saved.MarkPng, writable: false);
            return (DevelopRecipe.Decode(recipe), saved.Style with { Mark = FrameMark.Decode(mark) });
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid payload", error); }
    }

    private static byte[] Pixels(string path)
    {
        var image = FramePhoto.Load(Photo(path)).Image;
        int stride = (image.PixelWidth * image.Format.BitsPerPixel + 7) / 8;
        var pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    [TestMethod]
    public async Task ReopenUsesOriginalPerItemEditsNumberAndPngEvenAfterPresetAndHistoryChange()
    {
        using var ws = new TestWorkspace();
        await PlanAsync(ws);
        var task = Store(ws).LoadPending().Single();
        foreach (var item in task.Items)
            History(ws).Save(Key(item), 1, new(new(Exposure: 75), [], [], []));
        Presets(ws).Save("print", Style with { Border = 2 });
        Assert.IsNull(Presets(ws).Get("print").Mark);
        for (int i = 0; i < 2; i++)
        {
            var reopened = Store(ws).LoadPending().Single();
            var item = reopened.Items[i];
            Assert.AreEqual(75, History(ws).Load(Key(item))!.State.Current.Exposure);
            var (edit, style) = Read(reopened, i);
            CollectionAssert.AreEqual(DevelopRecipe.Encode(Planned(i)), DevelopRecipe.Encode(edit));
            Assert.AreEqual(i + 1, style.Number);
            Assert.IsNotNull(style.Mark);
            var raw = await RawDevelopDecoder.SelectAsync(Photo(item.FullPath));
            Assert.AreEqual(item.SourceDigest, raw.SourceDigest);
            string developed = await DevelopExport.SaveRawAsync(raw, edit, FileAt(ws, $"actual{i}"), 128, 96, default);
            CollectionAssert.AreEqual(Pixels(FileAt(ws, $"control{i}")), Pixels(developed));
            await FrameExport.SaveToAsync(Photo(developed), style, item.OutputPath!, default);
            CollectionAssert.AreEqual(Pixels(FileAt(ws, $"print{i}")), Pixels(item.OutputPath!));
            if (i == 1)
            {
                string wrongNumber = await FrameExport.SaveToAsync(Photo(developed), style with { Number = 1 },
                    FileAt(ws, "wrong-number"), default);
                string noMark = await FrameExport.SaveToAsync(Photo(developed), style with { Mark = null },
                    FileAt(ws, "no-mark"), default);
                CollectionAssert.AreNotEqual(Pixels(item.OutputPath!), Pixels(wrongNumber), "number");
                CollectionAssert.AreNotEqual(Pixels(item.OutputPath!), Pixels(noMark), "mark");
            }
            reopened.Items[i] = item with { Status = "succeeded" };
            Store(ws).Save(reopened);
        }
        Assert.IsEmpty(Store(ws).LoadPending());
        CollectionAssert.AreNotEqual(Pixels(FileAt(ws, "actual0")), Pixels(FileAt(ws, "actual1")));
    }

    [TestMethod]
    public async Task RefuseMissingDamagedSwappedAndReboundSnapshotsBeforeRendering()
    {
        using var ws = new TestWorkspace();
        await PlanAsync(ws);
        var task = Store(ws).LoadPending().Single();
        var entries = JsonSerializer.Deserialize<Entry[]>(task.Payload)!;
        var snapshot = JsonSerializer.Deserialize<Snapshot>(entries[1].Bytes)!;
        var corrupted = entries[1].Bytes.ToArray();
        corrupted[^1] ^= 1;
        void Reject(string payload, string reason)
        {
            Store(ws).Save(task with { Payload = payload });
            var reopened = Store(ws).LoadPending().Single();
            Assert.Throws<InvalidDataException>(() => Read(reopened, 1), reason);
            Assert.IsFalse(File.Exists(reopened.Items[1].OutputPath));
        }
        Reject("[]", "absent");
        Reject("{", "truncated");
        Reject(JsonSerializer.Serialize(entries.Reverse()), "swapped");
        Reject(JsonSerializer.Serialize(new[] { entries[0], entries[1] with { Bytes = corrupted } }), "digest");
        foreach (var bad in new[] { snapshot with { Version = 2 }, snapshot with { Ordinal = 1 },
            snapshot with { TaskId = "another" }, snapshot with { Input = task.Items[0].FullPath },
            snapshot with { Digest = "stale" }, snapshot with { Target = task.Items[0].OutputPath! },
            snapshot with { Operation = "jpeg" }, snapshot with { Recipe = [] }, snapshot with { MarkPng = [] },
            snapshot with { Style = snapshot.Style with { Number = 1 } } })
            Reject(JsonSerializer.Serialize(new[] { entries[0], Pack(bad) }), "binding or required data");
    }
}
