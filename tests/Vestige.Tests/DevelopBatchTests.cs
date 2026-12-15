using System.Security.Cryptography;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopBatchTests
{
    [TestMethod]
    public async Task SyncKeepsCompositionOtherToolsSnapshotsAndOneUndoPerTarget()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        var db = new DevelopArchive(ws.DatabasePath);
        var bytes = File.ReadAllBytes(file.FullPath);
        string key = DevelopArchive.Key(file.FullPath, Convert.ToHexString(SHA256.HashData(bytes)));
        var prior = new DevelopSettings(3, 5, Temperature: 24) { Crop = new(1), Finish = new(Sharpen: 32) };
        db.Save(key, 0, new(prior, [], [], [prior]));
        var source = new DevelopSettings(81, 20, Temperature: -45) { Finish = new(Grain: 16) };
        var batch = new DevelopBatch(db);
        var groups = SyncGroup.Tones | SyncGroup.Effects;
        await batch.SyncAsync(file, source, groups, default);
        await batch.SyncAsync(file, source, groups, default);
        var saved = db.Load(key)!;
        Assert.AreEqual(2L, saved.Revision);
        Assert.AreEqual(prior with { Exposure = 81, Contrast = 20, Finish = prior.Finish with { Grain = 16 } }, saved.State.Current);
        Assert.AreEqual(prior, saved.State.Snapshots.Single());
        Assert.AreEqual(prior, saved.State.Undo.Single());
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file.FullPath));
    }

    [TestMethod]
    public async Task ExportUsesSavedCropAndHonorsCancellationAndFileConflicts()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        var db = new DevelopArchive(ws.DatabasePath);
        var photo = FramePhoto.Load(file, 100);
        db.Save(DevelopArchive.Key(file.FullPath, photo.SourceDigest!), 0, new(new() { Crop = new(1) }, [], [], []));
        var batch = new DevelopBatch(db);
        var cancelled = new CancellationToken(true);
        await Assert.ThrowsAsync<OperationCanceledException>(() => batch.SyncAsync(file, new(80), SyncGroup.Tones, cancelled));
        await Assert.ThrowsAsync<OperationCanceledException>(() => batch.ExportAsync(file, ws.Root, cancelled));
        Assert.HasCount(1, Directory.GetFiles(ws.Root));
        var output = await batch.ExportAsync(file, ws.Root, default);
        Assert.AreEqual(".png", Path.GetExtension(output));
        var result = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(output),
            System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        Assert.AreEqual(photo.Height, result.PixelWidth);
        Assert.AreEqual(photo.Width, result.PixelHeight);
        var bytes = File.ReadAllBytes(output);
        await Assert.ThrowsAsync<IOException>(() => batch.ExportAsync(file, ws.Root, default));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(output));
        Assert.HasCount(2, Directory.GetFiles(ws.Root));
    }
}
