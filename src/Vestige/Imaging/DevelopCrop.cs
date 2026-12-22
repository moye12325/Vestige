using System.Windows;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

// Edges are normalized in the displayed (rotated) image. Size arguments always describe the input.
internal sealed record DevelopCrop
{
    // A few ULPs at the edge of the unit interval. Only for arithmetic, never input validation.
    private const double EdgeTolerance = 1e-15;

    // Remember the original edges so flipping twice is exact even when 1 - (1 - x) != x.
    private readonly record struct Axis(double Start, double End, bool Flipped = false)
    {
        public double Min => Flipped ? Math.Min(1 - End, Math.BitDecrement(Max)) : Start;
        public double Max => Flipped ? 1 - Start : End;
        public double Span => Max - Min;
        public Axis Flip() => this with { Flipped = !Flipped };

        public Axis Centered(double span)
        {
            double inset = (Span - span) * .5;
            if (inset <= 0) return this;
            double first = Min + inset, last = Max - inset;
            if (first < last) return new(first, last);
            // Even a sub-ULP request needs a nonempty interval inside the old selection.
            first = Math.Min(first, Math.BitDecrement(Max));
            return new(first, Math.BitIncrement(first));
        }

        public (int Offset, int Length) Pixels(int size, bool mirrored)
        {
            // Round the span once, then center it. Break offset ties towards increasing
            // source coordinates, so a turn preserves the same pixels on odd-sized images.
            double tolerance = size * EdgeTolerance;
            int length = Math.Max(1, (int)Math.Floor(Span * size + .5 + tolerance));
            double offset = (Min + Max) * .5 * size - length * .5;
            int first = (int)Math.Floor(offset + .5 + (mirrored ? -tolerance : tolerance));
            return (Math.Clamp(first, 0, size - length), length);
        }
    }

    private readonly Axis x, y;
    public int QuarterTurns { get; }
    public double Left => x.Min;
    public double Top => y.Min;
    public double Right => x.Max;
    public double Bottom => y.Max;

    public DevelopCrop(int quarterTurns = 0, double left = 0, double top = 0, double right = 1, double bottom = 1)
        : this(quarterTurns, new Axis(left, right), new Axis(top, bottom))
    {
        if (quarterTurns is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(quarterTurns));
        if (!(left >= 0 && left < 1)) throw new ArgumentOutOfRangeException(nameof(left));
        if (!(top >= 0 && top < 1)) throw new ArgumentOutOfRangeException(nameof(top));
        if (!(right > left && right <= 1)) throw new ArgumentOutOfRangeException(nameof(right));
        if (!(bottom > top && bottom <= 1)) throw new ArgumentOutOfRangeException(nameof(bottom));
    }

    private DevelopCrop(int turns, Axis horizontal, Axis vertical) => (QuarterTurns, x, y) = (turns, horizontal, vertical);

    public DevelopCrop RotateClockwise() => new((QuarterTurns + 1) % 4, y.Flip(), x);

    // Only the visible edges and orientation belong to the value, including after recipe reload.
    public bool Equals(DevelopCrop? other) => other != null && QuarterTurns == other.QuarterTurns &&
        Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
    public override int GetHashCode() => HashCode.Combine(QuarterTurns, Left, Top, Right, Bottom);

    private (int Width, int Height) OrientedSize(int sourceWidth, int sourceHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceHeight);
        return QuarterTurns % 2 == 0 ? (sourceWidth, sourceHeight) : (sourceHeight, sourceWidth);
    }

    public Int32Rect PixelBounds(int sourceWidth, int sourceHeight)
    {
        var size = OrientedSize(sourceWidth, sourceHeight);
        var (left, width) = x.Pixels(size.Width, QuarterTurns is 1 or 2);
        var (top, height) = y.Pixels(size.Height, QuarterTurns is 2 or 3);
        return new(left, top, width, height);
    }

    // aspect = displayed pixel width / height. Shrink just one axis without quantizing the recipe.
    public DevelopCrop FitAspect(int sourceWidth, int sourceHeight, double aspect)
    {
        if (!double.IsFinite(aspect) || aspect <= 0) throw new ArgumentOutOfRangeException(nameof(aspect));
        var size = OrientedSize(sourceWidth, sourceHeight);
        // Compare in common units without multiplying by a potentially huge aspect.
        double unitX = size.Width / Math.Max(1, aspect);
        double unitY = size.Height * Math.Min(1, aspect);
        double width = x.Span * unitX, height = y.Span * unitY;
        // Repeating a preset must not trim the opposite edge due to subtraction error.
        if (Math.Abs(width - height) <= EdgeTolerance * (unitX + unitY)) return this;
        return width > height ? new(QuarterTurns, x.Centered(height / unitX), y)
                              : new(QuarterTurns, x, y.Centered(width / unitY));
    }

    public BitmapSource Apply(BitmapSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var bounds = PixelBounds(source.PixelWidth, source.PixelHeight);
        if (!source.IsFrozen)
        {
            source = new WriteableBitmap(source);
            source.Freeze();
        }
        // FramePhoto has already applied EXIF. Reuse the lossless quarter-turn transforms only.
        var rotated = ImageThumbnails.Orient(source, QuarterTurns switch { 1 => 6, 2 => 3, 3 => 8, _ => 1 });
        if (bounds.Width == rotated.PixelWidth && bounds.Height == rotated.PixelHeight) return rotated;
        var result = new CroppedBitmap(rotated, bounds);
        result.Freeze();
        return result;
    }
}