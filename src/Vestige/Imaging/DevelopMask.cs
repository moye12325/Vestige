using System.Collections.Immutable;
using System.Windows;

namespace Vestige.Imaging;

// Coordinates refer to the full EXIF-corrected image, before user rotation and crop.
internal abstract record DevelopMask
{
    public double Feather { get; }

    private protected DevelopMask(double feather) => Feather = Unit(feather, nameof(feather));

    internal static double Unit(double value, string name) => value is >= 0 and <= 1
        ? value : throw new ArgumentOutOfRangeException(name);

    private protected static Point Checked(Point point, string name)
    {
        Unit(point.X, name);
        Unit(point.Y, name);
        return point;
    }

    private protected static double Positive(double value, string name) => value > 0 && double.IsFinite(value)
        ? value : throw new ArgumentOutOfRangeException(name);

    // Inclusive hard edges: subtracting normalized coordinates loses precision before
    // aspect scaling. Bound the allowance relative to the feature, even for tiny radii.
    private protected static double EdgeError(double span, double scale) => Math.Min(span * 1e-9, scale * 1e-15);

    // Distance and radius share units. Only the feathered band needs a square root.
    private protected static double Falloff(double squared, double radius, double feather)
    {
        double inner = radius * (1 - feather);
        if (squared <= inner * inner) return 1;
        if (squared >= radius * radius) return 0;
        double t = Math.Clamp((1 - Math.Sqrt(squared) / radius) / feather, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public DevelopMaskSampler Prepare(int width, int height) => new(this, width, height, 1, false);
    internal abstract Func<double, double, double> Compile(int width, int height);
}

// Geometry is reusable across edits. Validate init setters too, so with-expressions stay safe.
internal sealed record DevelopLocalLayer
{
    public DevelopMask Mask { get; init => field = value ?? throw new ArgumentNullException(nameof(Mask)); }
    public DevelopSettings Settings
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Validate();
            if (value.Crop != new DevelopCrop() || value.Layers.Count != 0 || value.Finish != DevelopFinish.Neutral)
                throw new ArgumentException(Ui.Text("局部调整只能包含光线和色彩参数。"), nameof(Settings));
            field = value;
        }
    }
    public double Opacity { get; init => field = DevelopMask.Unit(value, nameof(Opacity)); }
    public bool Visible { get; init; }
    public bool Inverted { get; init; }

    public DevelopLocalLayer(DevelopMask mask, DevelopSettings settings, double opacity = 1,
        bool visible = true, bool inverted = false) =>
        (Mask, Settings, Opacity, Visible, Inverted) = (mask, settings, opacity, visible, inverted);

    public DevelopMaskSampler Prepare(int width, int height) =>
        new(Mask, width, height, Visible ? Opacity : 0, Inverted);
}

// Prepare once per frame. All captured data is read-only and shared across rendering threads.
internal sealed class DevelopMaskSampler
{
    private readonly Func<double, double, double> sample;
    private readonly double opacity, width, height;
    private readonly bool inverted;

    internal DevelopMaskSampler(DevelopMask mask, int width, int height, double opacity, bool inverted)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        this.opacity = opacity;
        this.inverted = inverted;
        this.width = width;
        this.height = height;
        sample = opacity == 0 ? static (_, _) => 0 : mask.Compile(width, height);
    }

    // Divide directly so the center pixel of an odd-sized image maps exactly to .5.
    public double PixelWeight(int x, int y) => Weight((x + .5) / width, (y + .5) / height);

    public double Weight(double x, double y)
    {
        if (opacity == 0 || !(x >= 0 && x <= 1 && y >= 0 && y <= 1)) return 0;
        double value = sample(x, y);
        return opacity * (inverted ? 1 - value : value);
    }
}

internal sealed record DevelopLinearMask : DevelopMask
{
    public Point Start { get; }
    public Point End { get; }

    public DevelopLinearMask(Point start, Point end, double feather = 1) : base(feather)
    {
        Start = Checked(start, nameof(start));
        End = Checked(end, nameof(end));
        if (start == end) throw new ArgumentException("Gradient endpoints must differ.", nameof(end));
    }

