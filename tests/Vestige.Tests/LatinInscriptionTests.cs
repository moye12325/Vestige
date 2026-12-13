using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class LatinInscriptionTests
{
    // At 360 px a 3:2 print with a 6% border allows about 44 x 14 px for the mark.
    private static byte[,] SmallMark(string name, int variant, int scale)
    {
        var mark = SignatureArt.Create(name, SignatureKind.Gesture, variant, edge: 1024);
        int width = (int)Math.Round(scale * Math.Min(44, 14d * mark.PixelWidth / mark.PixelHeight));
        var small = FrameEffects.Reduce(mark, width);
        var pixels = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(pixels, small.PixelWidth * 4, 0);
        var alpha = new byte[small.PixelHeight, small.PixelWidth];
        for (int y = 0; y < small.PixelHeight; y++)
            for (int x = 0; x < small.PixelWidth; x++)
                alpha[y, x] = pixels[(y * small.PixelWidth + x) * 4 + 3];
        return alpha;
    }

    [TestMethod]
    [DataRow("Mira Venn", 1)]
    [DataRow("Tova Rill", 1)]
    [DataRow("Oni Kez", 1)]
    [DataRow("mira venn", 2)]
    [DataRow("Riven Alderstone", 2)]
    public void Horizon_HasBodyAboveTheUnderlineButStaysWide(string name, int scale)
    {
        var a = SmallMark(name, 8, scale);
        int h = a.GetLength(0), w = a.GetLength(1);
        // Ignore the capital, thin release and underline. Count rows with several inked pixels.
        int rows = Enumerable.Range(0, h * 4 / 5).Count(y =>
            Enumerable.Range(w * 2 / 5, w / 3).Count(x => a[y, x] >= 64) >= 2 * scale);
        Assert.IsTrue(w >= 3 * h && rows >= 4 * scale, $"{w}x{h}, body rows {rows}");
    }

    [TestMethod]
    [DataRow("Mira Venn", "Tova Rill")]
    [DataRow("Oni Kez", "Bo Lane")]
    [DataRow("Mira Venn", "mira venn")]
    public void Fan_ChangesItsSilhouetteAcrossNamesOfEqualLength(string first, string second)
    {
        // Normalize for overall size and weight. Coarse cells suppress differences from hairlines.
        static double[] Profile(string name)
        {
            var a = SmallMark(name, 9, 2);
            int h = a.GetLength(0), w = a.GetLength(1);
            var cells = new double[12 * 6];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    cells[y * 6 / h * 12 + x * 12 / w] += a[y, x];
            double total = cells.Sum();
            return cells.Select(value => value / total).ToArray();
        }
        double moved = Profile(first).Zip(Profile(second), (a, b) => Math.Abs(a - b)).Sum() / 2;
        Assert.IsGreaterThanOrEqualTo(.30, moved, $"Only {moved:P1} of ink changed cells");
    }

    [TestMethod]
    [DataRow("Mira Venn", 1)]
    [DataRow("Tova Rill", 1)]
    [DataRow("Oni Kez", 1)]
    [DataRow("Éna Lys", 2)]
    [DataRow("TOVA RILL", 2)]
    public void Willow_HasAStrongUpperBodyAndAVisibleDescender(string name, int scale)
    {
        var a = SmallMark(name, 10, scale);
        int h = a.GetLength(0), w = a.GetLength(1);
        int body = 0, tail = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (y < h * 3 / 5 && a[y, x] >= 105) body++;
                if (y >= h * 3 / 4 && a[y, x] >= 64) tail++;
            }
        Assert.IsTrue(w >= 21 * scale && body >= 16 * scale * scale && tail >= 3 * scale,
            $"{w}x{h}, body {body}, tail {tail}");
    }
}
