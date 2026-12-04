using System.IO;

namespace Vestige.Library;

internal sealed record PhotoFile(string RelativePath, string FullPath, long Length, long ModifiedTicks)
{
    public string Name => Path.GetFileName(RelativePath);
}

internal static class FolderCatalog
{
    public static PhotoFile[] Read(string folder, CancellationToken cancellationToken)
    {
        var root = new DirectoryInfo(folder);
        if (!root.Exists)
            throw new DirectoryNotFoundException(folder);

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        var photos = new List<PhotoFile>();
        foreach (FileInfo file in root.EnumerateFiles("*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!file.Extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
                !file.Extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                photos.Add(new PhotoFile(Path.GetRelativePath(folder, file.FullName),
                    file.FullName, file.Length, file.LastWriteTimeUtc.Ticks));
            }
            catch (FileNotFoundException)
            {
                // A file can disappear between enumeration and reading its attributes.
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return photos.OrderBy(photo => photo.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(photo => photo.RelativePath, StringComparer.Ordinal).ToArray();
    }
}
