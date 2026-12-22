namespace Vestige.Imaging;

internal enum DevelopToneRegion { Blacks, Shadows, Exposure, Highlights, Whites }

internal static class DevelopHistogramInteraction
{
    private static int Limit(DevelopToneRegion region) => region switch
    {
        DevelopToneRegion.Exposure => 300,
        DevelopToneRegion.Blacks or DevelopToneRegion.Shadows or DevelopToneRegion.Highlights or DevelopToneRegion.Whites => 100,
        _ => throw new ArgumentOutOfRangeException(nameof(region))
    };

    public static DevelopToneRegion RegionAt(double x, double width)
    {
        if (!double.IsFinite(width) || width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (!double.IsFinite(x)) throw new ArgumentOutOfRangeException(nameof(x));
        int index = (int)(Math.Clamp(x, 0, width) / width * 5);
        return index switch
        {
            0 => DevelopToneRegion.Blacks,
            1 => DevelopToneRegion.Shadows,
            2 => DevelopToneRegion.Exposure,
            3 => DevelopToneRegion.Highlights,
            _ => DevelopToneRegion.Whites
        };
    }

    public static DevelopSettings WithValue(DevelopSettings settings, DevelopToneRegion region, int value)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var updated = region switch
        {
            DevelopToneRegion.Blacks => settings with { Blacks = value },
            DevelopToneRegion.Shadows => settings with { Shadows = value },
            DevelopToneRegion.Exposure => settings with { Exposure = value },
            DevelopToneRegion.Highlights => settings with { Highlights = value },
            DevelopToneRegion.Whites => settings with { Whites = value },
            _ => throw new ArgumentOutOfRangeException(nameof(region))
        };
        updated.Validate();
        return updated;
    }

    // The midpoint of a vertical drag maps to zero; dragging half the chart height
    // reaches that region's positive or negative limit.
    public static int DragValue(DevelopToneRegion region, int initialValue, double startY, double currentY, double chartHeight)
    {
        int limit = Limit(region);
        if (initialValue < -limit || initialValue > limit) throw new ArgumentOutOfRangeException(nameof(initialValue));
        if (!double.IsFinite(startY)) throw new ArgumentOutOfRangeException(nameof(startY));
        if (!double.IsFinite(currentY)) throw new ArgumentOutOfRangeException(nameof(currentY));
        if (!double.IsFinite(chartHeight) || chartHeight <= 0) throw new ArgumentOutOfRangeException(nameof(chartHeight));
        double value = initialValue + (startY - currentY) * (2 * limit / chartHeight);
        return (int)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), -limit, limit);
    }
}
