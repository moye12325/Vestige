using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class GestureTests
{
    private static byte[] Alpha(BitmapSource mark)
    {
        var bytes = new byte[mark.PixelWidth * mark.PixelHeight * 4];
        mark.CopyPixels(bytes, mark.PixelWidth * 4, 0);
        return bytes.Where((_, i) => i % 4 == 3).ToArray();
    }

    private static BitmapSource Gesture(string text, int group = 0, int weight = 100) =>
        SignatureArt.Create(text, SignatureKind.Gesture, group, weight, 720);

    [TestMethod]
    [DataRow("Aster")]
    [DataRow("ASTEr")]
    [DataRow("ASTER")]
    [DataRow("aster")]
    [DataRow("林间")]
    [DataRow("阿 Émile")]
    [DataRow("abcdefghijklmnopqrstuvwx")]
    [DataRow("1")]
    public void GestureHasThreeDistinctSilhouettesAndResistsReduction(string text)
    {
        var marks = Enumerable.Range(0, 3).Select(i => Gesture(text, i)).ToArray();
        Assert.IsGreaterThan(marks[0].PixelHeight * 1.15, (double)marks[1].PixelHeight, "The second mark is a compact monogram.");
        Assert.IsGreaterThan(marks[2].PixelHeight * 1.12, (double)marks[1].PixelHeight);
        for (int i = 0; i < 6; i++)
        {
            var thin = Gesture(text, i, 60);
            var heavy = Gesture(text, i, 160);
            Assert.IsGreaterThan(Alpha(thin).Sum(v => (long)v) * 1.6, (double)Alpha(heavy).Sum(v => (long)v));
            foreach (var mark in new[] { thin, heavy })
            {
                double scale = Math.Min(48d / mark.PixelWidth, 21d / mark.PixelHeight);
                var reduced = new TransformedBitmap(mark, new ScaleTransform(scale, scale));
                Assert.IsGreaterThan(18, Alpha(reduced).Count(v => v > 32), $"group {i} at footer size");
            }
        }
    }

    [TestMethod]
    public void GestureUsesCaseAndWholeNameAndIsIndependentOfWhitespaceAndUnicodeComposition()
    {
        var expected = Alpha(Gesture("Rémi"));
        CollectionAssert.AreEqual(expected, Alpha(Gesture(" Re\u0301mi  ")));
        foreach (var name in new[] { "RÉMI", "rémi", "Rémy", "Rémi Cho" })
            CollectionAssert.AreNotEqual(expected, Alpha(Gesture(name)));
        CollectionAssert.AreNotEqual(Alpha(Gesture("abcdefghijklmnopq")), Alpha(Gesture("abcdefghijklmnopr")));
    }
}
