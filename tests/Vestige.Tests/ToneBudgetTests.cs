using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class ToneBudgetTests
{
    [TestMethod]
    public void CountFeasibleNeutralCodesBeforePickingAShoulder()
    {
        var limits = new List<int>();
        foreach (var (ev, contrast, shadows, blacks, whites, vibrance, sat) in ExposureCeilingTests.Cases)
        {
            var apply = DevelopRenderer.PrepareGlobalProof(new(ev, contrast, Shadows: shadows, Blacks: blacks,
                Whites: whites, Saturation: sat) { Vibrance = vibrance });
            int Gray(int n) => DevelopRenderer.Channel(apply((byte)n, (byte)n, (byte)n).R);
            int start = Gray(160), levels = Enumerable.Range(160, 65).Select(Gray).Distinct().Count();
            // Independently enumerate the shared endpoint. Include 224 in both intervals.
            int best = Enumerable.Range(0, 256).Where(end => end - (start - 5) + 1 >= levels)
                .Max(end => Math.Min(32, 256 - end));
            int requiredLoss = Math.Max(0, start + levels + 17 - 257);
            Assert.AreEqual(Math.Min(32, 257 - (start - 5) - levels), best);
            Assert.AreEqual(requiredLoss > 5, best < 17);
            limits.Add(best);
            Console.WriteLine($"Budget EV={ev} gray160={start} K={levels} max={best} lossFor17={requiredLoss}");
        }
        CollectionAssert.AreEqual(new[] { 24, 24, 14, 14, 31, 15, 21, 9, 14, 14, 10, 14 }, limits);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void SharedAttenuationCannotPreserveMatchedGray(bool blue)
    {
        // Last linear float that still encodes below the audit threshold, using the actual lookup table.
        float lo = 0, hi = 1;
        while (MathF.BitIncrement(lo) < hi)
        {
            float mid = (lo + hi) / 2;
            if (DevelopRenderer.Channel(mid) < 254) lo = mid; else hi = mid;
        }
        Assert.AreEqual((253, 254), ((int)DevelopRenderer.Channel(lo), (int)DevelopRenderer.Channel(hi)));
        int clipped = 0, grayFails = 0, maxGrayLoss = 0;
        double minScale = 1, maxScale = 0;
        foreach (var (ev, contrast, shadows, blacks, whites, vibrance, sat) in ExposureCeilingTests.Cases)
        {
            var apply = DevelopRenderer.PrepareGlobalProof(new(ev, contrast, Shadows: shadows, Blacks: blacks,
                Whites: whites, Saturation: sat) { Vibrance = vibrance });
            for (byte n = 244; n <= 253; n++)
            {
                var (r, g, b) = blue ? apply(0, 0, n) : apply(n, 98, 16);
                float peak = Math.Max(r, Math.Max(g, b));
                if (DevelopRenderer.Channel(peak) >= 254) clipped++;
                double scale = Math.Min(1, (double)lo / peak);
                minScale = Math.Min(minScale, scale);
                maxScale = Math.Max(maxScale, scale);
                double Linear(int code) => Math.Pow((code / 255d + .055) / 1.055, 2.4);
                double y = blue ? .0722 * Linear(n) : .2126 * Linear(n) + .7152 * Linear(98) + .0722 * Linear(16);
                byte gray = (byte)Math.Round(255 * DevelopRenderer.Encode(y));
                float baseline = apply(gray, gray, gray).R;
                int loss = DevelopRenderer.Channel(baseline) - DevelopRenderer.Channel((float)(baseline * scale));
                if (loss > 1) grayFails++;
                maxGrayLoss = Math.Max(maxGrayLoss, loss);
            }
        }
        Console.WriteLine($"Lamp blue={blue} cap={lo:R} clipped={clipped} scales={minScale:F5}..{maxScale:F5} grayFails={grayFails} maxLoss={maxGrayLoss}");
        Assert.AreEqual((120, 120, blue ? 50 : 78), (clipped, grayFails, maxGrayLoss));
    }
}
