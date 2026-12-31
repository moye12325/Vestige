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

    // Resolve only on an explicit RAW command. Reading the directory does not decode either file.
    public static PhotoFile RawForDevelop(PhotoFile photo)
    {
        static string RawCommand() => Ui.Text("文件") + " → " + Ui.Text("选择 RAW 调色…");

        if (RawFormats.Supports(Path.GetExtension(photo.FullPath))) return photo;
        var pair = RawFileAssociations.Find(photo);
        if (pair.IsAmbiguous)
            throw new InvalidDataException(Ui.Format($"有多张同名照片或原片，无法确定配对。请用「{RawCommand()}」指定原片。"));
        if (pair.MatchedRawPath is not { } path)
            throw new FileNotFoundException(Ui.Format($"未找到同目录同名 RAW。可用「{RawCommand()}」从其他位置打开。"));
        var info = new FileInfo(path);
        var relative = Path.Combine(Path.GetDirectoryName(photo.RelativePath) ?? "", info.Name);
        return new(relative, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
    }

    public static bool CanDevelop(PhotoFile? photo) => photo != null && CanDevelopPath(photo.FullPath);

    public static bool CanDevelopPath(string path)
    {
        var extension = Path.GetExtension(path);
        return RawFileAssociations.IsJpeg(extension) || RawFormats.Supports(extension);
    }
}
