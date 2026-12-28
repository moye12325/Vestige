using Vestige.Imaging;
using Rgb = (float R, float G, float B);

namespace Vestige.Proof;

// Synthetic RGB48 -> BGR24 only. No rounding between exposure and the real tone/color path.
internal sealed class ExposureProof
{
    private readonly Func<Rgb, Rgb> finish;
    private readonly float gain;
    private readonly bool neutral;

    internal ExposureProof(DevelopSettings edit)
    {
        if (edit.Exposure is < -115 or > 130) throw new ArgumentOutOfRangeException(nameof(edit));
        gain = MathF.Pow(2, edit.Exposure / 100f);
        neutral = !edit.HasColorEdits;
        finish = DevelopRenderer.PreparePostExposureProof(edit with { Exposure = 0 });
    }

    internal Rgb Expose(Rgb input, bool protect)
    {
        var (r, g, b) = input;
        const float start = .12f, end = .90f;
        float p = Math.Max(r, Math.Max(g, b));
        if (!protect || gain <= 1 || p <= start) return (r * gain, g * gain, b * gain);
        if (p >= end) return input;

        // Hermite join from full exposure to identity, matching both endpoint slopes.
        float t = (p - start) / (end - start);
        float q = p + (gain - 1) * (1 - t) * (1 - t) * (start + (start + end) * t);
        float scale = q / p;
        return (r * scale, g * scale, b * scale);
    }

    internal readonly record struct Sample(Rgb Exposed, Rgb Output, byte R, byte G, byte B);

    internal Sample Measure(ushort r, ushort g, ushort b, bool protect)
    {
        static byte Reset(ushort code) => (byte)((code + 128) / 257);
        var input = DevelopRenderer.DecodeProof48(r, g, b);
        if (neutral) return new(input, input, Reset(r), Reset(g), Reset(b));
        var exposed = Expose(input, protect);
        var output = finish(exposed);
        return new(exposed, output, DevelopRenderer.Channel(output.R),
            DevelopRenderer.Channel(output.G), DevelopRenderer.Channel(output.B));
    }

    // A5: bound the combined tone/color result, not the exposure stage. This proof
    // operates on RGB48 sRGB input, so the distance to white is in display codes.
    internal Sample MeasureHeadroom(ushort r, ushort g, ushort b)
    {
        var original = Measure(r, g, b, protect: false);
        if (gain <= 1) return original;
        double distance = (ushort.MaxValue - Math.Max(r, Math.Max(g, b))) / 257d;
        double code = 255 - .05 * distance - .95 * 18 * (1 - Math.Exp(-distance / 18));
        float limit = (float)Math.Pow((code / 255 + .055) / 1.055, 2.4);
        var (red, green, blue) = original.Output;
        float peak = Math.Max(red, Math.Max(green, blue));
        if (peak <= limit) return original;
        float scale = limit / peak;
        Rgb output = (red * scale, green * scale, blue * scale);
        return new(original.Exposed, output, DevelopRenderer.Channel(output.R),
            DevelopRenderer.Channel(output.G), DevelopRenderer.Channel(output.B));
    }
}
