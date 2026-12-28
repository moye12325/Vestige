using Rgb = (float R, float G, float B);

namespace Vestige.Imaging;

internal static partial class DevelopRenderer
{
    // Offline proof only. Reuse RGB48 decoding and the unquantized adjustment after
    // exposure, with no exposure or white-balance multiplier applied a second time.
    internal static Rgb DecodeProof48(ushort r, ushort g, ushort b)
    {
        var table = Linear16.Value;
        return (table[r], table[g], table[b]);
    }

    internal static Func<Rgb, Rgb> PreparePostExposureProof(DevelopSettings edit)
    {
        edit.Validate();
        if (edit.Exposure != 0 || edit.Temperature != 0 || edit.Tint != 0 || edit.Monochrome ||
            edit.Mixer != DevelopMixer.Neutral || edit.Curve != DevelopCurve.Neutral ||
            edit.Layers.Count != 0 || edit.Crop != new DevelopCrop() || edit.Finish != DevelopFinish.Neutral)
            throw new ArgumentException("Expected only reset-based Auto tone and saturation controls.", nameof(edit));

        var adjustment = new Adjustment(edit,
            edit is { Contrast: 0, Highlights: 0, Shadows: 0, Blacks: 0, Whites: 0 } ? [] : ToneGain(edit));
        return pixel =>
        {
            var (r, g, b) = pixel;
            adjustment.Apply(ref r, ref g, ref b, 1);
            return (r, g, b);
        };
    }
}
