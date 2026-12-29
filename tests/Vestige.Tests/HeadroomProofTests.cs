using Vestige.Imaging;
using Vestige.Proof;
using Sample = Vestige.Proof.ExposureProof.Sample;

namespace Vestige.Tests;

[TestClass]
public sealed class HeadroomProofTests
{
    // Same complete reset-based Auto recipe derived in ExposureProofTests.
    private static readonly DevelopSettings Auto = new(122, 22, Shadows: 15, Blacks: -14, Whites: 4,
        Saturation: 2) { Vibrance = 14 };
    internal static readonly byte[] Lamps =
    [
        255,0,0, 0,255,0, 0,0,255, 255,255,0, 0,255,255, 255,0,255, 255,98,16,
        0,0,253, 253,98,16, 253,248,241, 251,219,237, 235,242,253, 240,64,160,
        64,240,160, 160,64,240, 201,148,104, 18,34,58
    ];

    private static Sample Pixel(ExposureProof proof, int r, int g, int b, bool candidate = true) => candidate
        ? proof.MeasureHeadroom((ushort)(257 * r), (ushort)(257 * g), (ushort)(257 * b))
        : proof.Measure((ushort)(257 * r), (ushort)(257 * g), (ushort)(257 * b), protect: false);

    [TestMethod]
    [DataRow(0)]
    [DataRow(-30)]
    public void NonPositiveExposureUnchanged(int ev)
    {
        var proof = new ExposureProof(Auto with { Exposure = ev });
        for (int i = 0; i <= ushort.MaxValue; i++)
        {
            ushort r = (ushort)i, g = (ushort)(65535 - i), b = (ushort)(i / 2);
            Assert.AreEqual(proof.Measure(r, g, b, false), proof.MeasureHeadroom(r, g, b));
        }
    }

    [TestMethod]
    [DataRow(30)]
    [DataRow(100)]
    [DataRow(122)]
    public void GrayAndLampGate(int ev)
    {
        var proof = new ExposureProof(ev == 122 ? Auto : new(ev));
        byte[] Gray(bool candidate) => Enumerable.Range(224, 32).Select(i => Pixel(proof, i, i, i, candidate).R).ToArray();
        var gray = Gray(true);
        int previous = gray[0], reversals = 0, jumps = 0;
        for (int n = 224 * 257; n <= ushort.MaxValue; n++)
        {
            var s = proof.MeasureHeadroom((ushort)n, (ushort)n, (ushort)n);
            Assert.AreEqual((s.R, s.R), (s.G, s.B));
            if (s.R < previous) reversals++;
            if (s.R > previous + 1) jumps++;
            previous = s.R;
        }
        byte[] Bgr(bool candidate) => Enumerable.Range(0, Lamps.Length / 3).SelectMany(i =>
        {
            var s = Pixel(proof, Lamps[i * 3], Lamps[i * 3 + 1], Lamps[i * 3 + 2], candidate);
            return new[] { s.B, s.G, s.R };
        }).ToArray();
        var reset = Lamps.Chunk(3).SelectMany(rgb => rgb.Reverse()).ToArray();
        var before = Bgr(false);
        var after = Bgr(true);
        var colors = new ColorCounts();
        int clips = 0, order = 0;
        for (int i = 0; i < reset.Length; i += 3)
        {
            colors.Add(reset, before, after, i);
            for (int j = i; j < i + 3; j++)
            {
                if (reset[j] < 254 && after[j] >= 254) clips++;
                int k = i + (j - i + 1) % 3;
                if ((reset[j] - reset[k]) * (after[j] - after[k]) < 0) order++;
            }
        }
        int levels = gray.Distinct().Count(), baseline = Gray(false).Distinct().Count();
        int a = gray[27] - gray[17], b = gray[29] - gray[21];
        Console.WriteLine($"EV={ev} levels={baseline}->{levels} gaps={a}/{b} gray={string.Join(',', gray)} " +
            $"reversals/jumps={reversals}/{jumps} clips/order={clips}/{order} lamps={after[21]}/{after[26]} " +
            $"hue/low={colors.HueCompared}/{colors.LowChroma} H={colors.BaselineHueOff}->{colors.ShoulderHueOff} " +
            $"S={colors.BaselineSaturationOff}->{colors.ShoulderSaturationOff}");
        Assert.AreEqual((0, 0, 0, 0), (reversals, jumps, clips, order));
        Assert.AreEqual(255, gray[^1]);
        Assert.IsTrue(gray[..^2].All(v => v < 254) && gray[^2] < 255);
        Assert.IsTrue(levels > baseline && a >= 5 && b >= 4);
        Assert.IsTrue(colors.ShoulderHueOff <= colors.BaselineHueOff &&
            colors.ShoulderSaturationOff <= colors.BaselineSaturationOff);
    }

    [TestMethod]
    public void DarkAndMidtoneGate()
    {
        var proof = new ExposureProof(Auto);
        for (int n = 30; n <= 90; n++) // All distinct colors of the A4 dark frame.
            Assert.AreEqual(Pixel(proof, n, n, n + 14, false), Pixel(proof, n, n, n + 14));
        byte[] Gray(bool candidate) => new[] { 60, 116, 160 }.Select(n => Pixel(proof, n, n, n, candidate).R).ToArray();
        var before = Gray(false);
        var after = Gray(true);
        Console.WriteLine($"60/116/160={string.Join('/', before)}->{string.Join('/', after)}");
        Assert.IsTrue(after[0] > 60 && Math.Abs(after[1] - before[1]) <= 5 && Math.Abs(after[2] - before[2]) <= 5);
    }
}
