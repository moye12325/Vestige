using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class SignatureArtTests
{
    private static byte[] Pixels(BitmapSource mark)
    {
        byte[] pixels = new byte[mark.PixelWidth * mark.PixelHeight * 4];
        mark.CopyPixels(pixels, mark.PixelWidth * 4, 0);
        return pixels;
    }

    [TestMethod]
    public void TransparentExportPublishesOnlyNewPngFiles()
    {
        using var ws = new TestWorkspace();
        var ink = SignatureArt.Create("Aster", SignatureKind.Sweep, edge: 256);
        var path = Path.Combine(ws.Root, "proof.PNG");
        Assert.Throws<InvalidDataException>(() => FrameMark.SaveNew(Path.ChangeExtension(path, ".jpg"), ink));
        FrameMark.SaveNew(path, ink);
        var original = File.ReadAllBytes(path);
        Assert.AreEqual(256, FrameMark.Load(path).PixelWidth);
        Assert.Throws<IOException>(() => FrameMark.SaveNew(path, SignatureArt.Create("Luna", SignatureKind.Seal)));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        CollectionAssert.AreEqual(new[] { path }, Directory.GetFiles(ws.Root));
    }

    [TestMethod]
    [DataRow("Luna")]
    [DataRow("山川")]
    [DataRow("L. 林")]
    public void AllStylesHaveClearMarginsAndVisibleInk(string name)
    {
        foreach (var kind in Enum.GetValues<SignatureKind>())
        {
            var mark = SignatureArt.Create(name, kind, edge: 480);
            Assert.IsTrue(mark.IsFrozen);
            Assert.AreEqual(480, Math.Max(mark.PixelWidth, mark.PixelHeight));
            Assert.AreEqual(PixelFormats.Pbgra32, mark.Format);
            var pixels = Pixels(mark);
            int solid = 0;
            for (int y = 0; y < mark.PixelHeight; y++)
                for (int x = 0; x < mark.PixelWidth; x++)
                {
                    byte alpha = pixels[(y * mark.PixelWidth + x) * 4 + 3];
                    if (x == 0 || y == 0 || x == mark.PixelWidth - 1 || y == mark.PixelHeight - 1)
                        Assert.AreEqual(0, alpha, kind.ToString());
                    if (alpha > 160) solid++;
                }
            Assert.IsGreaterThan(250, solid, kind.ToString());
        }
    }

    [TestMethod]
    public void NamesCaseVariantsAndWeightChangeInkReproducibly()
    {
        static byte[] Ink(string name, int variant = 0, int weight = 100) =>
            Pixels(SignatureArt.Create(name, SignatureKind.Sweep, variant, weight, 400));
        var ink = Ink("Aster");
        CollectionAssert.AreEqual(ink, Ink(" Aster  "));
        foreach (var other in new[] { Ink("ASTER"), Ink("aster"), Ink("Astra"), Ink("Aster", 1), Ink("Aster", 0, 140) })
            CollectionAssert.AreNotEqual(ink, other);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("a\nb")]
    [DataRow("abcdefghijklmnopqrstuvwxyz")]
    public void RejectsMissingOrUnprintableNames(string name) =>
        Assert.Throws<ArgumentException>(() => SignatureArt.Create(name, SignatureKind.Sweep));

    [TestMethod]
    public void ShortChineseNamesHaveCompactBrushworkAndSquareOrVerticalSeals()
    {
        var ink = SignatureArt.Create("山川", SignatureKind.Sweep, edge: 480);
        Assert.IsGreaterThan(175, ink.PixelHeight);
        var pair = SignatureArt.Create("山川", SignatureKind.Seal, edge: 480);
        var alternate = SignatureArt.Create("山川", SignatureKind.Seal, 1, edge: 480);
        Assert.IsGreaterThan(pair.PixelWidth, pair.PixelHeight);
        Assert.AreEqual(alternate.PixelWidth, alternate.PixelHeight, 10);
        var square = SignatureArt.Create("松间明月", SignatureKind.Seal, edge: 480);
        Assert.AreEqual(square.PixelWidth, square.PixelHeight, 10);
    }

    [TestMethod]
    [DataRow("A")]
    [DataRow("Alex Li")]
    [DataRow("Yun 林")]
    [DataRow("山水")]
    [DataRow("abcdefghijklmnopqrstuvwx")]
    public void EachWeightExtremeAndNameHasVisibleShareSizeInk(string name)
    {
        foreach (int weight in new[] { 60, 160 })
        {
            var ink = SignatureArt.Create(name, SignatureKind.Sweep, weight: weight, edge: 320);
            var reduced = FrameEffects.Reduce(ink, 64);
            var alpha = Pixels(reduced).Where((c, i) => i % 4 == 3).ToArray();
            Assert.IsGreaterThan(12, alpha.Count(a => a > 32));
        }
    }

    [TestMethod]
    public void SavedPrintHasNoInputNameAndRestoresPortableInk()
    {
        using var ws = new TestWorkspace();
        var mark = SignatureArt.Create("Aster", SignatureKind.Sweep);
        Assert.AreEqual(2048, mark.PixelWidth);
        var path = Path.Combine(ws.Root, "presets.json");
        var presets = new FramePresets(path);
        presets.Save("print", new(FrameTemplate.Signature, Mark: mark, CollectorsPrint: true));
        Assert.DoesNotContain("Aster", File.ReadAllText(path));
        var restored = presets.Get("print");
        Assert.IsTrue(restored.CollectorsPrint);
        Assert.AreEqual(mark.PixelWidth, restored.Mark!.PixelWidth);
        Assert.AreEqual(mark.PixelHeight, restored.Mark.PixelHeight);
    }

    [TestMethod]
    [DataRow(1000, 600)]
    [DataRow(600, 1000)]
    public void PrintPlacesInkOnRightAndKeepsSmallNumberOnLeft(int width, int height)
    {
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, new byte[width * height * 3], width * 3);
        var photo = new FramePhoto(image, width, height, "", "", "", "", "", "");
        var mark = SignatureArt.Create("林", SignatureKind.Seal, edge: 256);
        var result = FrameRenderer.Render(photo, new(FrameTemplate.Signature, 6, Signature: "03 / 10", Mark: mark, CollectorsPrint: true));
        int footer = height + 36;
        Assert.IsTrue(result.PixelHeight - footer is >= 72 and <= 90);
        bool HasInk(int start, int size)
        {
            var pixels = new byte[size * (result.PixelHeight - footer) * 4];
            result.CopyPixels(new Int32Rect(start, footer, size, result.PixelHeight - footer), pixels, size * 4, 0);
            return pixels.Any(c => c < 175);
        }
        Assert.IsTrue(HasInk(36, width / 4));
        Assert.IsFalse(HasInk(36 + width / 4, width / 2));
        Assert.IsTrue(HasInk(36 + 3 * width / 4, width / 4));
    }
}
