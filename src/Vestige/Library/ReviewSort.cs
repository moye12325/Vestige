using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace Vestige.Library;

internal enum ReviewOrder { Path, Earliest, Latest }

internal static class ReviewSort
{
    internal static PhotoFile[] Apply(PhotoFile[] files, ReviewOrder order, CancellationToken token,
        Func<PhotoFile, string?>? read = null)
    {
        read ??= ReadCameraTime;
        var keyed = files.Select(file =>
        {
            token.ThrowIfCancellationRequested();
            string? time = order != ReviewOrder.Path && RawFileAssociations.IsJpeg(Path.GetExtension(file.FullPath))
                ? read(file) : null;
            return (file, time);
        }).OrderBy(item => item.time is null);
        var sorted = order == ReviewOrder.Latest
            ? keyed.ThenByDescending(item => item.time, StringComparer.Ordinal)
            : keyed.ThenBy(item => item.time, StringComparer.Ordinal);
        var result = sorted.ThenBy(item => item.file.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.file.RelativePath, StringComparer.Ordinal).Select(item => item.file).ToArray();
        token.ThrowIfCancellationRequested();
        return result;
    }

    private static string? ReadCameraTime(PhotoFile file)
    {
        try
        {
            using var stream = File.Open(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var decoder = new JpegBitmapDecoder(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnDemand);
            if (decoder.Frames[0].Metadata is not BitmapMetadata metadata) return null;
            string? stamp = Tag(metadata, 36867); // DateTimeOriginal, deliberately no offset or date fallback.
            if (!DateTime.TryParseExact(stamp, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _)) return null;

            // Fixed-width camera time sorts ordinally. Preserve subsecond precision and equate .12 with .120.
            string? fraction = Tag(metadata, 37521); // SubSecTimeOriginal
            return fraction is { Length: > 0 } && fraction.All(char.IsAsciiDigit)
                ? stamp + fraction.TrimEnd('0') : stamp;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
            or NotSupportedException or ArgumentException or InvalidOperationException or COMException)
        {
            return null;
        }
    }

    private static string? Tag(BitmapMetadata metadata, int id)
    {
        try { return (metadata.GetQuery($"/app1/ifd/exif/{{ushort={id}}}") as string)?.Trim('\0', ' '); }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or COMException) { return null; }
    }
}
