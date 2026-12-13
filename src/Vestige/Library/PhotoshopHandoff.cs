using System.IO;

namespace Vestige.Library;

internal enum PhotoshopChoice { None, Jpeg, Raw }

internal sealed class PhotoshopHandoff
{
    private readonly KeptRawFiles.Source jpeg;
    private readonly KeptRawFiles.Source? raw;
    public string JpegPath => jpeg.Photo.FullPath;
    public string? RawPath => raw?.Photo.FullPath;
    public string RawUnavailable { get; }

    private PhotoshopHandoff(KeptRawFiles.Source jpeg, KeptRawFiles.Source? raw, string reason)
        => (this.jpeg, this.raw, RawUnavailable) = (jpeg, raw, reason);

    public static PhotoFile? Select(PhotoFile? current, IEnumerable<PhotoFile> checks,
        PhotoFile? preview = null, PhotoFile? right = null, bool? rightActive = null)
    {
        PhotoFile? image;
        if (right != null)
            image = rightActive switch { true => right, false => preview, null => null };
        else if (preview != null)
            image = preview;
        else
            image = checks.Take(2).ToArray() switch { [] => current, [var only] => only, _ => null };
        return image != null && RawFileAssociations.IsJpeg(Path.GetExtension(image.FullPath)) ? image : null;
    }

    public static PhotoshopHandoff Prepare(PhotoFile photo)
    {
        string path = photo.FullPath;
        if (!Path.IsPathFullyQualified(path) || !RawFileAssociations.IsJpeg(Path.GetExtension(path)))
            throw new ArgumentException("请选择一张 JPG 或 JPEG。", nameof(photo));
        string directory = Path.GetDirectoryName(path)!;
        using var files = new KeptRawFiles();
        files.PinDirectory(directory);
        var jpg = KeptRawFiles.Snapshot(directory, path);
        if (jpg.Photo.Length != photo.Length || jpg.Photo.ModifiedTicks != photo.ModifiedTicks)
            throw new IOException("当前 JPG 已变化，请重新扫描后再试。");
        try
        {
            var match = RawFileAssociations.Find(photo);
            if (match.MatchedRawPath is { } rawPath)
                return new(jpg, KeptRawFiles.Snapshot(directory, rawPath), "");
            return new(jpg, null, match.IsAmbiguous ? "同名 JPG 与 RAW 匹配不唯一，请整理后再试。" : "同目录未找到同名 RAW。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(jpg, null, "无法核对 RAW，请检查目录与文件权限后重试。");
        }
    }

    public void WithVerifiedPhoto(PhotoshopChoice choice, Action<string> open)
    {
        string directory = Path.GetDirectoryName(JpegPath)!;
        using var files = new KeptRawFiles();
        files.PinDirectory(directory);
        using var current = KeptRawFiles.OpenVerified(directory, jpeg);
        if (choice == PhotoshopChoice.Jpeg)
        {
            open(JpegPath);
            return;
        }
        if (choice != PhotoshopChoice.Raw || raw == null)
            throw new InvalidOperationException("请明确选择当前 JPG 或唯一匹配的 RAW。");
        using var original = KeptRawFiles.OpenVerified(directory, raw);
        if (RawFileAssociations.Find(jpeg.Photo).MatchedRawPath != raw.Photo.FullPath)
            throw new IOException("RAW 匹配已变化，请关闭窗口后重新核对。");
        open(raw.Photo.FullPath);
    }
}
