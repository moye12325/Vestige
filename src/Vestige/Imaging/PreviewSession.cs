using System.IO;
using Vestige.Library;

namespace Vestige.Imaging;

// One session per open pane. The fit image is already displayed by the pane;
// the budget limits the extra full-resolution pixels kept while zoomed out.
internal sealed class PreviewSession(ImageThumbnails decoder, PhotoFile file, bool includeRaw,
    long actualBudget = 128L * 1024 * 1024)
{
    private ImagePreview? fit;
    private (int Width, int Height) fitSize;
    private ImagePreview? actual;

    public async Task<ImagePreview?> LoadAsync(int width, int height, bool actualSize, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!new ReviewMode(includeRaw).Supports(Path.GetExtension(file.FullPath))) return null;
        if (actual is not null || fit is not null)
        {
            bool unchanged = await Task.Run(Unchanged, token);
            token.ThrowIfCancellationRequested();
            if (!unchanged) actual = fit = null;
            else if (actualSize ? actual is not null : fit is not null && fitSize == (width, height))
                return actualSize ? actual : fit;
        }

        var result = await decoder.LoadPreviewAsync(file, width, height, actualSize, token, includeRaw);
        token.ThrowIfCancellationRequested();
        if (result?.Image is not { IsFrozen: true } image) return result;
        if (actualSize)
        {
            long bytes = (long)image.PixelWidth * image.PixelHeight * Math.Max(4, (image.Format.BitsPerPixel + 7) / 8);
            if (bytes <= actualBudget) actual = result;
        }
        else
        {
            fit = result;
            fitSize = (width, height);
        }
        return result;
    }

    private bool Unchanged()
    {
        try
        {
            var current = new FileInfo(file.FullPath);
            return current.Exists && current.Length == file.Length && current.LastWriteTimeUtc.Ticks == file.ModifiedTicks;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }
}
