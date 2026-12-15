using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class JpegPublicationTests
{
    [TestMethod]
    public async Task ExtensionVariantsShareOnePublicationSlot()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        for (int i = 0; i < 24; i++)
        {
            using var gate = new Barrier(2);
            async Task<bool> Save(string name)
            {
                try
                {
                    await PhotoExport.SaveAsync(file, Path.Combine(ws.Root, name), photo =>
                    {
                        Assert.IsTrue(gate.SignalAndWait(TimeSpan.FromSeconds(8)));
                        return photo.Image;
                    }, default);
                    return true;
                }
                catch (IOException) { return false; }
            }
            var results = await Task.WhenAll(Save($"Print{i}.jpg"), Save($"PRINT{i}.JPEG"));
            Assert.AreEqual(1, results.Count(done => done));
        }
        Assert.IsEmpty(Directory.EnumerateFiles(ws.Root, "*.tmp"));
    }

    [TestMethod]
    public async Task ChangedDigestStopsBeforeRenderingAndUnchangedInputIsHeldUntilPublication()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        string path = Path.Combine(ws.Root, "成片.jpg");
        var preview = FramePhoto.Load(file, 120);
        Assert.IsNotNull(preview.SourceDigest);
        await Assert.ThrowsAsync<IOException>(() => PhotoExport.SaveAsync(file, path, _ =>
            throw new AssertFailedException("不应渲染已替换的输入"), default, "invalid"));
        Assert.IsFalse(File.Exists(path));
        await PhotoExport.SaveAsync(file, path, photo =>
        {
            Assert.Throws<IOException>(() => { using var writer = File.OpenWrite(file.FullPath); });
            return photo.Image;
        }, default, preview.SourceDigest);
        Assert.IsTrue(File.Exists(path));
        using var released = File.OpenWrite(file.FullPath);
    }
}
