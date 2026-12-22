namespace Vestige.Library;

// File recognition for binding; this is not a RAW decoder capability list.
internal static class RawFormats
{
    // TIFF stays in the review-image registry: some cameras use .TIF for RAW, but
    // the extension is indistinguishable from ordinary TIFF and must not auto-bind.
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".arw", ".sr2", ".srf", ".crw", ".cr2", ".cr3", ".nef", ".nrw",
        ".raf", ".orf", ".ori", ".rw2", ".raw", ".pef", ".dng", ".rwl", ".3fr",
        ".fff", ".iiq", ".srw", ".x3f", ".mrw", ".erf", ".mef", ".mfw", ".mos",
        ".kdc", ".dcr", ".gpr"
    };

    public static string FileFilter { get; } = string.Join(";", Extensions.Order().Select(ext => "*" + ext));

    public static bool Supports(string extension) => Extensions.Contains(extension);
}
