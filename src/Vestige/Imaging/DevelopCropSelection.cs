using System.Windows;

namespace Vestige.Imaging;

internal sealed record DevelopCropSelection(Rect ViewBounds, DevelopCrop Crop)
{
    // Centered Stretch.Uniform. Use the natural size of the preview after rotation and cropping.
    public static Rect ImageBounds(Rect viewport, Size preview)
    {
        if (!Positive(viewport.Width) || !Positive(viewport.Height) ||
            !double.IsFinite(viewport.Right) || !double.IsFinite(viewport.Bottom) ||
            !Positive(preview.Width) || !Positive(preview.Height)) return Rect.Empty;

        double width = viewport.Width, height = viewport.Height;
        double scaleX = width / preview.Width, scaleY = height / preview.Height;
        if (scaleX < scaleY) height = preview.Height * scaleX;
        else if (scaleY < scaleX) width = preview.Width * scaleY;
        if (!Positive(width) || !Positive(height)) return Rect.Empty;
        return new(viewport.X + (viewport.Width - width) / 2, viewport.Y + (viewport.Height - height) / 2,
            width, height);
    }

    private static bool Positive(double value) => double.IsFinite(value) && value > 0;

    // All view coordinates are DIPs relative to the same element. Keep current and preview
    // fixed for the gesture. Aspect is displayed width / height, null for a free drag.
    public static DevelopCropSelection? TryCreate(DevelopCrop current, Rect viewport, Size preview,
        Point start, Point end, double? aspect = null, double minimumSize = 4)
    {
        Rect image = ImageBounds(viewport, preview);
        // Compare edges directly. Rect.Contains can reject its own BottomRight when
        // subtracting a fractional display width or height introduces rounding error.
        if (!(start.X >= image.Left && start.X <= image.Right &&
              start.Y >= image.Top && start.Y <= image.Bottom)) return null;
        if (!double.IsFinite(end.X) || !double.IsFinite(end.Y) || !Positive(minimumSize)) return null;

        double x = Math.Clamp(end.X, image.Left, image.Right);
        double y = Math.Clamp(end.Y, image.Top, image.Bottom);
        double width = Math.Abs(x - start.X), height = Math.Abs(y - start.Y);
        if (width == 0 || height == 0) return null;

        // Keep mouse-down anchored. Shrink only the overlong side of the clipped drag.
        if (aspect is double ratio)
        {
            if (!Positive(ratio)) return null;
            if (width / height > ratio) x = start.X + Math.CopySign(height * ratio, x - start.X);
            else if (width / height < ratio) y = start.Y + Math.CopySign(width / ratio, y - start.Y);
        }

        Rect bounds = new(start, new Point(x, y));
        if (bounds.Width < minimumSize || bounds.Height < minimumSize) return null;

        // The displayed axes are already rotated. Compose with the recipe's exact edges,
        // without quantizing them to the (possibly downsampled) preview's pixel grid.
        double left = Map(bounds.Left, image.Left, image.Right, current.Left, current.Right);
        double right = Map(bounds.Right, image.Left, image.Right, current.Left, current.Right);
        double top = Map(bounds.Top, image.Top, image.Bottom, current.Top, current.Bottom);
        double bottom = Map(bounds.Bottom, image.Top, image.Bottom, current.Top, current.Bottom);
        if (!(left < right && top < bottom)) return null;
        if (left == current.Left && right == current.Right && top == current.Top && bottom == current.Bottom)
            return new(bounds, current);
        return new(bounds, new DevelopCrop(current.QuarterTurns, left, top, right, bottom));
    }

    private static double Map(double value, double start, double end, double min, double max)
    {
        if (value <= start) return min;
        if (value >= end) return max;
        double fraction = (value - start) / (end - start);
        return Math.Clamp(min + fraction * (max - min), min, max);
    }
}
