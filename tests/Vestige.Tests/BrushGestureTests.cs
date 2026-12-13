using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class BrushGestureTests
{
    private static BitmapSource Mark(string name, int variant, int weight = 100) =>
        SignatureArt.Create(name, SignatureKind.Gesture, variant, weight, 512);

    private static byte[] Alpha(BitmapSource image)
    {
        var bytes = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(bytes, image.PixelWidth * 4, 0);
        return bytes.Where((_, i) => i % 4 == 3).ToArray();
    }

    // Measure the local distribution of ink, independent of overall aspect and pen weight.
    private static double[] Region(BitmapSource mark, int third)
    {
        var cells = new double[6 * 8];
        var alpha = Alpha(mark);
        for (int i = 0; i < alpha.Length; i++)
        {
            int x = i % mark.PixelWidth * 18 / mark.PixelWidth;
            int y = i / mark.PixelWidth * 8 / mark.PixelHeight;
            if (x / 6 == third) cells[y * 6 + x % 6] += alpha[i];
        }
        double total = cells.Sum();
        Assert.IsGreaterThan(0d, total);
        return cells.Select(value => value / total).ToArray();
    }

    private static double Distance(double[] a, double[] b) =>
        a.Zip(b, (x, y) => Math.Abs(x - y)).Sum() / 2;

    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(0, 1)]
    [DataRow(0, 2)]
    [DataRow(1, 0)]
    [DataRow(1, 1)]
    [DataRow(1, 2)]
    [DataRow(2, 0)]
    [DataRow(2, 1)]
    [DataRow(2, 2)]
    public void ChangingOneCharacterMovesInkInItsOwnRegion(int variant, int third)
    {
        // A few unusual samples must not hide a repeated head, waist or terminal.
        string[] names = third switch
        {
            0 => ["岑沐岚", "洛沐岚", "阮沐岚", "林沐岚", "沈沐岚", "顾沐岚"],
            1 => ["岑沐岚", "岑晴岚", "岑汐岚", "岑舟岚", "岑砚岚", "岑予岚"],
            _ => ["岑沐岚", "岑沐屿", "岑沐汐", "岑沐舟", "岑沐川", "岑沐澄"]
        };
        var shapes = names.Select(name => Region(Mark(name, variant), third)).ToArray();
        var distances = new List<double>();
        for (int i = 1; i < shapes.Length; i++)
            for (int j = 0; j < i; j++)
                distances.Add(Distance(shapes[i], shapes[j]));
        distances.Sort();
        Assert.IsGreaterThan(.30, distances[distances.Count / 2], $"Group {variant + 1}, region {third + 1}");
    }

    [TestMethod]
    public void ReturningHandAlsoChangesTheOpeningOfTheSameName()
    {
        string[] names = ["岑沐岚", "洛晴屿", "阮汐", "林砚舟", "沈予澄", "顾星川"];
        var distances = names.Select(name =>
            Distance(Region(Mark(name, 0), 0), Region(Mark(name, 2), 0)));
        Assert.IsGreaterThan(.36, distances.Average());
    }

    [TestMethod]
    [DataRow("岑沐岚")]
    [DataRow("洛晴屿")]
    [DataRow("阮汐")]
    [DataRow("𠀀")]
    [DataRow("A 岚 7")]
    [DataRow("山川云海松间明月山川云海松间明月山川云海松间明月")]
    public void SmallMarksRetainInkAndKeepTheSecondGroupCompact(string name)
    {
        var marks = Enumerable.Range(0, 3).Select(i => Mark(name, i)).ToArray();
        Assert.IsGreaterThan(Math.Max(marks[0].PixelHeight, marks[2].PixelHeight) * 1.12,
            (double)marks[1].PixelHeight);
        for (int i = 0; i < marks.Length; i++)
        {
            var mark = marks[i];
            double scale = Math.Min(44d / mark.PixelWidth, 14d / mark.PixelHeight);
            var small = new TransformedBitmap(mark, new ScaleTransform(scale, scale));
            Assert.IsGreaterThan(16, Alpha(small).Count(a => a >= 80), $"Group {i + 1}");
            var thin = Alpha(Mark(name, i, 60));
            CollectionAssert.AreEqual(thin, Alpha(Mark(name, i, 60)));
            Assert.IsGreaterThan(thin.Sum(a => (int)a) * 1.6, (double)Alpha(Mark(name, i, 160)).Sum(a => (int)a));
        }
    }
}
