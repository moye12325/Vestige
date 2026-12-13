using System.IO;

namespace Vestige.Library;

// A file-operation candidate, not a review item or a shared review decision.
internal sealed record RawFileAssociation(PhotoFile ReviewImage, string[] ReviewImageCandidates, string[] RawCandidates)
{
    private bool HasUniqueReviewImage => ReviewImageCandidates.Length == 1 &&
        string.Equals(ReviewImageCandidates[0], Path.GetFullPath(ReviewImage.FullPath), StringComparison.OrdinalIgnoreCase);

    public bool IsAmbiguous => RawCandidates.Length > 0 && (RawCandidates.Length != 1 || !HasUniqueReviewImage);
    public string? MatchedRawPath => RawCandidates.Length == 1 && HasUniqueReviewImage ? RawCandidates[0] : null;
}

internal static class RawFileAssociations
{
    // Call explicitly when preparing file operations. Review scanning, marking and decoding do not call this.
    // Recheck candidates before execution; this metadata snapshot does not authorize deleting or copying files.
    public static RawFileAssociation Find(PhotoFile image)
    {
        if (!IsJpeg(Path.GetExtension(image.FullPath)))
            return new(image, [], []);

        var directory = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(image.FullPath))!);
        string stem = Path.GetFileNameWithoutExtension(image.FullPath);
        var reviewImages = new List<string>();
        var rawFiles = new List<string>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        foreach (var file in directory.EnumerateFiles("*", options))
        {
            if (!string.Equals(Path.GetFileNameWithoutExtension(file.Name), stem, StringComparison.OrdinalIgnoreCase))
                continue;
            if (IsJpeg(file.Extension))
                reviewImages.Add(file.FullName);
            else if (RawFormats.Supports(file.Extension))
                rawFiles.Add(file.FullName);
        }
        return new(image, Sort(reviewImages), Sort(rawFiles));
    }

    internal static bool IsJpeg(string extension) => extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);

    private static string[] Sort(List<string> paths) => paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
        .ThenBy(path => path, StringComparer.Ordinal).ToArray();
}
