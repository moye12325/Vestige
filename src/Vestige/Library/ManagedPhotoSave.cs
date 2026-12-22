using System.IO;
using Vestige.Imaging;

namespace Vestige.Library;

internal sealed record ManagedSaveResult(string Path, string? Warning);

internal sealed class ManagedPhotoSave
{
    private readonly ProcessedLibrary library;
    private readonly Action<string, string, string, ProcessedKind> register;

    internal ManagedPhotoSave(ProcessedLibrary library, Action<string, string, string, ProcessedKind>? register = null)
    {
        this.library = library;
        this.register = register ?? ((source, input, output, kind) => library.Register(source, input, output, kind));
    }

    internal string PlanTarget(string root, string sourcePath, ProcessedKind kind, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        string catalogSource = library.ResolveSource(sourcePath);
        string outputName = ProcessedLibrary.OutputName(sourcePath, kind, name);
        string candidate = ProcessedLibrary.Destination(root, catalogSource, kind, outputName, Path.GetExtension(outputName));
        return PhotoExport.AvailablePath(Path.GetDirectoryName(candidate)!, Path.GetFileName(candidate));
    }

    internal async Task<ManagedSaveResult> SaveAsync(string root, string sourcePath, ProcessedKind kind, string name,
        Func<string, CancellationToken, Task<string>> write, CancellationToken token, string? preferredPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(write);
        token.ThrowIfCancellationRequested();
        string catalogSource = library.ResolveSource(sourcePath);
        string target = preferredPath == null
            ? await Task.Run(() => PlanTarget(root, sourcePath, kind, name), token)
            : Path.GetFullPath(preferredPath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string saved = await write(target, token);
        string? warning = null;
        try { register(catalogSource, sourcePath, saved, kind); }
        catch (Exception error) { warning = $"文件已保存，但成片索引未能更新：{error.Message}"; }
        return new(saved, warning);
    }
}
