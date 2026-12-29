namespace Vestige.Library;

internal static class ImageFormats
{
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff"];

    public static string FileDialogFilter { get; } =
        Ui.Format($"支持的图片|{string.Join(";", Extensions.Select(extension => "*" + extension))}");

    public static bool Supports(string extension) =>
        Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
}
