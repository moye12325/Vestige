using System.Numerics;
using System.Text.Json.Serialization;

namespace Vestige.Imaging;

internal readonly record struct DevelopWheel([property: JsonRequired] int Hue, [property: JsonRequired] int Saturation,
    [property: JsonRequired] int Luminance)
{
    internal void Validate()
    {
        if (Hue is < 0 or >= 360 || Saturation is < 0 or > 100 || Luminance is < -100 or > 100)
            throw new ArgumentOutOfRangeException(nameof(DevelopWheel));
    }

    internal static Vector3 Spectrum(float degrees)
    {
        float h = degrees / 60f;
        float x = 1 - Math.Abs(h % 2 - 1);
        return h switch
        {
            < 1 => new(1, x, 0), < 2 => new(x, 1, 0), < 3 => new(0, 1, x),
            < 4 => new(0, x, 1), < 5 => new(x, 0, 1), _ => new(1, 0, x)
        };
    }

    internal Vector3 Offset()
    {
        Vector3 color = Spectrum(Hue);
        float luma = Vector3.Dot(color, new(.2126f, .7152f, .0722f));
        return (color - new Vector3(luma)) * (Saturation * .78f) + new Vector3(Luminance * .64f);
    }
}

internal sealed record DevelopGrade([property: JsonRequired] DevelopWheel Shadows,
    [property: JsonRequired] DevelopWheel Midtones, [property: JsonRequired] DevelopWheel Highlights,
    [property: JsonRequired] int Balance)
{
    internal static readonly DevelopGrade Neutral = new(default, default, default, 0);
    internal void Validate()
    {
        Shadows.Validate(); Midtones.Validate(); Highlights.Validate();
        if (Balance is < -100 or > 100) throw new ArgumentOutOfRangeException(nameof(Balance));
    }

    // Smooth overlapping tonal ranges, indexed by display luminance after compositing.
    internal Vector3[] BuildTable(int scale = 1)
    {
        var table = new Vector3[255 * scale + 1];
        var low = Shadows.Offset(); var mid = Midtones.Offset(); var high = Highlights.Offset();
        for (int i = 1; i < 255 * scale; i++)
        {
            float t = i / (255f * scale);
            float envelope = 4 * t * (1 - t);
            float tone = t + Balance * .0024f * envelope;
            float distance = Math.Abs(2 * tone - 1);
            var extreme = tone < .5f ? low : high;
            table[i] = Vector3.Lerp(mid, extreme, distance * distance * (3 - 2 * distance)) * envelope;
        }
        return table;
    }
}
