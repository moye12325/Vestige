using System.Collections.ObjectModel;
using System.IO;

namespace Vestige.Library;

internal enum RejectedFilePlanEntryStatus
{
    Ready,
    MissingReviewImage,
    ChangedReviewImage,
    MissingRaw,
    AmbiguousRaw
}

internal sealed class RejectedFilePlanEntry
{
    public RejectedFilePlanEntry(
        PhotoFile reviewImage,
        RejectedFilePlanEntryStatus status,
        IReadOnlyList<string> rawCandidates,
        string? matchedRawPath,
        IReadOnlyList<string> filePaths)
    {
        ReviewImage = reviewImage;
        Status = status;
        RawCandidates = new ReadOnlyCollection<string>(rawCandidates.ToArray());
        MatchedRawPath = matchedRawPath;
        FilePaths = new ReadOnlyCollection<string>(filePaths.ToArray());
    }

    public PhotoFile ReviewImage { get; }
    public RejectedFilePlanEntryStatus Status { get; }
    public IReadOnlyList<string> RawCandidates { get; }
    public string? MatchedRawPath { get; }

    // Safe candidates for a later, separately confirmed operation. Never includes an ambiguous RAW.
    public IReadOnlyList<string> FilePaths { get; }
}

internal sealed class RejectedFilePlan
{
    private RejectedFilePlan(IReadOnlyList<RejectedFilePlanEntry> entries)
    {
        Entries = new ReadOnlyCollection<RejectedFilePlanEntry>(entries.ToArray());
        ReadyEntries = new ReadOnlyCollection<RejectedFilePlanEntry>(
            entries.Where(entry => entry.Status == RejectedFilePlanEntryStatus.Ready).ToArray());
        FilePaths = new ReadOnlyCollection<string>(entries.SelectMany(entry => entry.FilePaths)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public IReadOnlyList<RejectedFilePlanEntry> Entries { get; }
    public IReadOnlyList<RejectedFilePlanEntry> ReadyEntries { get; }
    public IReadOnlyList<string> FilePaths { get; }

    // Preparation only: re-scans companions and returns a snapshot for a later confirmed operation.
    // The caller must prepare again immediately before execution to close the remaining race window.
    public static RejectedFilePlan Build(IReadOnlyList<PhotoFile> rejectedImages)
    {
        ArgumentNullException.ThrowIfNull(rejectedImages);

        var entries = new List<RejectedFilePlanEntry>();
        var seenImages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var image in rejectedImages)
        {
            if (!IsJpeg(image.FullPath))
                continue;

            var fullPath = Path.GetFullPath(image.FullPath);
            if (!seenImages.Add(fullPath))
                continue;

            entries.Add(BuildEntry(image));
        }

        return new(entries);
    }

    private static RejectedFilePlanEntry BuildEntry(PhotoFile image)
    {
        var imagePath = Path.GetFullPath(image.FullPath);
        if (!TryReadCurrentIdentity(imagePath, out var currentLength, out var currentModifiedTicks))
            return new(image, RejectedFilePlanEntryStatus.MissingReviewImage, [], null, []);

        if (currentLength != image.Length || currentModifiedTicks != image.ModifiedTicks)
            return new(image, RejectedFilePlanEntryStatus.ChangedReviewImage, [], null, []);

        var association = RawFileAssociations.Find(image);
        if (association.MatchedRawPath is { } rawPath)
        {
            if (!TryReadCurrentIdentity(rawPath, out _, out _))
                return new(image, RejectedFilePlanEntryStatus.MissingRaw, [], null, [imagePath]);

            return new(image, RejectedFilePlanEntryStatus.Ready,
                association.RawCandidates, rawPath, [imagePath, rawPath]);
        }

        if (association.IsAmbiguous)
            return new(image, RejectedFilePlanEntryStatus.AmbiguousRaw,
                association.RawCandidates, null, [imagePath]);

        return new(image, RejectedFilePlanEntryStatus.MissingRaw, [], null, [imagePath]);
    }

    private static bool TryReadCurrentIdentity(string path, out long length, out long modifiedTicks)
    {
        try
        {
            var info = new FileInfo(path);
            info.Refresh();
            if (!info.Exists)
            {
                length = 0;
                modifiedTicks = 0;
                return false;
            }

            length = info.Length;
            modifiedTicks = info.LastWriteTimeUtc.Ticks;
            return true;
        }
        catch (FileNotFoundException)
        {
            length = 0;
            modifiedTicks = 0;
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            length = 0;
            modifiedTicks = 0;
            return false;
        }
    }

    private static bool IsJpeg(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
    }
}
