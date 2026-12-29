using System.IO;

namespace Vestige.Library;

internal sealed class PhotoshopSettings(string directory)
{
    private readonly string path = Path.Combine(directory, "photoshop.path");

    public PhotoshopSettings() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vestige")) { }

    public string? Read()
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 131072 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            var value = File.ReadAllText(path);
            return PhotoshopLauncher.IsProgramPath(value) ? value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public void Save(string program)
    {
        using var dataLock = VestigeDataLock.Acquire(directory);
        if (!PhotoshopLauncher.IsProgramPath(program)) throw new ArgumentException(Ui.Text("请选择本机 Photoshop.exe。"));
        Directory.CreateDirectory(directory);
        string staging = Path.Combine(directory, $"photoshop-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(staging, program);
            File.Move(staging, path, overwrite: true);
        }
        finally { File.Delete(staging); }
    }
}
