using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace Vestige.Imaging;

internal static class DevelopRecipe
{
    private const int LegacyLimit = 16 * 1024, MaxBytes = 2 * 1024 * 1024;

    // Keep the on-disk fields explicit so future DevelopSettings properties stay private by default.
    private sealed record Composition(int QuarterTurns, double Left, double Top, double Right, double Bottom);
    private sealed record Recipe(int Schema, int Exposure, int Contrast, int Highlights, int Shadows,
        int Temperature, int Tint, int Saturation, int Blacks = 0, int Whites = 0, Composition? Crop = null, Layer[]? Layers = null,
        DevelopFinish? Finish = null)
        : Color(Exposure, Contrast, Highlights, Shadows, Temperature, Tint, Saturation, Blacks, Whites);

    // Schema 5 uses a complete color block both globally and on every layer.
    // In older schemas these four fields must be absent, including explicit nulls.
    private record Color(int Exposure, int Contrast, int Highlights, int Shadows,
        int Temperature, int Tint, int Saturation, int Blacks = 0, int Whites = 0)
    {
        public int? Vibrance { get; set => field = value ?? throw new JsonException(); }
        public DevelopCurve? Curve { get; set => field = value ?? throw new JsonException(); }
        public DevelopMixer? Mixer { get; set => field = value ?? throw new JsonException(); }
        public bool? Monochrome { get; set => field = value ?? throw new JsonException(); }

        public void StoreTools(DevelopSettings settings) =>
            (Vibrance, Curve, Mixer, Monochrome) = (settings.Vibrance, settings.Curve, settings.Mixer, settings.Monochrome);

        public DevelopSettings RestoreColor(int schema)
        {
            var settings = new DevelopSettings(Exposure, Contrast, Highlights, Shadows, Temperature, Tint, Saturation, Blacks, Whites);
            if (schema < 5 && Vibrance == null && Curve == null && Mixer == null && Monochrome == null) return settings;
            if (schema < 5 || Vibrance == null || Curve == null || Mixer == null || Monochrome == null)
                throw new InvalidDataException(Ui.Text("调色配方版本与色彩参数不匹配。"));
            return settings with { Vibrance = Vibrance.Value, Curve = Curve, Mixer = Mixer, Monochrome = Monochrome.Value };
        }
    }

