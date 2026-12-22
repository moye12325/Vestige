using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopExportTests
{
    [TestMethod]
    public async Task ExportPreservesSafeMetadataWithoutLocationSerialOrStaleOrientation()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        var before = File.ReadAllBytes(file.FullPath);
        var raw = ws.CreateFile("春日.CR3");
        using var busy = File.Open(raw, FileMode.Open, FileAccess.Read, FileShare.None);
        var target = Path.Combine(ws.Root, "另一版本.JPEG");
        await DevelopExport.SaveAsync(file, new(Exposure: 100), target, default);
        var copy = BitmapFrame.Create(new Uri(target), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
        Assert.AreEqual(400, copy.PixelWidth);
        Assert.AreEqual(600, copy.PixelHeight);
        Assert.IsGreaterThan(0, copy.ColorContexts?.Count ?? 0);
        var metadata = (BitmapMetadata?)copy.Metadata;
        Assert.AreEqual("Test 35", metadata?.CameraModel);
        Assert.AreEqual("Studio", metadata?.CameraManufacturer);
        Assert.AreEqual("Lens 35mm", metadata?.GetQuery("/app1/ifd/exif/{ushort=42036}"));
        Assert.AreEqual((ushort)200, metadata?.GetQuery("/app1/ifd/exif/{ushort=34855}"));
        Assert.AreEqual("2023:06:17 12:34:56", metadata?.GetQuery("/app1/ifd/exif/{ushort=36867}"));
        Assert.IsNull(metadata?.GetQuery("/app1/ifd/exif/{ushort=42033}"));
        Assert.IsNull(metadata?.GetQuery("/app1/ifd/gps/{ushort=1}"));
        Assert.IsNull(metadata?.GetQuery("/app1/ifd/{ushort=274}"));
        var decoded = FramePhoto.Load(new(Path.GetFileName(target), target, new FileInfo(target).Length,
            new FileInfo(target).LastWriteTimeUtc.Ticks));
        Assert.AreEqual("35 mm", decoded.FocalLength);
        Assert.AreEqual("f/2.8", decoded.Aperture);
        Assert.AreEqual("1/250 s", decoded.Shutter);
        Assert.AreEqual("ISO 200", decoded.Iso);
        Assert.AreEqual("2023.06.17", decoded.CaptureDate);
        Assert.AreEqual(raw, RawFileAssociations.Find(file).MatchedRawPath);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(file.FullPath));
        await Assert.ThrowsAsync<IOException>(() => DevelopExport.SaveAsync(file, new(), target, default));
    }

    [TestMethod]
    public async Task ConcurrentDevelopExportsProtectSameStemAcrossExtensions()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        async Task<bool> Save(string name)
        {
            try
            {
                await DevelopExport.SaveAsync(file, new(Exposure: 15), Path.Combine(ws.Root, name), default);
                return true;
            }
            catch (IOException) { return false; }
        }
        for (int i = 0; i < 8; i++)
        {
            var results = await Task.WhenAll(Save($"Edit{i}.jpg"), Save($"EDIT{i}.JPEG"));
            Assert.AreEqual(1, results.Count(done => done));
        }
        Assert.IsEmpty(Directory.EnumerateFiles(ws.Root, "*.tmp"));
    }

    [TestMethod]
    public async Task ConflictsInvalidNamesAndCancellationNeverReplaceFiles()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        string target = Path.Combine(ws.Root, "输出.jpg");
        foreach (var ext in new[] { ".NEF", ".jpeg", ".JPG" })
        {
            var other = ws.CreateFile("输出" + ext);
            await Assert.ThrowsAsync<IOException>(() => DevelopExport.SaveAsync(file, new(), target, default));
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(other));
            File.Delete(other);
        }
        await Assert.ThrowsAsync<ArgumentException>(() => DevelopExport.SaveAsync(file, new(), target + ".ARW", default));
        await Assert.ThrowsAsync<OperationCanceledException>(() => DevelopExport.SaveAsync(file, new(), target, new(true)));
        File.AppendAllText(file.FullPath, "changed");
        await Assert.ThrowsAsync<IOException>(() => DevelopExport.SaveAsync(file, new(), target, default));
        Assert.IsFalse(File.Exists(target));
        Assert.IsEmpty(Directory.EnumerateFiles(ws.Root, "*.tmp"));
    }
}
