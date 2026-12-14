using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class SignatureSealTests
{
    private static byte[,] Alpha(string text, int group, int weight = 100, int edge = 200)
    {
        BitmapSource image = SignatureArt.Create(text, SignatureKind.Seal, group - 1, weight, 720);
        double scale = edge / 720d;
        image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        int w = image.PixelWidth, h = image.PixelHeight;
        var bytes = new byte[w * h * 4];
        image.CopyPixels(bytes, w * 4, 0);
        var alpha = new byte[w, h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++) alpha[x, y] = bytes[(y * w + x) * 4 + 3];
        return alpha;
    }

    [TestMethod]
    [DataRow("山", 60)]
    [DataRow("秋水", 100)]
    [DataRow("听雨轩", 160)]
    [DataRow("春江花月", 160)]
    public void OpenCircleLeavesAirAroundEveryCarvedCharacter(string name, int weight)
    {
        var a = Alpha(name, 3, weight);
        Assert.IsInRange(190, 200, a.GetLength(0));
        Assert.IsInRange(190, 200, a.GetLength(1));
        int center = 0, outside = 0;
        double cx = (a.GetLength(0) - 1) * .5, cy = (a.GetLength(1) - 1) * .5;
        for (int y = 0; y < a.GetLength(1); y++)
        for (int x = 0; x < a.GetLength(0); x++)
        {
            if (a[x, y] < 100) continue;
            double r = Math.Sqrt(Math.Pow(x - cx, 2) + Math.Pow(y - cy, 2));
            Assert.IsLessThan(101d, r);
            if (r < 75) center++;
            if (r > 83) outside++;
        }
        Assert.IsInRange(250, 9600, center);
        Assert.IsGreaterThan(1100, outside);
    }

    [TestMethod]
    [DataRow("云", 2, "印章 · 月印")]
    [DataRow("一一", 8, "印章 · 月印")]
    [DataRow("山 川", 2, "印章 · 月印")]
    [DataRow("Sun", 2, "印章")]
    [DataRow("山 Y", 2, "印章")]
    [DataRow("明月松间照", 2, "印章")]
    public void OnlyShortChineseNamesUseTheMoonCut(string name, int variant, string expected) =>
        Assert.AreEqual(expected, SignatureArt.SealLabel(name, variant));

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void HorizontalStrokeStaysHorizontalInBothCuts(int group)
    {
        var a = Alpha("一", group);
        // Exclude the rim, then measure the height of the stroke, including its slant.
        int rows = Enumerable.Range(20, 160).Count(y => Enumerable.Range(20, 160)
            .Any(x => group == 1 ? a[x, y] < 100 : a[x, y] > 155));
        Assert.IsInRange(12, 68, rows);
    }

    [TestMethod]
    [DataRow(3)]
    [DataRow(6)]
    public void NarrowAndWideCapitalsRetainDifferentProportions(int group)
    {
        int Width(string letter)
        {
            var a = Alpha(letter, group);
            return Enumerable.Range(20, 160).Count(x => Enumerable.Range(20, 160)
                .Any(y => group == 3 ? a[x, y] < 100 : a[x, y] > 155));
        }
        Assert.IsLessThan(.66 * Width("W"), Width("I"));
    }

    [TestMethod]
    [DataRow("山川")]
    [DataRow("云岫")]
    [DataRow("星墨")]
    public void VerticalCutKeepsAnInkBridgeBetweenCharacters(string name)
    {
        var a = Alpha(name, 1, 160);
        int w = a.GetLength(0);
        int rows = Enumerable.Range(86, 28).Count(y => Enumerable.Range(12, w - 24).All(x => a[x, y] > 225));
        Assert.IsGreaterThanOrEqualTo(11, rows, name);
    }

    [TestMethod]
    [DataRow("云岫")]
    [DataRow("墨小舟")]
    [DataRow("山河日月")]
    public void FineSquareRimRemainsVisibleAtSeventeenPixels(string name)
    {
        var a = Alpha(name, 2, 60, 17);
        // Sum the outer two pixels to allow for subpixel placement of a tilted edge.
        for (int i = 3; i <= 13; i++)
        {
            int min = new[] { a[0, i] + a[1, i], a[16, i] + a[15, i],
                a[i, 0] + a[i, 1], a[i, 16] + a[i, 15] }.Min();
            Assert.IsGreaterThan(112, min, $"{name} edge at {i}");
        }
    }

    [TestMethod]
    [DataRow(3)]
    [DataRow(6)]
    public void PairedInitialsShareSpaceAccordingToTheirWidths(int group)
    {
        var a = Alpha("I W", group);
        // Measure the stems between the two ornaments, away from the rim and serifs.
        int Occupied(int left) => Enumerable.Range(left, 80).Count(x => Enumerable.Range(72, 53)
            .Any(y => group == 3 ? a[x, y] < 100 : a[x, y] > 155));
        Assert.IsLessThan(.55 * Occupied(103), Occupied(17));
    }

    [TestMethod]
    public void TwoShortCutsStayTogetherInTheVerticalSeal()
    {
        var a = Alpha("一一", 1);
        int[] rows = Enumerable.Range(10, 180).Where(y => Enumerable.Range(12, a.GetLength(0) - 24)
            .Any(x => a[x, y] < 100)).ToArray();
        // Two distinct cuts, together occupying the middle third to half of the seal.
        Assert.IsInRange(60, 100, rows.Last() - rows.First());
        Assert.IsFalse(rows.Any(y => y >= 90 && y < 110));
    }

    [TestMethod]
    public void LeadingCharacterBalancesTwoStackedNeighbors()
    {
        var a = Alpha("风入松", 1);
        int[] rows = Enumerable.Range(12, 176).Where(y => Enumerable.Range(105, 80)
            .Any(x => a[x, y] < 100)).ToArray();
        Assert.IsInRange(122, 156, rows.Last() - rows.First());
    }

    [TestMethod]
    [DataRow("一山")]
    [DataRow("山一")]
    public void MixedHeightCutsBalanceTheOuterMargins(string name)
    {
        var a = Alpha(name, 1);
        int[] rows = Enumerable.Range(10, 180).Where(y => Enumerable.Range(12, a.GetLength(0) - 24)
            .Any(x => a[x, y] < 100)).ToArray();
        int top = rows.First(), bottom = 199 - rows.Last();
        Assert.IsInRange(22, 50, top);
        Assert.IsInRange(22, 50, bottom);
        Assert.IsLessThan(6, Math.Abs(top - bottom));
    }
}
