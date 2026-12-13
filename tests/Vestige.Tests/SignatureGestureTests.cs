using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class SignatureGestureTests
{
    private static BitmapSource Mark(string text, int variant, int weight = 100, int edge = 256) =>
        SignatureArt.Create(text, SignatureKind.Gesture, variant, weight, edge);

    private static byte[] Alpha(BitmapSource mark)
    {
        byte[] pixels = new byte[mark.PixelWidth * mark.PixelHeight * 4];
        mark.CopyPixels(pixels, mark.PixelWidth * 4, 0);
        return pixels.Where((_, i) => i % 4 == 3).ToArray();
    }

    // Compare broad ink placement, ignoring aspect ratio and fine pen texture.
    private static int[] Silhouette(BitmapSource mark)
    {
        var cells = new int[16 * 8];
        var alpha = Alpha(mark);
        for (int i = 0; i < alpha.Length; i++)
        {
            int x = i % mark.PixelWidth * 16 / mark.PixelWidth;
            int y = i / mark.PixelWidth * 8 / mark.PixelHeight;
            cells[y * 16 + x] += alpha[i];
        }
        return cells;
    }

    private static double Difference(int[] a, int[] b) =>
        a.Zip(b, (x, y) => Math.Abs(x - y)).Sum() / (double)(a.Sum() + b.Sum());

    [TestMethod]
    [DataRow("bloom", "gloom")]
    [DataRow("mira", "tira")]
    [DataRow("olive", "clive")]
    [DataRow("milly", "milla")]
    [DataRow("maze", "male")]
    public void LowercaseStrokesRespondToAscendersAndDescenders(string a, string b)
    {
        var differences = Enumerable.Range(0, 3).Select(i =>
            Difference(Silhouette(Mark(a, i)), Silhouette(Mark(b, i)))).ToArray();
        Assert.IsGreaterThan(.27, differences.Average(), string.Join(", ", differences.Select(d => d.ToString("F2"))));
    }

    [TestMethod]
    [DataRow("Mira", "Tira")]
    [DataRow("Oren", "Tren")]
    [DataRow("Beam", "Ream")]
    [DataRow("Vale", "Dale")]
    [DataRow("Will", "Gill")]
    [DataRow("North", "north")]
    [DataRow("Rose", "rose")]
    public void OpeningGroupsVaryTheirInitialStroke(string a, string b)
    {
        double[] differences = Enumerable.Range(0, 3).Select(i =>
            Difference(Silhouette(Mark(a, i)), Silhouette(Mark(b, i)))).ToArray();
        Assert.IsTrue(differences.Min() > .21 && differences.Average() > .32,
            string.Join(", ", differences.Select(d => d.ToString("F2"))));
    }

    [TestMethod]
    [DataRow("Beam", "Ream")]
    [DataRow("Peak", "Beak")]
    [DataRow("Bloom", "bloom")]
    [DataRow("Crest", "Orest")]
    [DataRow("Amber", "Orbit")]
    [DataRow("Flare", "Flame")]
    [DataRow("云山", "云海")]
    [DataRow("松间", "竹影")]
    [DataRow("云 A", "云 B")]
    public void EqualLengthInputsChangeTheSilhouette(string a, string b)
    {
        double[] distances = Enumerable.Range(3, 8).Select(i =>
            Difference(Silhouette(Mark(a, i)), Silhouette(Mark(b, i)))).ToArray();
        Assert.IsGreaterThan(.32, distances.Average(), string.Join(", ", distances.Select(d => d.ToString("F2"))));
    }

    [TestMethod]
    [DataRow("Orbit")]
    [DataRow("山川")]
    [DataRow("墨 X")]
    public void LaterGroupsBreakTheThreeCompositionCycle(string text)
    {
        for (int i = 3; i < 11; i++)
        {
            double distance = Difference(Silhouette(Mark(text, i)), Silhouette(Mark(text, i - 3)));
            Assert.IsGreaterThan(.25, distance, $"Group {i + 1}");
        }
    }

    [TestMethod]
    [DataRow("Q")]
    [DataRow("écho")]
    [DataRow("𠀀")]
    [DataRow("风月")]
    [DataRow("ABCDEFGHIJKLmnopqrstuvwx")]
    [DataRow("7")]
    public void SmallPrintsRetainInkAndRespectWeight(string text)
    {
        foreach (int i in new[] { 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 27, int.MaxValue })
        {
            var mark = Mark(text, i, edge: 720);
            double scale = Math.Min(42d / mark.PixelWidth, 17d / mark.PixelHeight);
            var reduced = new TransformedBitmap(mark, new ScaleTransform(scale, scale));
            Assert.IsGreaterThan(20, Alpha(reduced).Count(a => a > 32), $"Variant {i}");
            var light = Alpha(Mark(text, i, 60));
            CollectionAssert.AreEqual(light, Alpha(Mark(text, i, 60)));
            Assert.IsGreaterThan(light.Sum(a => (int)a), Alpha(Mark(text, i, 160)).Sum(a => (int)a));
        }
    }

    [TestMethod]
    [DataRow("North")]
    [DataRow("NORTH")]
    [DataRow("north")]
    [DataRow("明月")]
    [DataRow("M 山")]
    public void SecondPageIncludesACompactMonogramAndALowHorizontalLine(string text)
    {
        var monogram = Mark(text, 7);
        var line = Mark(text, 8);
        Assert.IsLessThan(1.65, (double)monogram.PixelWidth / monogram.PixelHeight);
        Assert.IsGreaterThan(3.1, (double)line.PixelWidth / line.PixelHeight);
        var all = Enumerable.Range(7, 7).Select(i => Silhouette(Mark(text, i))).ToArray();
        for (int i = 0; i < all.Length; i++)
        for (int j = 0; j < i; j++)
            Assert.IsGreaterThan(.25, Difference(all[i], all[j]), $"Groups {i + 8} and {j + 8}");
    }

    [TestMethod]
    [DataRow("Aster", "ASTER")]
    [DataRow("ASTER", "aster")]
    [DataRow("ASTER", "清风")]
    [DataRow("松林", "木槿")]
    public void FoldedStrokesVaryWithScriptAndCase(string a, string b)
    {
        var difference = Difference(Silhouette(Mark(a, 9)), Silhouette(Mark(b, 9)));
        Assert.IsGreaterThan(.34, difference);
    }
}
