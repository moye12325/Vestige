using System.Windows;

namespace Vestige.Imaging;

internal static class PreviewViewerMath
{
    public const double MinimumZoom = 0.01;
    public const double MaximumZoom = 32;

    // The source has already been oriented by the decoder. Embedded print DPI
    // must never affect the on-screen aspect ratio or native pixel mapping.
    public static double FitScale(int width, int height, double viewportPixelsX, double viewportPixelsY) =>
        Math.Min(viewportPixelsX / width, viewportPixelsY / height);

    public static Size ImageDipSize(int width, int height, double dpiX, double dpiY, double zoom) =>
        new(width * zoom / dpiX, height * zoom / dpiY);

    public static double ZoomByWheel(double zoom, int delta) =>
        Math.Clamp(zoom * Math.Pow(1.2, delta / 120d), MinimumZoom, MaximumZoom);

    public static Point ImagePointAtViewport(Point pointer, Vector offset, Size image, Size viewport) => new(
        Coordinate(pointer.X, offset.X, image.Width, viewport.Width),
        Coordinate(pointer.Y, offset.Y, image.Height, viewport.Height));

    private static double Coordinate(double pointer, double offset, double image, double viewport) =>
        image > 0 ? Math.Clamp((pointer + offset - Math.Max(0, viewport - image) / 2) / image, 0, 1) : 0.5;

    public static Vector OffsetForAnchor(Point point, Point pointer, Size image, Size viewport) => new(
        Math.Clamp(point.X * image.Width - pointer.X, 0, Math.Max(0, image.Width - viewport.Width)),
        Math.Clamp(point.Y * image.Height - pointer.Y, 0, Math.Max(0, image.Height - viewport.Height)));
}
