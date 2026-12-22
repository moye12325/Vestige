using System.Text.Json.Serialization;

namespace Vestige.Imaging;

internal sealed record DevelopCurve(
    [property: JsonRequired] int Shadows = 0, [property: JsonRequired] int Darks = 0,
    [property: JsonRequired] int Lights = 0, [property: JsonRequired] int Highlights = 0)
{
    internal static DevelopCurve Neutral { get; } = new();

    // Interpolate offsets at the four region centers, pinning black and white.
    // Smoothstep's maximum slope is 1.5. With offsets limited to ±.075 the
    // resulting curve has slope >= .1, even at opposite slider extremes.
    public double Map(double normalized)
    {
        double x = Math.Clamp(normalized, 0, 1);
        static double Blend(int a, int b, double t) => a + (b - a) * t * t * (3 - 2 * t);
        double offset = x switch
        {
            < .125 => Blend(0, Shadows, x * 8),
            < .375 => Blend(Shadows, Darks, x * 4 - .5),
            < .625 => Blend(Darks, Lights, x * 4 - 1.5),
            < .875 => Blend(Lights, Highlights, x * 4 - 2.5),
            _ => Blend(Highlights, 0, x * 8 - 7)
        };
        return x + .00075 * offset;
    }
}

internal sealed record DevelopBand([property: JsonRequired] int Hue = 0,
    [property: JsonRequired] int Saturation = 0, [property: JsonRequired] int Luminance = 0);

internal sealed record DevelopMixer
{
    internal const int Count = 8;
    private static readonly DevelopBand Zero = new();
    internal static DevelopMixer Neutral { get; } = new();

    [JsonRequired] public DevelopBand Red { get; init; } = Zero;
    [JsonRequired] public DevelopBand Orange { get; init; } = Zero;
    [JsonRequired] public DevelopBand Yellow { get; init; } = Zero;
    [JsonRequired] public DevelopBand Green { get; init; } = Zero;
    [JsonRequired] public DevelopBand Aqua { get; init; } = Zero;
    [JsonRequired] public DevelopBand Blue { get; init; } = Zero;
    [JsonRequired] public DevelopBand Purple { get; init; } = Zero;
    [JsonRequired] public DevelopBand Magenta { get; init; } = Zero;

    public DevelopBand Get(int index) => index switch
    {
        0 => Red, 1 => Orange, 2 => Yellow, 3 => Green,
        4 => Aqua, 5 => Blue, 6 => Purple, 7 => Magenta,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    public DevelopMixer With(int index, DevelopBand value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return index switch
        {
            0 => this with { Red = value },
            1 => this with { Orange = value },
            2 => this with { Yellow = value },
            3 => this with { Green = value },
            4 => this with { Aqua = value },
            5 => this with { Blue = value },
            6 => this with { Purple = value },
            7 => this with { Magenta = value },
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }
}
