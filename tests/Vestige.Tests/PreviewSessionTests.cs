using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public class PreviewSessionTests
{
    private static (PhotoFile, PreviewSession) Create(TestWorkspace workspace, long budget = 256)
    {
        string path = Path.Combine(workspace.Root, "flower.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(8, 8, 96, 96, PixelFormats.Gray8, null, new byte[64], 8)));
        using (var output = File.Create(path)) encoder.Save(output);
        var photo = FolderCatalog.Read(workspace.Root, default).Single();
        return (photo, new PreviewSession(new(), photo, false, budget));
    }

    [TestMethod]
    public async Task OriginalSurvivesResizeButFitUsesPhysicalViewport()
    {
        using var workspace = new TestWorkspace();
        var (_, session) = Create(workspace);
        var fit = await session.LoadAsync(4, 4, false, default);
        var original = await session.LoadAsync(4, 4, true, default);
        Assert.AreEqual(4, fit?.Image?.PixelWidth);
        Assert.AreEqual(8, original?.Image?.PixelWidth);
        Assert.AreSame(fit, await session.LoadAsync(4, 4, false, default));
        Assert.AreEqual(6, (await session.LoadAsync(6, 6, false, default))?.Image?.PixelWidth);
        Assert.AreSame(original, await session.LoadAsync(6, 6, true, default));
    }

    [TestMethod]
    public async Task HighResolutionSourceProvidesViewportFitAndNativePixelDetail()
    {
        using var workspace = new TestWorkspace();
        const int width = 4096, height = 3072;
        byte[] pixels = new byte[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i * 37 + i / width * 19);
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using (var output = File.Create(Path.Combine(workspace.Root, "detail.png"))) encoder.Save(output);
        var file = FolderCatalog.Read(workspace.Root, default).Single();
        var session = new PreviewSession(new(), file, false);

        var fit = await session.LoadAsync(640, 480, false, default);
        var detail = await session.LoadAsync(640, 480, true, default);

        Assert.IsGreaterThanOrEqualTo(600, fit!.Image!.PixelWidth, "Fit preview must decode well beyond a grid thumbnail.");
        Assert.AreEqual(width, detail!.Image!.PixelWidth, "1:1 must decode the full source width.");
        Assert.AreEqual(height, detail.Image.PixelHeight);
        Assert.AreEqual(width, detail.SourceWidth);
        Assert.AreEqual(height, detail.SourceHeight);
    }

    [TestMethod]
    public async Task BudgetOnlyRestrictsRetentionNotViewing()
    {
        using var workspace = new TestWorkspace();
        var (_, session) = Create(workspace, 255);
        var original = await session.LoadAsync(4, 4, true, default);
        Assert.IsNotNull(original?.Image);
        Assert.AreNotSame(original, await session.LoadAsync(4, 4, true, default));
    }

    [TestMethod]
    public async Task CancelledChangedOrMissingFileCannotReusePixels()
    {
        using var workspace = new TestWorkspace();
        var (photo, session) = Create(workspace);
        var fit = await session.LoadAsync(4, 4, false, default);
        var original = await session.LoadAsync(4, 4, true, default);
        await Assert.ThrowsAsync<OperationCanceledException>(() => session.LoadAsync(4, 4, true, new(true)));
        File.SetLastWriteTimeUtc(photo.FullPath, DateTime.UtcNow.AddMinutes(-5));
        Assert.AreNotSame(fit, await session.LoadAsync(4, 4, false, default));
        Assert.AreNotSame(original, await session.LoadAsync(4, 4, true, default));
        File.Delete(photo.FullPath);
        Assert.IsNull(await session.LoadAsync(4, 4, true, default));
    }
}
