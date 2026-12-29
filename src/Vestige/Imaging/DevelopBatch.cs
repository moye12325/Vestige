using System.IO;
using Vestige.Library;

namespace Vestige.Imaging;

[Flags]
internal enum SyncGroup
{
    Tones = 1, Balance = 2, Color = 4, Curves = 8, Detail = 16, Effects = 32, Lens = 64, Presence = 128
}

// One target per operation. Only the caller's explicit selection is read, never associated files.
internal sealed class DevelopBatch(DevelopArchive archive)
{
    private static DevelopSettings Merge(DevelopSettings target, DevelopSettings source, SyncGroup groups)
    {
        bool Has(SyncGroup group) => groups.HasFlag(group);
        var finish = target.Finish;
        var from = source.Finish;
        if (Has(SyncGroup.Tones)) target = target with { Exposure = source.Exposure, Contrast = source.Contrast,
            Highlights = source.Highlights, Shadows = source.Shadows, Blacks = source.Blacks, Whites = source.Whites };
        if (Has(SyncGroup.Balance)) target = target with { Temperature = source.Temperature, Tint = source.Tint };
        if (Has(SyncGroup.Color))
        {
            target = target with { Saturation = source.Saturation, Vibrance = source.Vibrance,
                Monochrome = source.Monochrome, Mixer = source.Mixer };
            finish = finish with { Grade = from.Grade };
        }
        if (Has(SyncGroup.Curves))
        {
            target = target with { Curve = source.Curve };
            finish = finish with { Points = from.Points };
        }
        if (Has(SyncGroup.Detail)) finish = finish with { Sharpen = from.Sharpen, Denoise = from.Denoise };
        if (Has(SyncGroup.Effects)) finish = finish with { Vignette = from.Vignette, Grain = from.Grain };
        if (Has(SyncGroup.Lens)) finish = finish with { Lens = from.Lens };
        if (Has(SyncGroup.Presence)) finish = finish with { Presence = from.Presence };
        return target with { Finish = finish };
    }

    private static async Task<(string Digest, RawDevelopDecoder? Raw)> IdentifyAsync(PhotoFile file, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!PhotoSelection.CanDevelop(file)) throw new InvalidDataException(Ui.Text("调色仅支持 JPEG 和可解码的 RAW。"));
        if (RawFormats.Supports(Path.GetExtension(file.FullPath)))
        {
            var raw = await RawDevelopDecoder.SelectAsync(file, token);
            return (raw.SourceDigest, raw);
        }
        return (FramePhoto.Load(file, 64).SourceDigest!, null);
    }

    public Task SyncAsync(PhotoFile file, DevelopSettings source, SyncGroup groups, CancellationToken token,
        string? expectedKey = null) => Task.Run(async () =>
    {
        var (digest, _) = await IdentifyAsync(file, token);
        string key = DevelopArchive.Key(file.FullPath, digest);
        if (expectedKey != null && key != expectedKey) throw new IOException(Ui.Text("照片内容已改变，请重新打开。"));
        var entry = archive.Load(key, file.FullPath, digest);
        var session = new DevelopSession();
        if (entry != null) session.Restore(entry.State);
        var edit = Merge(session.Current, source, groups);
        token.ThrowIfCancellationRequested();
        if (edit == session.Current) return;
        session.Set(edit);
        FramePhoto.Verify(file);
        archive.Save(key, entry?.Revision ?? 0, session.Capture(entry?.State.Snapshots ?? []), file.FullPath, digest);
    }, token);

    public async Task<string> ExportAsync(PhotoFile file, string directory, CancellationToken token,
        string? expectedKey = null, bool jpeg = false, bool managed = false, Action<string>? warning = null,
        Action<string>? progress = null, string? preferredOutputPath = null, ProcessedLibrary? library = null,
        Action<string, DevelopSettings>? published = null, DevelopSettings? frozenSettings = null)
    {
        var (digest, raw) = await IdentifyAsync(file, token);
        string key = DevelopArchive.Key(file.FullPath, digest);
        if (expectedKey != null && key != expectedKey) throw new IOException(Ui.Text("照片内容已改变，请重新打开。"));
        var edit = frozenSettings ?? archive.Load(key, file.FullPath, digest)?.State.Current ?? new DevelopSettings();
        async Task<string> Write(string path, CancellationToken cancellation)
        {
            PhotoExport.ValidateTarget(path);
            if (raw == null) return await DevelopExport.SaveAsync(file, edit, path, cancellation, digest);
            return await raw.WithFullFrameAsync((photo, frame) =>
                PhotoExport.Write(photo, DevelopRenderer.Render(frame.Image, edit, cancellation, preserveDepth: !jpeg), path, cancellation, frame.Capture),
                cancellation, progress);
        }
        if (!managed)
        {
            string path = Path.Combine(directory, DevelopExport.Name(file, jpeg));
            var output = await Write(path, token);
            published?.Invoke(output, edit);
            return output;
        }
        var result = await new ManagedPhotoSave(library ?? ProcessedLibrary.Local).SaveAsync(directory, file.FullPath, ProcessedKind.Develop,
            DevelopExport.Name(file, jpeg), Write, token, preferredOutputPath);
        if (result.Warning is { } message) warning?.Invoke(message);
        published?.Invoke(result.Path, edit);
        return result.Path;
    }
}