    // Start is clear, End is full. Feather scales the linear ramp about its midpoint.
    internal override Func<double, double, double> Compile(int width, int height)
    {
        double dx = (End.X - Start.X) * width, dy = (End.Y - Start.Y) * height;
        // Scale once to keep even subnormal axes usable. Compare the projection
        // directly with half its span, avoiding two roundings through a unit vector.
        double scale = Math.Max(Math.Abs(dx), Math.Abs(dy));
        double ux = dx / scale * width, uy = dy / scale * height;
        double span = (End.X - Start.X) * ux + (End.Y - Start.Y) * uy;
        double threshold = span - EdgeError(span, Math.Abs(ux) + Math.Abs(uy));
        return (x, y) =>
        {
            double projected = (x - Start.X) * ux + (y - Start.Y) * uy;
            if (Feather == 0) return projected * 2 >= threshold ? 1 : 0;
            return Math.Clamp(.5 + (projected / span - .5) / Feather, 0, 1);
        };
    }
}

internal sealed record DevelopRadialMask : DevelopMask
{
    public Point Center { get; }
    public double RadiusX { get; }
    public double RadiusY { get; }
    public double AngleDegrees { get; }

    public DevelopRadialMask(Point center, double radiusX, double radiusY, double feather = .5,
        double angleDegrees = 0) : base(feather)
    {
        Center = Checked(center, nameof(center));
        RadiusX = Positive(radiusX, nameof(radiusX));
        RadiusY = Positive(radiusY, nameof(radiusY));
        AngleDegrees = double.IsFinite(angleDegrees) ? angleDegrees : throw new ArgumentOutOfRangeException(nameof(angleDegrees));
    }

    // Radii are fractions of image width and height before clockwise rotation.
    internal override Func<double, double, double> Compile(int width, int height)
    {
        var (sin, cos) = double.SinCosPi((AngleDegrees % 360) / 180);
        double xy = sin * height / width, yx = -sin * width / height;
        double error = EdgeError(1, (Math.Abs(cos) + Math.Abs(xy)) / RadiusX + (Math.Abs(cos) + Math.Abs(yx)) / RadiusY);
        double hardLimit = (1 + error) * (1 + error);
        return (x, y) =>
        {
            double dx = x - Center.X, dy = y - Center.Y;
            double u = (cos * dx + xy * dy) / RadiusX;
            double v = (yx * dx + cos * dy) / RadiusY;
            double squared = u * u + v * v;
            if (Feather == 0) return squared <= hardLimit ? 1 : 0;
            return Falloff(squared, 1, Feather);
        };
    }
}

internal sealed record DevelopBrushMask : DevelopMask
{
    public ImmutableArray<ImmutableArray<Point>> Strokes { get; }
    public double Radius { get; }

    public DevelopBrushMask(IEnumerable<Point> points, double radius, double feather = .5)
        : this([points], radius, feather) { }

    public static DevelopBrushMask FromStrokes(IEnumerable<IEnumerable<Point>> strokes, double radius, double feather = .5)
        => new(strokes, radius, feather);

    private DevelopBrushMask(IEnumerable<IEnumerable<Point>> strokes, double radius, double feather) : base(feather)
    {
        Radius = Positive(radius, nameof(radius));
        ArgumentNullException.ThrowIfNull(strokes);
        var paths = ImmutableArray.CreateBuilder<ImmutableArray<Point>>();
        foreach (var stroke in strokes)
        {
            ArgumentNullException.ThrowIfNull(stroke);
            var path = stroke.ToImmutableArray();
            if (path.IsEmpty) throw new ArgumentException("A stroke requires a point.", nameof(strokes));
            foreach (Point point in path) Checked(point, nameof(strokes));
            paths.Add(path);
        }
        if (paths.Count == 0) throw new ArgumentException("A brush requires a stroke.", nameof(strokes));
        Strokes = paths.ToImmutable();
    }

