using System.Numerics;
using System.Text.Json.Serialization;

namespace Vestige.Imaging;

internal readonly record struct CurveKnot([property: JsonRequired] byte X, [property: JsonRequired] byte Y);

internal sealed class DevelopPointCurve : IEquatable<DevelopPointCurve>
{
    public const int MaxKnots = 16;
    public static DevelopPointCurve Linear { get; } = new([new(0, 0), new(255, 255)]);
    public IReadOnlyList<CurveKnot> Knots { get; }
    private readonly double[] tangent;

    public DevelopPointCurve(IReadOnlyList<CurveKnot> knots)
    {
        if (knots is not { Count: >= 2 and <= MaxKnots } || knots[0].X != 0 || knots[^1].X != 255)
            throw new ArgumentException(nameof(knots));
        Knots = Array.AsReadOnly(knots.ToArray());
        tangent = new double[knots.Count];
        Span<double> secants = stackalloc double[knots.Count - 1];
        for (int i = 0; i < secants.Length; i++)
        {
            int width = knots[i + 1].X - knots[i].X;
            if (width <= 0) throw new ArgumentException(nameof(knots));
            secants[i] = (knots[i + 1].Y - knots[i].Y) / (double)width;
        }
        tangent[0] = secants[0];
        tangent[^1] = secants[^1];
        for (int i = 1; i < secants.Length; i++)
            tangent[i] = secants[i - 1] * secants[i] <= 0 ? 0 : (secants[i - 1] + secants[i]) / 2;

        // Fritsch–Carlson: keep the two relative tangents inside the radius-three disk.
        for (int i = 0; i < secants.Length; i++)
        {
            if (secants[i] == 0) { tangent[i] = tangent[i + 1] = 0; continue; }
            double a = tangent[i] / secants[i], b = tangent[i + 1] / secants[i];
            double norm2 = a * a + b * b;
            if (norm2 <= 9) continue;
            double scale = 3 / Math.Sqrt(norm2);
            tangent[i] *= scale;
            tangent[i + 1] *= scale;
        }
    }

    public double Map(double value)
    {
        int i = 1;
        while (i < Knots.Count - 1 && value > Knots[i].X) i++;
        var a = Knots[i - 1];
        var b = Knots[i];
        int width = b.X - a.X;
        double t = Math.Clamp((value - a.X) / width, 0, 1);
        double interpolation = a.Y + (b.Y - a.Y) * t * t * (3 - 2 * t);
        return interpolation + width * t * (1 - t) * ((1 - t) * tangent[i - 1] - t * tangent[i]);
    }

    public bool Equals(DevelopPointCurve? other) => ReferenceEquals(this, other) || other != null && Knots.SequenceEqual(other.Knots);
    public override bool Equals(object? obj) => obj is DevelopPointCurve other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var knot in Knots) hash.Add(knot);
        return hash.ToHashCode();
    }
}

internal sealed record DevelopPointCurves
{
    internal static DevelopPointCurves Neutral { get; } = new();
    [JsonRequired] public DevelopPointCurve Master { get; init; } = DevelopPointCurve.Linear;
    [JsonRequired] public DevelopPointCurve Red { get; init; } = DevelopPointCurve.Linear;
    [JsonRequired] public DevelopPointCurve Green { get; init; } = DevelopPointCurve.Linear;
    [JsonRequired] public DevelopPointCurve Blue { get; init; } = DevelopPointCurve.Linear;

    public void Validate()
    {
        if (Master == null || Red == null || Green == null || Blue == null) throw new ArgumentException(nameof(DevelopPointCurves));
    }

    public void Apply<T>(T[] pixels, int width, int height, ParallelOptions options) where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        int scale = int.CreateChecked(T.MaxValue) / 255;
        T[] Build(DevelopPointCurve curve) => Enumerable.Range(0, 255 * scale + 1)
            .Select(i => T.CreateSaturating(Math.Round(curve.Map(Master.Map(i / (double)scale)) * scale))).ToArray();
        var r = Build(Red);
        var g = Build(Green);
        var b = Build(Blue);
        Parallel.For(0, height, options, y =>
        {
            for (int i = y * width * 3; i < (y + 1) * width * 3; i += 3)
            {
                pixels[i] = b[int.CreateChecked(pixels[i])];
                pixels[i + 1] = g[int.CreateChecked(pixels[i + 1])];
                pixels[i + 2] = r[int.CreateChecked(pixels[i + 2])];
            }
        });
    }
}
