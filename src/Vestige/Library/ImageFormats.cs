namespace Vestige.Library;

internal static class ImageFormats
{
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff"];

    private static readonly string Patterns = string.Join(";", Extensions.Select(ext => "*" + ext).Append(RawFormats.FileFilter));
    public static string FileDialogFilter => Ui.Format($"支持的图片|{Patterns}");

    public static bool Supports(string extension) =>
        Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
}