    public bool Equals(DevelopBrushMask? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || Radius != other.Radius || Feather != other.Feather ||
            Strokes.Length != other.Strokes.Length) return false;
        for (int i = 0; i < Strokes.Length; i++)
            if (!Strokes[i].AsSpan().SequenceEqual(other.Strokes[i].AsSpan())) return false;
        return true;
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Radius);
        hash.Add(Feather);
        foreach (var path in Strokes)
        {
            hash.Add(path.Length);
            foreach (Point point in path) hash.Add(point);
        }
        return hash.ToHashCode();
    }

    // The brush radius is a fraction of the shorter image edge, so dabs stay circular.
    internal override Func<double, double, double> Compile(int width, int height)
    {
        double shortSide = Math.Min(width, height);
        double sx = width / shortSide, sy = height / shortSide;
        var index = new StrokeIndex(Strokes, sx, sy);
        if (Feather == 0)
        {
            double outer = Radius + EdgeError(Radius, Math.Max(sx, sy));
            double hardLimit = outer * outer;
            // The search itself must include the same tolerance as the final comparison.
            return (x, y) => index.NearestSquared(x * sx, y * sy, hardLimit, hardLimit) <= hardLimit ? 1 : 0;
        }
        double inner = Radius * (1 - Feather);
        double limit = Radius * Radius, innerSquared = inner * inner;
        return (x, y) =>
        {
            double distance = index.NearestSquared(x * sx, y * sy, limit, innerSquared);
            return Falloff(distance, Radius, Feather);
        };
    }

    // Balanced hierarchy over segments. Only the temporary index is reordered or compacted.
    // Long freehand paths retain their original locality and linear build cost.
    // A nearest-distance query gives the union of all strokes, including round end caps.
    private sealed class StrokeIndex
    {
        private const int LeafSize = 8;
        private readonly Segment[] segments;
        private readonly Rect[] boxes;
        private readonly int count;
        private readonly Vector axis;

        private readonly struct Segment(Point a, Point b)
        {
            private readonly Vector delta = b - a;
            private readonly double lengthSquared = (b - a).LengthSquared;
            public bool SameEndpoints(Point first, Point last) =>
                (a == first && b == last) || (a == last && b == first);

            public Rect Bounds(Vector axis) => axis == default ? new(a, b) : new(Rotate(a, axis), Rotate(b, axis));

            public uint SpatialKey(double sx, double sy)
            {
                // Interleave 16-bit midpoint coordinates for spatial locality. Keys affect only
                // traversal order, never distances or which points belong to each stroke.
                static uint Spread(uint v)
                {
                    v = (v | v << 8) & 0x00FF00FF;
                    v = (v | v << 4) & 0x0F0F0F0F;
                    v = (v | v << 2) & 0x33333333;
                    return (v | v << 1) & 0x55555555;
                }
                return Spread((uint)((a.X + b.X) * .5 / sx * 65535)) |
                    (Spread((uint)((a.Y + b.Y) * .5 / sy * 65535)) << 1);
            }

            public double DistanceSquared(double x, double y)
            {
                double dx = x - a.X, dy = y - a.Y;
                double projection = dx * delta.X + dy * delta.Y;
                if (projection <= 0) return dx * dx + dy * dy;
                if (projection >= lengthSquared)
                {
                    dx = x - b.X;
                    dy = y - b.Y;
                }
                else
                {
                    double t = projection / lengthSquared;
                    dx -= t * delta.X;
                    dy -= t * delta.Y;
                }
                return dx * dx + dy * dy;
            }
        }

        private static Point Rotate(Point p, Vector axis) =>
            new(p.X * axis.X + p.Y * axis.Y, p.Y * axis.X - p.X * axis.Y);

        public StrokeIndex(ImmutableArray<ImmutableArray<Point>> strokes, double sx, double sy)
        {
            Point Scale(Point p) => new(p.X * sx, p.Y * sy);
            segments = new Segment[strokes.Sum(path => Math.Max(1, path.Length - 1))];
            int next = 0, diagonal = 0, votes = 0;
            Vector direction = default;
            void Add(Point a, Point b)
            {
                // Consecutive identical or reversed segments have exactly the same support.
                if (next != 0 && segments[next - 1].SameEndpoints(a, b)) return;
                segments[next++] = new(a, b);
                Vector d = b - a;
                if (Math.Abs(d.X) > .1 && Math.Abs(d.Y) > .1)
                {
                    diagonal++;
                    // Majority vote for a common axis, ignoring the direction of travel.
                    // One outlying stroke at the end must not reorient the whole index.
                    d.Normalize();
                    if (votes == 0) direction = d;
                    votes += Math.Abs(Vector.CrossProduct(direction, d)) < 1e-6 ? 1 : -1;
                }
            }
            foreach (var path in strokes)
            {
                Point previous = Scale(path[0]);
                if (path.Length == 1) Add(previous, previous);
                for (int i = 1; i < path.Length; i++)
                {
                    Point current = Scale(path[i]);
                    Add(previous, current);
                    previous = current;
                }
            }
            count = next;
            if (strokes.Length >= 64)
            {
                var keys = new uint[count];
                for (int i = 0; i < count; i++) keys[i] = segments[i].SpatialKey(sx, sy);
                Array.Sort(keys, segments, 0, count);
            }
            // Overlapping long diagonal strokes can occupy the same axis-aligned box.
            // Orient the hierarchy along a representative segment. Exact distances still
            // use the original points. Inflate leaf bounds for rotation roundoff.
            if (count >= 64 && diagonal > count / 2 && votes > 0) axis = direction;
            int leaves = (count - 1) / LeafSize + 1;
            boxes = new Rect[2 * (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)leaves)];
            Build(1, 0, count);
        }

        private Rect Build(int node, int start, int end)
        {
            Rect box;
            if (end - start <= LeafSize)
            {
                box = segments[start].Bounds(axis);
                for (int i = start + 1; i < end; i++) box.Union(segments[i].Bounds(axis));
                if (axis != default)
                {
                    double pad = 4e-15 * (1 + Math.Abs(box.X) + Math.Abs(box.Y) + box.Width + box.Height);
                    box.Inflate(pad, pad);
                }
            }
            else
            {
                int mid = start + (end - start) / 2;
                box = Build(node * 2, start, mid);
                box.Union(Build(node * 2 + 1, mid, end));
            }
            return boxes[node] = box;
        }

        public double NearestSquared(double x, double y, double limit, double innerSquared)
        {
            Point query = axis == default ? new(x, y) : Rotate(new(x, y), axis);
            if (LowerBound(1, query.X, query.Y) > limit) return double.PositiveInfinity;
            // Hard edges include points exactly at the radius. Use a strictly larger sentinel.
            return Search(1, 0, count, x, y, query, innerSquared, Math.BitIncrement(limit));
        }

        private double LowerBound(int node, double x, double y)
        {
            ref readonly Rect box = ref boxes[node];
            double dx = Math.Max(0, Math.Max(box.Left - x, x - box.Right));
            double dy = Math.Max(0, Math.Max(box.Top - y, y - box.Bottom));
            return dx * dx + dy * dy;
        }

        private double Search(int node, int start, int end, double x, double y, Point query, double innerSquared, double best)
        {
            if (end - start <= LeafSize)
            {
                for (int i = start; i < end; i++)
                {
                    best = Math.Min(best, segments[i].DistanceSquared(x, y));
                    if (best <= innerSquared) break;
                }
                return best;
            }

            // Visit the nearer child first. Its result can rule out the other subtree.
            int mid = start + (end - start) / 2, left = node * 2, right = left + 1;
            double a = LowerBound(left, query.X, query.Y), b = LowerBound(right, query.X, query.Y);
            if (a <= b)
            {
                if (a < best) best = Search(left, start, mid, x, y, query, innerSquared, best);
                if (best > innerSquared && b < best) best = Search(right, mid, end, x, y, query, innerSquared, best);
            }
            else
            {
                if (b < best) best = Search(right, mid, end, x, y, query, innerSquared, best);
                if (best > innerSquared && a < best) best = Search(left, start, mid, x, y, query, innerSquared, best);
            }
            return best;
        }
    }
}
