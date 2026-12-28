using System.Numerics;
using Vestige.Imaging;

namespace Vestige.Proof;

internal sealed class PairCounts(bool alreadyClipped, int sharedChannels, int minLuma)
{
    public bool AlreadyClipped { get; } = alreadyClipped;
    public int SharedChannels { get; } = sharedChannels;
    public int MinLuma { get; } = minLuma;
    public int BothFlat { get; set; }
    public int PointOnlyFlat { get; set; }
    public int ShoulderOnlyFlat { get; set; }
    public int NeitherFlat { get; set; }
    public int StillLostBeforeQuantization { get; set; }
    public int ShoulderFlatBeforeQuantization { get; set; }
}

internal sealed class ColorCounts
{
    public int Changed { get; private set; }
    public int HueCompared { get; private set; }
    public int BaselineHueOff { get; private set; }
    public int ShoulderHueOff { get; private set; }
    public int SaturatedCompared { get; private set; }
    public int SaturatedBaselineHueOff { get; private set; }
    public int SaturatedShoulderHueOff { get; private set; }
    public int BaselineSaturationOff { get; private set; }
    public int ShoulderSaturationOff { get; private set; }
    public int LowChroma { get; private set; }
    public int HueOver5 { get; private set; }
    public double MaxHue { get; private set; }
    public int SaturationUpOver5 { get; private set; }
    public int SaturationDownOver5 { get; private set; }
    public double MaxSaturationDelta { get; private set; }

    internal void Add(byte[] reset, byte[] before, byte[] after, int i)
    {
        const double threshold = 5 + 1e-9; // Do not count exact 5-degree or 5-point boundaries.
        Changed++;
        var original = Hsv(reset[i + 2], reset[i + 1], reset[i]);
        var a = Hsv(before[i + 2], before[i + 1], before[i]);
        var b = Hsv(after[i + 2], after[i + 1], after[i]);
        double saturation = b.Saturation - a.Saturation;
        MaxSaturationDelta = Math.Max(MaxSaturationDelta, Math.Abs(saturation));
        if (saturation > threshold) SaturationUpOver5++;
        if (saturation < -threshold) SaturationDownOver5++;
        if (Math.Abs(a.Saturation - original.Saturation) > threshold) BaselineSaturationOff++;
        if (Math.Abs(b.Saturation - original.Saturation) > threshold) ShoulderSaturationOff++;
        if (a.Range < 32 || b.Range < 32)
        {
            LowChroma++;
            return;
        }
        double delta = Distance(a.Hue, b.Hue);
        MaxHue = Math.Max(MaxHue, delta);
        if (delta > threshold) HueOver5++;
        if (original.Range < 32) return;
        HueCompared++;
        bool baselineOff = Distance(original.Hue, a.Hue) > threshold;
        bool shoulderOff = Distance(original.Hue, b.Hue) > threshold;
        if (baselineOff) BaselineHueOff++;
        if (shoulderOff) ShoulderHueOff++;
        if (original.Saturation >= 50)
        {
            SaturatedCompared++;
            if (baselineOff) SaturatedBaselineHueOff++;
            if (shoulderOff) SaturatedShoulderHueOff++;
        }

        static double Distance(double x, double y) => Math.Min(Math.Abs(x - y), 360 - Math.Abs(x - y));
    }

    private static (int Range, double Saturation, double Hue) Hsv(int r, int g, int b)
    {
        int max = Math.Max(r, Math.Max(g, b));
        int range = max - Math.Min(r, Math.Min(g, b));
        if (range == 0) return (0, 0, 0);
        double sector = max == r ? (g - b) / (double)range
            : max == g ? 2 + (b - r) / (double)range : 4 + (r - g) / (double)range;
        return (range, 100d * range / max, (sector * 60 + 360) % 360);
    }
}

internal sealed class ShoulderAudit(DevelopSettings d2, DevelopSettings point)
{
    private readonly Func<byte, byte, byte, (float R, float G, float B)> adjust = DevelopRenderer.PrepareGlobalProof(d2);
    private readonly Func<byte, byte, byte, (float R, float G, float B)> reference = DevelopRenderer.PrepareGlobalProof(point);
    private readonly Dictionary<(bool, int, int), PairCounts> groups = [];
    public IReadOnlyCollection<PairCounts> Pairs => groups.Values;

    public ColorCounts BelowCeiling { get; } = new();
    public ColorCounts AtCeiling { get; } = new();
    public int SourceWhite { get; private set; }
    public int WhiteDimmed { get; private set; }
    public long WhiteDropScaled { get; private set; }

    internal void AddPixel(byte[] reset, byte[] baseline, byte[] shoulder, int i)
    {
        if (reset[i] == 255 && reset[i + 1] == 255 && reset[i + 2] == 255)
        {
            SourceWhite++;
            int drop = ClipDetail.Luma(baseline, i) - ClipDetail.Luma(shoulder, i);
            if (drop > 0) WhiteDimmed++;
            WhiteDropScaled += drop;
        }
        if (baseline[i] == shoulder[i] && baseline[i + 1] == shoulder[i + 1] && baseline[i + 2] == shoulder[i + 2]) return;
        (Clipped(baseline, i) ? AtCeiling : BelowCeiling).Add(reset, baseline, shoulder, i);
    }

    private static bool Clipped(byte[] data, int i) => data[i] >= 254 || data[i + 1] >= 254 || data[i + 2] >= 254;

    internal void AddPair(byte[] reset, int i, int sharedMask, int sumLuma, bool pointFlat, bool shoulderFlat)
    {
        bool clipped = Clipped(reset, i - 3) || Clipped(reset, i);
        int channels = BitOperations.PopCount((uint)sharedMask);
        int band = sumLuma < 2 * 1920000 ? 0 : sumLuma < 2 * 2240000 ? 192 : 224;
        var key = (clipped, channels, band);
        if (!groups.TryGetValue(key, out var group))
            groups[key] = group = new(clipped, channels, band);
        if (pointFlat && shoulderFlat) group.BothFlat++;
        else if (pointFlat) group.PointOnlyFlat++;
        else if (!shoulderFlat) group.NeitherFlat++;
        else
        {
            group.ShoulderOnlyFlat++;
            // JPEG reset is the input. Repeat the transforms without the final LUT and byte rounding.
            if (Math.Abs(Y(i, true) - Y(i - 3, true)) <= 2)
            {
                group.ShoulderFlatBeforeQuantization++;
                if (Math.Abs(Y(i, false) - Y(i - 3, false)) > 2) group.StillLostBeforeQuantization++;
            }
        }

        double Y(int offset, bool compress)
        {
            var pixel = (compress ? adjust : reference)(reset[offset + 2], reset[offset + 1], reset[offset]);
            var (r, g, b) = compress ? HighlightShoulder.Compress(pixel) : pixel;
            return 255 * (.2126 * Encode(r) + .7152 * Encode(g) + .0722 * Encode(b));
        }
        static double Encode(float value) => DevelopRenderer.Encode(Math.Clamp(value, 0, 1));
    }
}
