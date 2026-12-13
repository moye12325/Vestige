using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vestige.Imaging;

internal static class DevelopRecipe
{
    private const int MaxBytes = 16 * 1024;

    // Keep the on-disk fields explicit so future DevelopSettings properties stay private by default.
    private sealed record RecipeV1(int Schema, int Exposure, int Contrast, int Highlights, int Shadows,
        int Temperature, int Tint, int Saturation);

    private static readonly JsonSerializerOptions Options = new()
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };

    public static void SaveNew(string path, DevelopSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        var recipe = new RecipeV1(1, settings.Exposure, settings.Contrast, settings.Highlights, settings.Shadows,
            settings.Temperature, settings.Tint, settings.Saturation);
        FrameMark.WriteNew(RecipePath(path), JsonSerializer.SerializeToUtf8Bytes(recipe, Options));
    }

    public static DevelopSettings Read(string path)
    {
        using var input = File.OpenRead(RecipePath(path));
        if (input.Length is 0 or > MaxBytes)
            throw new InvalidDataException("调色配方不能为空或超过 16 KiB。");

        try
        {
            var recipe = JsonSerializer.Deserialize<RecipeV1>(input, Options)
                ?? throw new InvalidDataException("调色配方内容为空。");
            if (recipe.Schema != 1) throw new InvalidDataException("不支持此调色配方版本。");
            var settings = new DevelopSettings(recipe.Exposure, recipe.Contrast, recipe.Highlights, recipe.Shadows,
                recipe.Temperature, recipe.Tint, recipe.Saturation);
            settings.Validate();
            return settings;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("调色配方格式无效。", ex);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidDataException("调色参数超出允许范围。", ex);
        }
    }

    private static string RecipePath(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".vestige-edit", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(path).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("请使用 .vestige-edit 调色配方文件。");
        return Path.GetFullPath(path);
    }
}
