using System.IO;

namespace Vestige.Library;

internal static class PhotoSelection
{
    public static PhotoFile? Single(PhotoFile? current, IEnumerable<PhotoFile> checks,
        PhotoFile? preview = null, PhotoFile? right = null, bool? rightActive = null)
    {
        if (right != null) return rightActive switch { true => right, false => preview, null => null };
        return preview ?? (checks.Take(2).ToArray() switch { [] => current, [var only] => only, _ => null });
    }

    public static bool CanDevelop(PhotoFile? photo) => photo != null &&
        (RawFileAssociations.IsJpeg(Path.GetExtension(photo.FullPath)) || RawFormats.Supports(Path.GetExtension(photo.FullPath)));
}
