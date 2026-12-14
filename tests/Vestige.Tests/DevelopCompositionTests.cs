using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopCompositionTests
{
    [TestMethod]
    public void CropAndColorRoundTripTogetherAcrossRecipeAndUndo()
    {
        using var ws = new TestWorkspace();
        var initial = new DevelopSettings(25, -15, 0, 38, -28, 22, -4);
        var composed = initial with { Crop = new DevelopCrop(0, .1, .2, .75, .625).RotateClockwise() };
        var session = new DevelopSession();
        session.Set(initial);
        session.Set(composed);
        string path = Path.Combine(ws.Root, "compose.vestige-edit");
        DevelopRecipe.SaveNew(path, session.Current);
        var root = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
        Assert.AreEqual(4, (int)root["Schema"]!);
        Assert.AreEqual(5, root["Crop"]!.AsObject().Count);
        Assert.AreEqual(composed, DevelopRecipe.Read(path));
        session.Undo();
        Assert.AreEqual(initial, session.Current);
        session.Redo();
        Assert.AreEqual(composed, session.Current);
        Assert.Throws<ArgumentNullException>(() => session.Set(composed with { Crop = null! }));
        Assert.AreEqual(composed, session.Current);
    }

    [TestMethod]
    [DataRow("\"Left\": 0", "\"Left\": -0.1")]
    [DataRow("\"Bottom\": 1", "\"Bottom\": 0")]
    [DataRow("\"Right\": 1", "\"Right\": 1e999")]
    [DataRow("\"QuarterTurns\": 2", "\"QuarterTurns\": 4")]
    [DataRow("\"Schema\": 4", "\"Schema\": 1")]
    [DataRow("\"Top\": 0,", "")]
    [DataRow("\"Top\": 0,", "\"Top\": 1, \"Top\": 0,")]
    [DataRow("\"Crop\":", "\"Private\": 1, \"Crop\":")]
    public void BadCropDoesNotSilentlyFallBackToUncroppedPhoto(string old, string replacement)
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "bad.vestige-edit");
        DevelopRecipe.SaveNew(path, new() { Crop = new(2) });
        string json = File.ReadAllText(path);
        StringAssert.Contains(json, old);
        File.WriteAllText(path, json.Replace(old, replacement));
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
    }

    [TestMethod]
    public async Task CroppedRenderAndExportRespectExifThenRotateAndPreserveOriginalBytes()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        var original = File.ReadAllBytes(file.FullPath);
        var photo = FramePhoto.Load(file, 200);
        var edit = new DevelopSettings(Exposure: 43) { Crop = new(1, .25, .1, .75, .9) };
        var image = DevelopRenderer.Render(photo.Image, edit);
        var rect = edit.Crop.PixelBounds(photo.Image.PixelWidth, photo.Image.PixelHeight);
        Assert.AreEqual(rect.Width, image.PixelWidth);
        Assert.AreEqual(rect.Height, image.PixelHeight);
        var croppedOnly = DevelopRenderer.Render(photo.Image, new() { Crop = edit.Crop });
        Assert.AreEqual(rect.Width, croppedOnly.PixelWidth);
        Assert.AreEqual(rect.Height, croppedOnly.PixelHeight);
        var target = Path.Combine(ws.Root, "final.jpg");
        await DevelopExport.SaveAsync(file, edit, target, default, photo.SourceDigest);
        var copy = BitmapFrame.Create(new Uri(target), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
        Assert.AreEqual(300, copy.PixelWidth);
        Assert.AreEqual(320, copy.PixelHeight);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(file.FullPath));
    }
}
