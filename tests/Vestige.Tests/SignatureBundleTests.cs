using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class SignatureBundleTests
{
    [TestMethod]
    [DataRow("Willow", 0)]
    [DataRow("秋山", 2)]
    [DataRow("Blue Bird", 3)]
    [DataRow("云间", 1)]
    public void BundleHasThreeColorsAndIdenticalTransparentShapes(string name, int kind)
    {
        using var ws = new TestWorkspace();
        var path = Path.Combine(ws.Root, "图样.ZIP");
        var recipe = new SignatureRecipe(name, (SignatureKind)kind, 2, 125);
        SignatureArt.SaveBundle(path, recipe);
        using var zip = ZipFile.OpenRead(path);
        Assert.HasCount(6, zip.Entries);
        var source = SignatureArt.Create(name, recipe.Kind, recipe.Variant, recipe.Weight);
        byte[]? reference = null;
        foreach (var (label, color) in new[] { ("墨黑", "#201F1E"), ("象牙白", "#F8F5EC"), ("朱砂", "#AD3525") })
        {
            using var svg = zip.GetEntry(label + ".svg")!.Open();
            var xml = XElement.Load(svg);
            Assert.DoesNotContain(name, xml.ToString());
            Assert.AreEqual($"0 0 {source.PixelWidth} {source.PixelHeight}", (string?)xml.Attribute("viewBox"));
            Assert.IsTrue(xml.Elements().Any() && xml.Elements().All(e => e.Name.LocalName == "path" && (string?)e.Attribute("fill") == color));
            using var png = zip.GetEntry(label + ".png")!.Open();
            using var memory = new MemoryStream();
            png.CopyTo(memory);
            memory.Position = 0;
            var image = new FormatConvertedBitmap(FrameMark.Decode(memory), PixelFormats.Bgra32, null, 0);
            Assert.AreEqual(source.PixelWidth, image.PixelWidth);
            Assert.AreEqual(source.PixelHeight, image.PixelHeight);
            var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(pixels, image.PixelWidth * 4, 0);
            var alpha = new byte[pixels.Length / 4];
            for (int i = 0; i < alpha.Length; i++) alpha[i] = pixels[i * 4 + 3];
            Assert.AreEqual(0, alpha[0]);
            int offset = Array.IndexOf(alpha, byte.MaxValue) * 4;
            Assert.IsGreaterThan(0, offset);
            Assert.AreEqual(color, $"#{pixels[offset + 2]:X2}{pixels[offset + 1]:X2}{pixels[offset]:X2}");
            reference ??= alpha;
            CollectionAssert.AreEqual(reference, alpha);
        }
    }

    [TestMethod]
    public void BundleRejectsWrongSuffixAndLeavesExistingFilesUntouched()
    {
        using var ws = new TestWorkspace();
        var file = ws.CreateFile("sign.zip");
        var recipe = new SignatureRecipe("山月", SignatureKind.Gesture, 10, 105);
        Assert.Throws<InvalidDataException>(() => SignatureArt.SaveBundle(Path.ChangeExtension(file, ".png"), recipe));
        Assert.Throws<IOException>(() => SignatureArt.SaveBundle(file, recipe));
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(file));
        CollectionAssert.AreEqual(new[] { file }, Directory.GetFiles(ws.Root));
    }
}
