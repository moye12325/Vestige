using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VestigeAiLab;

internal static class RecipeHandoff
{
    // DevelopRecipe.Decode requires these exact PascalCase names and all eight Schema 1 fields.
    internal sealed record Recipe(int Schema, int Exposure, int Contrast, int Highlights, int Shadows,
        int Temperature, int Tint, int Saturation);

    internal static Recipe Encode(Pick pick) => new(Schema: 1, Exposure: pick.Exposure, Contrast: 0,
        Highlights: -pick.Protect, Shadows: 0, Temperature: 0, Tint: 0, Saturation: pick.Saturation);

    public static string Run(Batch batch, Plan plan, string source, string id, string path,
        bool confirm, string? review, CancellationToken ct)
    {
        var pick = plan.Picks.SingleOrDefault(p => p.Id == id) ?? throw new LabError("selection");
        var recipe = Encode(pick);
        var target = Destination(source, path);
        var binding = Wire.Json(new { command = "recipe", source, plan, id, target, recipe });
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(binding)));
        if (confirm && review != digest) throw new LabError("review-required");

        // Check the on-disk multiplicity, not just the de-duplicated preview list.
        void Recheck()
        {
            batch.CheckCurrent(source, ct, id);
            Destination(source, target);
            ct.ThrowIfCancellationRequested();
        }
        if (!confirm) Recheck();
        else WriteNew(target,recipe,Recheck,ct);
        return Wire.Json(new { status = confirm ? "written" : "dry-run", id, plan.Snapshot, recipe,
            excluded = new[] { "smooth", "frame" }, replacesSettings = true, review = digest });
    }

    internal static void WriteNew(string target,Recipe recipe,Action recheck,CancellationToken ct)
    {
        var staging = Path.Combine(Path.GetDirectoryName(target)!, $".vestige-lab-{Guid.NewGuid():N}.tmp");
        ct.ThrowIfCancellationRequested();
        var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream) JsonSerializer.Serialize(stream, recipe);
            recheck();
            ct.ThrowIfCancellationRequested();
            File.Move(staging, target, overwrite: false);
        }
        catch
        {
            File.Delete(staging);
            throw;
        }
    }

    internal static string Destination(string source, string path)
    {
        var name = Path.GetFileName(path);
        if (!Path.GetExtension(name).Equals(".vestige-edit", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(name)) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *\.",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) throw new LabError("recipe-path");
        var target = Inputs.Local(path, true);
        if (!string.Equals(Path.GetDirectoryName(source), Path.GetDirectoryName(target), StringComparison.OrdinalIgnoreCase))
            throw new LabError("sibling-required");
        if (Path.Exists(target)) throw new LabError("exists");
        return target;
    }
}
