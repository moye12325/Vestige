namespace Vestige.Imaging;

// Null means automatic. Never copy one photograph's EXIF into a preset or the next image.
internal sealed record FrameOverrides(string? Camera = null, string? Lens = null, string? Brand = null,
    string? Parameters = null, string? Date = null);

internal sealed record FrameMetadata(string Camera, string Model, string Lens, string Brand, string Parameters, string Date,
    IReadOnlyList<string> Examples)
{
    internal static bool IsCameraField(FrameSlotContent field) => field is FrameSlotContent.Camera or
        FrameSlotContent.CameraAndLens or FrameSlotContent.CameraAndParameters or FrameSlotContent.Lens or
        FrameSlotContent.Parameters or FrameSlotContent.Badge or FrameSlotContent.BadgeAndParameters or FrameSlotContent.CaptureDate;

    internal static FrameMetadata Resolve(FramePhoto photo, FrameStyle style)
    {
        var examples = new List<string>();
        var edits = style.Overrides ?? new();
        string Pick(string? edited, string original, string sample, string label)
        {
            if (edited != null) return edited.Trim();
            if (original.Length > 0 || style.BottomBorder == null) return original;
            examples.Add(label);
            return sample;
        }
        string knownBrand = BrandLogos.Resolve(photo.Make, photo.Camera) ?? photo.Make;
        string brand = Pick(edits.Brand, knownBrand, "VESTIGE", "品牌");
        string model = photo.CameraLabel(false);
        if (model.Length == 0 && photo.Camera.Length > 0) model = photo.Camera;
        model = Pick(edits.Camera, model, "Model 01", "机身");
        string camera = model;
        bool showBrand = knownBrand.Length > 0 || edits.Brand != null || photo.Camera.Length == 0 && edits.Camera == null;
        if (style.ShowMake && showBrand && brand.Length > 0 && !camera.StartsWith(brand, StringComparison.OrdinalIgnoreCase))
            camera = (brand + "  " + camera).Trim();
        string lens = Pick(edits.Lens, photo.Lens, "50 mm F1.8", "镜头");
        string date = Pick(edits.Date, photo.CaptureDate, "2025.01.18", "拍摄日期");
        string parameters = edits.Parameters ?? photo.FormatParameters(style with { ShowParameters = true }, "  ");
        if (edits.Parameters == null && photo.Parameters.Length == 0 && style.BottomBorder != null)
        {
            var sample = photo with { FocalLength = "50 mm", Aperture = "f/1.8", Shutter = "1/500 s", Iso = "ISO 100" };
            parameters = sample.FormatParameters(style with { ShowParameters = true }, "  ");
            if (parameters.Length > 0) examples.Add("拍摄参数");
        }
        return new(camera, model, lens, brand, parameters, date, examples);
    }

    internal string[] VisibleExamples(FrameStyle style)
    {
        if (!style.ShowMetadata) return [];
        var positions = style.VisiblePositions();
        bool Has(params FrameSlotContent[] fields) => fields.Any(positions.Contains);
        bool camera = Has(FrameSlotContent.Camera, FrameSlotContent.CameraAndLens, FrameSlotContent.CameraAndParameters);
        return Examples.Where(label => label switch
        {
            "品牌" => camera && style.ShowMake && Camera.StartsWith(Brand, StringComparison.OrdinalIgnoreCase)
                || !style.HasCustomBadge && style.Badge == FrameBadge.Brand && Has(FrameSlotContent.Badge, FrameSlotContent.BadgeAndParameters),
            "机身" => camera,
            "镜头" => Has(FrameSlotContent.Lens, FrameSlotContent.CameraAndLens),
            "拍摄日期" => Has(FrameSlotContent.CaptureDate) || style.Title.Length > 0 && Has(FrameSlotContent.TitleAndYear),
            "拍摄参数" => Has(FrameSlotContent.Parameters, FrameSlotContent.CameraAndParameters, FrameSlotContent.BadgeAndParameters),
            _ => false
        }).ToArray();
    }

    internal string TitleWithYear(FrameStyle style)
    {
        if (!style.ShowMetadata || Date.Length < 4 || !int.TryParse(Date[..4], out _) || style.Title.Length == 0)
            return style.Title;
        return $"{style.Title}   ·   {Date[..4]}";
    }
}
