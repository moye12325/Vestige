using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class SignatureRhythmTests
{
    private static (byte[] Ink, int Width, int Height) Thumbnail(string text, int group, int weight, int width, int height)
    {
        var source = SignatureArt.Create(text, SignatureKind.Gesture, group - 1, weight, 720);
        double scale = Math.Min((double)width / source.PixelWidth, (double)height / source.PixelHeight);
        var mark = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        var pixels = new byte[4 * mark.PixelWidth * mark.PixelHeight];
        mark.CopyPixels(pixels, 4 * mark.PixelWidth, 0);
        return (pixels.Where((_, i) => i % 4 == 3).ToArray(), mark.PixelWidth, mark.PixelHeight);
    }

    // Count counters large enough to survive reduction, ignoring pinholes at line crossings.
    private static int Counters(string text, int group)
    {
        var (ink, w, h) = Thumbnail(text, group, 100, 128, 64);
        int count = 0;
        var todo = new Stack<int>();
        for (int start = 0; start < ink.Length; start++)
        {
            if (ink[start] >= 80) continue;
            int area = 0;
            bool outside = false;
            todo.Push(start);
            while (todo.TryPop(out int i))
            {
                if (ink[i] >= 80) continue;
                ink[i] = 255;
                area++;
                int x = i % w, y = i / w;
                if (x == 0 || x == w - 1 || y == 0 || y == h - 1) outside = true;
                if (x > 0) todo.Push(i - 1);
                if (x < w - 1) todo.Push(i + 1);
                if (y > 0) todo.Push(i - w);
                if (y < h - 1) todo.Push(i + w);
            }
            if (!outside && area >= 9) count++;
        }
        return count;
    }

    [TestMethod]
    [DataRow("q", 3)]
    [DataRow("ggypjq", 6)]
    [DataRow("Bfg Lyq", 7)]
    public void LowerLoopsLeaveRoomForTheFinish(string text, int limit)
    {
        var holes = Enumerable.Range(1, 3).Select(g => Counters(text, g)).ToArray();
        Assert.IsLessThanOrEqualTo(limit, holes.Max(), $"Counters {string.Join(", ", holes)}");
    }

    [TestMethod]
    [DataRow("y")]
    [DataRow("p")]
    [DataRow("j")]
    public void LowercaseInitialKeepsItsDescender(string text)
    {
        // In the open style, an initial with a descender has a deeper footprint than k.
        double Aspect(string letter)
        {
            var (_, w, h) = Thumbnail(letter, 1, 100, 84, 34);
            return (double)w / h;
        }
        Assert.IsLessThan(.9 * Aspect("k"), Aspect(text), text);
    }

    [TestMethod]
    public void OpenQAndLoopedGKeepDistinctTails()
    {
        // The g sweeps left under the bowl. The q exits to the right.
        double TailCenter(string text)
        {
            var (ink, w, h) = Thumbnail(text, 1, 100, 84, 34);
            double moment = 0, mass = 0;
            for (int i = h * 2 / 3 * w; i < ink.Length; i++)
            {
                moment += (i % w) * ink[i];
                mass += ink[i];
            }
            Assert.IsGreaterThan(0d, mass);
            return moment / (mass * w);
        }
        Assert.IsGreaterThan(.13, TailCenter("q") - TailCenter("g"));
    }

    [TestMethod]
    public void OneCapitalStaysMoreCompactThanAFullPhrase()
    {
        foreach (int group in new[] { 1, 2, 3 })
        {
            double Aspect(string text)
            {
                var (_, w, h) = Thumbnail(text, group, 100, 128, 64);
                return (double)w / h;
            }
            Assert.IsLessThan(.85 * Aspect("ABC XYZ"), Aspect("A"), $"Group {group}");
        }
    }

    [TestMethod]
    [DataRow("甲乙丙丁山河")]
    [DataRow("云岫山月甲乙丙丁")]
    public void DenseBrushPhrasesDoNotPoolAtHeavyWeight(string text)
    {
        for (int group = 9; group <= 14; group++)
        {
            var (ink, w, h) = Thumbnail(text, group, 160, 84, 34);
            int peak = 0;
            for (int y = 0; y <= h - 6; y++)
            for (int x = w / 4; x <= w * 3 / 4 - 10; x++)
            {
                int sum = 0;
                for (int row = y; row < y + 6; row++)
                for (int col = x; col < x + 10; col++) sum += ink[row * w + col];
                peak = Math.Max(peak, sum);
            }
            double fill = peak / (60d * 255);
            Assert.IsLessThan(.78, fill, $"Group {group}, densest 10x6 patch {fill:P0}");
        }
    }
}
