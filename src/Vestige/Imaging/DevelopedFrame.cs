using System.IO;
using System.Windows.Media.Imaging;
using Vestige.Library;

namespace Vestige.Imaging;

// Only the current edit, never a saved copy, the live history or the scaled preview.
internal sealed record DevelopedFrame(PhotoFile File, DevelopSettings Settings, int Width, int Height,
    RawDevelopDecoder? Raw, string SourceDigest)
{
    internal Task<ManagedSaveResult> SaveAsync(string root, string name, FrameStyle style,
        ProcessedLibrary library, CancellationToken token) => Task.Run(async () =>
    {
        Settings.Validate();
        string source = library.ResolveSource(File.FullPath);
        string path = ManagedPhotoSave.PlanTarget(root, File.FullPath, ProcessedKind.Frame, name, library);
        using var pins = new KeptRawFiles();
        pins.PinDirectory(Path.GetDirectoryName(path)!);
        library.EnsureUnregistered(path);
        string? warning = null;

        // Called before the encoder's exclusive handle closes. Never adopt an existing file
        // or roll back a published file if another writer claimed its catalog entry.
        void Register(string output)
        {
            try { library.Register(source, File.FullPath, output, ProcessedKind.Frame, requireNew: true); }
            catch (Exception error) { warning = Ui.Format($"文件已保存，但成片索引未能更新：{error.Message}"); }
        }

        BitmapSource Print(FramePhoto photo)
        {
            if ((photo.Width, photo.Height) != (Width, Height))
                throw new InvalidDataException(Ui.Text("源照片内容与预览不一致，请重新选择照片。"));
            // Match the lossless two-step path even when the final print is JPEG.
            var image = DevelopRenderer.Render(photo.Image, Settings, token, preserveDepth: Raw != null);
            var edited = photo with { Image = image, Width = image.PixelWidth, Height = image.PixelHeight };
            return FrameRenderer.RenderPrint(edited, style, out _, preserveDepth: PhotoExport.IsPng(path), token: token);
        }

        if (Raw == null)
            await PhotoExport.SaveAsync(File, path, Print, token, SourceDigest, Register);
        else
        {
            PhotoExport.ValidateTarget(path);
            await Raw.WithFullFrameAsync((file, frame) =>
            {
                if (file.FullPath != File.FullPath || Raw.SourceDigest != SourceDigest)
                    throw new IOException(Ui.Text("源照片内容与预览不一致，请重新选择照片。"));
                return PhotoExport.Write(file, Print(FramePhoto.FromRaw(frame)), path, token, frame.Capture, Register);
            }, token);
        }
        return new ManagedSaveResult(path, warning);
    }, token);
}
