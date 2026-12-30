using System.Globalization;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class SignatureLetteringTests
{
    private static byte[] Alpha(BitmapSource mark)
    {
        byte[] data = new byte[mark.PixelWidth * mark.PixelHeight * 4];
        mark.CopyPixels(data, mark.PixelWidth * 4, 0);
        return data.Where((_, i) => i % 4 == 3).ToArray();
    }

    [TestMethod]
    [DataRow("Luna")]
    [DataRow("M. Rivera")]
    [DataRow("Zoë Bell")]
    [DataRow("O’Neil")]
    [DataRow("Avery Jane Montgomery")]
    public void SealOffersRoundSignetFullNameAndSquareCarving(string name)
    {
        BitmapSource Seal(int group) => SignatureArt.Create(name, SignatureKind.Seal, group, edge: 160);
        var round = Seal(0);
        var full = Seal(1);
        var square = Seal(2);
        Assert.AreEqual(160, round.PixelHeight, "The signet must stay compact even for a long name.");
        Assert.IsGreaterThan(full.PixelHeight * 1.5, (double)full.PixelWidth);
        Assert.AreEqual(160, square.PixelHeight);
        // A circular rim leaves all four corners empty. A carved square reaches into them.
        static int Corners(BitmapSource mark) => Alpha(mark).Where((a, i) => a > 128 &&
            Math.Abs(i % 160 - 80) >= 58 && Math.Abs(i / 160 - 80) >= 58).Count();
        Assert.AreEqual(0, Corners(round));
        Assert.IsGreaterThan(100, Corners(square));
    }

    [TestMethod]
    [DataRow("Aster")]
    [DataRow("NOVA")]
    [DataRow("luna")]
    [DataRow("Riley Chen")]
    public void FlourishedScriptHasLongerSilhouetteThanPocketHand(string name)
    {
        double Aspect(int group)
        {
            var mark = SignatureArt.Create(name, SignatureKind.Script, group, edge: 256);
            return (double)mark.PixelWidth / mark.PixelHeight;
        }
        Assert.IsGreaterThan(Aspect(1) * 1.15, Aspect(0), "The first hand needs space for its exit stroke.");
        Assert.IsGreaterThan(Aspect(2) * 1.12, Aspect(0), "The third hand needs a deeper returning loop.");
    }

    [TestMethod]
    [DataRow("Q")]
    [DataRow("W. Li")]
    [DataRow("Jean-Luc")]
    [DataRow("Élodie")]
    [DataRow("abcdefghijklmnopqrstuvwx")]
    public void SmallLetteringIsRepeatableAndRespondsToPenPressure(string name)
    {
        foreach (var kind in new[] { SignatureKind.Script, SignatureKind.Seal })
        for (int group = 0; group < 6; group++)
        {
            BitmapSource Ink(int weight, out DrawingGroup drawing) => SignatureArt.Create(name, kind, group, weight, 128, out drawing);
            var first = Ink(60, out var firstDrawing);
            var light = Alpha(first);
            var heavy = Alpha(Ink(160, out _));
            string context = $"{name}, {kind}, {group}";
            Assert.IsGreaterThan(70, light.Count(a => a >= 64), context);
            var second = Ink(60, out var secondDrawing);
            var repeat = Alpha(second);
            context += $"; 60/160/60: {first.PixelWidth}x{first.PixelHeight} vs {second.PixelWidth}x{second.PixelHeight}";
            Assert.AreEqual(first.PixelWidth, second.PixelWidth, context);
            Assert.AreEqual(first.PixelHeight, second.PixelHeight, context);
            if (!light.AsSpan().SequenceEqual(repeat))
            {
                int width = first.PixelWidth, height = first.PixelHeight;
                int count = 0, index = -1, left = width, top = height, right = 0, bottom = 0;
                for (int i = 0; i < light.Length; i++)
                {
                    if (light[i] == repeat[i]) continue;
                    if (count++ == 0) index = i;
                    left = Math.Min(left, i % width);
                    right = Math.Max(right, i % width);
                    top = Math.Min(top, i / width);
                    bottom = Math.Max(bottom, i / width);
                }
                context += $"; {count} alpha differences; first [{index}] {light[index]} vs {repeat[index]}" +
                    $"; x={left}..{right}, y={top}..{bottom}" +
                    ReplayEvidence(firstDrawing, secondDrawing, width, height, light, repeat);
            }
            CollectionAssert.AreEqual(light, repeat, context);
            CollectionAssert.AreNotEqual(light, heavy, context);
        }
    }

    // Replay the two original light drawings, not two newly composed substitutes. Never retry the assertion.
    private static string ReplayEvidence(DrawingGroup first, DrawingGroup second, int width, int height,
        byte[] light, byte[] repeat)
    {
        string Match(DrawingGroup drawing)
        {
            var pixels = Alpha(SignatureArt.Render(drawing, width, height));
            if (pixels.AsSpan().SequenceEqual(light)) return "first";
            if (pixels.AsSpan().SequenceEqual(repeat)) return "second";
            return "neither";
        }

        string environment = $"; Windows {Environment.OSVersion.Version}, .NET {Environment.Version}, " +
            $"{CultureInfo.CurrentUICulture.Name}, {Thread.CurrentThread.GetApartmentState()}, CPUs={Environment.ProcessorCount}";
        try
        {
            bool same = XamlWriter.Save(first) == XamlWriter.Save(second);
            return $"; drawing XAML={(same ? "same" : "different")}; replays={Match(first)}/{Match(second)}" + environment;
        }
        catch (Exception ex)
        {
            // A diagnostic failure must not replace the original pixel mismatch.
            return $"; replay unavailable: {ex.GetType().Name}" + environment;
        }
    }

    [TestMethod]
    [DataRow("Avery Jane Montgomery")]
    [DataRow("Christopher Johnson")]
    public void LongFullNameSealStaysTallEnoughForASmallPrint(string name)
    {
        foreach (int group in new[] { 1, 4 })
        {
            var mark = SignatureArt.Create(name, SignatureKind.Seal, group, edge: 420);
            Assert.IsGreaterThanOrEqualTo(100, mark.PixelHeight, "Keep at least ten rows at a 42px width.");
        }
    }

    [TestMethod]
    [DataRow("Ava")]
    [DataRow("James")]
    public void LaterScriptGroupsChangeTheFlourishSilhouette(string name)
    {
        int Height(int group) => SignatureArt.Create(name, SignatureKind.Script, group, edge: 256).PixelHeight;
        Assert.IsGreaterThan(Height(0) * 1.10, (double)Height(3));
        Assert.IsGreaterThan(Height(4) * 1.10, (double)Height(1));
        Assert.IsGreaterThan(Height(5) * 1.10, (double)Height(2));
    }

    [TestMethod]
    [DataRow("Luna", "Lily")]
    [DataRow("Anna", "Avery")]
    [DataRow("Riley Chen", "Riley Park")]
    public void RoundSignetReflectsMoreThanTheFirstLetter(string first, string second)
    {
        static byte[] Signet(string name) => Alpha(SignatureArt.Create(name, SignatureKind.Seal, edge: 128));
        var a = Signet(first);
        var b = Signet(second);
        // Compare inside the disc, ignoring edge antialiasing and the outer ring.
        int difference = Enumerable.Range(0, a.Length).Count(i => Math.Abs(i % 128 - 64) < 36 &&
            Math.Abs(i / 128 - 64) < 36 && Math.Abs(a[i] - b[i]) > 128);
        Assert.IsGreaterThan(300, difference);
    }

    [TestMethod]
    [DataRow("W. Li")]
    [DataRow("Emily Park")]
    [DataRow("Avery Jane Montgomery")]
    public void InkSurvivesReductionToAFooterThumbnail(string name)
    {
        foreach (var kind in new[] { SignatureKind.Script, SignatureKind.Seal })
        for (int group = 0; group < 6; group++)
        {
            var mark = SignatureArt.Create(name, kind, group, edge: 720);
            double scale = Math.Min(42d / mark.PixelWidth, 17d / mark.PixelHeight);
            var reduced = new TransformedBitmap(mark, new ScaleTransform(scale, scale));
            Assert.IsGreaterThan(20, Alpha(reduced).Count(a => a > 32), $"{name}, {kind}, {group}");
        }
    }

    [TestMethod]
    public void NarrowInitialKeepsItsNaturalWidthInsideTheSignet()
    {
        // Group four is the open circle. Exclude the rim when measuring the initial.
        var alpha = Alpha(SignatureArt.Create("I", SignatureKind.Seal, 3, edge: 160));
        int columns = Enumerable.Range(36, 88).Count(x => Enumerable.Range(36, 88).Any(y => alpha[y * 160 + x] > 128));
        Assert.IsLessThan(60, columns);
        Assert.IsGreaterThan(8, columns);
    }
}