    private sealed record Layer(Shape Mask, Color Color, double Opacity, bool Visible, bool Inverted);
    private readonly record struct XY([property: JsonRequired] double X, [property: JsonRequired] double Y)
    {
        public static XY From(Point point) => new(point.X, point.Y);
        public Point ToPoint() => new(X, Y);
    }

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "Kind")]
    [JsonDerivedType(typeof(Linear), "Linear")]
    [JsonDerivedType(typeof(Radial), "Radial")]
    [JsonDerivedType(typeof(Brush), "Brush")]
    private abstract record Shape;
    private sealed record Linear(XY Start, XY End, double Feather) : Shape;
    private sealed record Radial(XY Center, double RadiusX, double RadiusY, double Feather, double AngleDegrees) : Shape;
    private sealed record Brush(XY[][] Strokes, double Radius, double Feather) : Shape;

    private static Layer Store(DevelopLocalLayer layer, bool includeTools)
    {
        var s = layer.Settings;
        Shape shape = layer.Mask switch
        {
            DevelopLinearMask m => new Linear(XY.From(m.Start), XY.From(m.End), m.Feather),
            DevelopRadialMask m => new Radial(XY.From(m.Center), m.RadiusX, m.RadiusY, m.Feather, m.AngleDegrees),
            DevelopBrushMask m => new Brush(m.Strokes.Select(path => path.Select(XY.From).ToArray()).ToArray(), m.Radius, m.Feather),
            _ => throw new InvalidDataException(Ui.Text("不支持的蒙版类型。"))
        };
        var color = new Color(s.Exposure, s.Contrast, s.Highlights, s.Shadows, s.Temperature, s.Tint, s.Saturation, s.Blacks, s.Whites);
        if (includeTools) color.StoreTools(s);
        return new(shape, color, layer.Opacity, layer.Visible, layer.Inverted);
    }

    private static DevelopLocalLayer Restore(Layer layer, int schema)
    {
        if (layer?.Color is not { } c) throw new InvalidDataException(Ui.Text("缺少局部调色参数。"));
        DevelopMask mask = layer.Mask switch
        {
            Linear m => new DevelopLinearMask(m.Start.ToPoint(), m.End.ToPoint(), m.Feather),
            Radial m => new DevelopRadialMask(m.Center.ToPoint(), m.RadiusX, m.RadiusY, m.Feather, m.AngleDegrees),
            Brush m when m.Strokes is { Length: > 0 and <= DevelopLayers.MaxPoints } &&
                m.Strokes.All(path => path is { Length: > 0 }) && m.Strokes.Sum(path => path.Length) <= DevelopLayers.MaxPoints
                => DevelopBrushMask.FromStrokes(m.Strokes.Select(path => path.Select(p => p.ToPoint())), m.Radius, m.Feather),
            _ => throw new InvalidDataException(Ui.Text("蒙版参数无效。"))
        };
        return new(mask, c.RestoreColor(schema), layer.Opacity, layer.Visible, layer.Inverted);
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        RespectRequiredConstructorParameters = true,
        AllowOutOfOrderMetadataProperties = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private static readonly JsonSerializerOptions Compact = new(Options) { WriteIndented = false };

    public static void SaveNew(string path, DevelopSettings settings) =>
        FrameMark.WriteNew(RecipePath(path), Encode(settings));

    internal static byte[] Encode(DevelopSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        var crop = settings.Crop;
        Composition? composition = crop == new DevelopCrop() ? null :
            new(crop.QuarterTurns, crop.Left, crop.Top, crop.Right, crop.Bottom);
        var finish = settings.Finish == DevelopFinish.Neutral ? null : settings.Finish;
        bool includeTools = finish != null || settings.HasColorTools || settings.Layers.Any(l => l.Settings.HasColorTools);
        var layers = settings.Layers.Count == 0 ? null : settings.Layers.Select(l => Store(l, includeTools)).ToArray();
        int version = finish switch
        {
            { Lens: not null } => 10,
            { Points: not null } => 9,
            { Presence: not null } => 8,
            { Grade: not null } => 7,
            not null => 6,
            _ => includeTools ? 5 : 4
        };
        var recipe = new Recipe(version, settings.Exposure, settings.Contrast,
            settings.Highlights, settings.Shadows, settings.Temperature, settings.Tint, settings.Saturation,
            settings.Blacks, settings.Whites, composition, layers, finish);
        if (includeTools) recipe.StoreTools(settings);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(recipe, layers == null ? Options : Compact);
        if (bytes.Length > MaxBytes) throw new InvalidDataException(Ui.Text("调色配方超过 2 MiB。"));
        return bytes;
    }

    public static DevelopSettings Read(string path)
    {
        using var input = File.OpenRead(RecipePath(path));
        return Decode(input);
    }

    internal static DevelopSettings Decode(Stream input)
    {
        if (input.Length is 0 or > MaxBytes)
            throw new InvalidDataException(Ui.Text("调色配方不能为空或超过 2 MiB。"));

        try
        {
            using var document = JsonDocument.Parse(input);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException(Ui.Text("调色配方格式无效。"));
            var recipe = document.Deserialize<Recipe>(Options)
                ?? throw new InvalidDataException(Ui.Text("调色配方内容为空。"));
            bool hasCrop = root.TryGetProperty("Crop", out _), hasLayers = root.TryGetProperty("Layers", out _);
            bool InvalidFeature(int introduced, string name, object? value)
            {
                bool included = recipe.Finish != null && root.GetProperty("Finish").TryGetProperty(name, out _);
                return recipe.Schema == introduced && value == null || included && (recipe.Schema < introduced || value == null);
            }
            if (recipe.Schema is < 1 or > 10 ||
                InvalidFeature(10, "Lens", recipe.Finish?.Lens) ||
                InvalidFeature(9, "Points", recipe.Finish?.Points) ||
                InvalidFeature(8, "Presence", recipe.Finish?.Presence) ||
                InvalidFeature(7, "Grade", recipe.Finish?.Grade) ||
                (recipe.Schema >= 6 ? recipe.Finish == null : root.TryGetProperty("Finish", out _)) || hasCrop != (recipe.Crop != null) ||
                recipe.Schema < 3 && (input.Length > LegacyLimit || hasLayers || hasCrop != (recipe.Schema == 2)) ||
                recipe.Schema == 3 && recipe.Layers is not { Length: > 0 and <= DevelopLayers.MaxCount } ||
                recipe.Schema >= 4 && (hasLayers != (recipe.Layers != null) || recipe.Layers is { Length: 0 or > DevelopLayers.MaxCount }))
                throw new InvalidDataException(Ui.Text("调色配方版本、大小或构图参数无效。"));
            var crop = recipe.Crop is { } c ? new DevelopCrop(c.QuarterTurns, c.Left, c.Top, c.Right, c.Bottom) : new();
            var layers = recipe.Layers == null ? DevelopLayers.Empty : new DevelopLayers(recipe.Layers.Select(l => Restore(l, recipe.Schema)));
            var settings = recipe.RestoreColor(recipe.Schema) with
            {
                Crop = crop, Layers = layers, Finish = recipe.Finish ?? DevelopFinish.Neutral
            };
            settings.Validate();
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new InvalidDataException(Ui.Text("调色配方格式无效。"), ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException(Ui.Text("调色参数超出允许范围。"), ex);
        }
    }

    private static string RecipePath(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".vestige-edit", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(path).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException(Ui.Text("请使用 .vestige-edit 调色配方文件。"));
        return Path.GetFullPath(path);
    }
}
