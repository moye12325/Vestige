using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

// Invoked only by distribution smoke checks; normal review never enters this path.
internal static class PackageVerification
{
    public static async Task<int> RunAsync(string fixturePath, string reportPath)
    {
        var report = new Dictionary<string, object?> { ["success"] = false };
        int exitCode = 1;
        try
        {
            string directory = Path.GetFullPath(AppContext.BaseDirectory);
            string[] dependencies = ["coreclr.dll", "e_sqlite3.dll", "HurlbertVisionLab.LibRawWrapperCore.dll",
                "Ijwhost.dll", "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll"];
            foreach (string name in dependencies)
                if (!File.Exists(Path.Combine(directory, name)))
                    throw new FileNotFoundException($"Missing packaged dependency: {name}");

            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE smoke (value TEXT); INSERT INTO smoke VALUES ('Vestige'); SELECT value FROM smoke;";
            if (!Equals(command.ExecuteScalar(), "Vestige")) throw new InvalidOperationException("Packaged SQLite read/write failed.");
            report["sqlite"] = "read/write passed";

            var info = new FileInfo(Path.GetFullPath(fixturePath));
            var file = new PhotoFile(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
            var decoder = new ImageThumbnails();
            var thumbnail = await decoder.LoadAsync(file, 32, 32, CancellationToken.None, includeRaw: true);
            var preview = await decoder.LoadPreviewAsync(file, 64, 64, false, CancellationToken.None, includeRaw: true);
            var full = await decoder.LoadPreviewAsync(file, 64, 64, true, CancellationToken.None, includeRaw: true);
            if (thumbnail is not { PixelWidth: > 0, PixelHeight: > 0 } ||
                preview?.Image is not { PixelWidth: > 0, PixelHeight: > 0 } ||
                full?.Image is not { PixelWidth: > 0, PixelHeight: > 0 } ||
                full.Image.PixelWidth <= preview.Image.PixelWidth)
                throw new InvalidOperationException("Packaged RAW thumbnail/preview/full-resolution decoding failed.");
            report["raw"] = new { thumbnail = new[] { thumbnail.PixelWidth, thumbnail.PixelHeight },
                preview = new[] { preview.Image.PixelWidth, preview.Image.PixelHeight },
                full = new[] { full.Image.PixelWidth, full.Image.PixelHeight } };

            using var process = Process.GetCurrentProcess();
            var modules = process.Modules.Cast<ProcessModule>().ToList();
            var paths = new Dictionary<string, string>();
            foreach (string name in dependencies)
            {
                var module = modules.FirstOrDefault(m => string.Equals(m.ModuleName, name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Packaged dependency was not loaded: {name}");
                string path = Path.GetFullPath(module.FileName);
                if (!string.Equals(path, Path.Combine(directory, name), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Dependency loaded outside package: {name} ({path})");
                paths[name] = path;
            }
            if (!string.Equals(Path.GetDirectoryName(typeof(object).Assembly.Location), Path.TrimEndingDirectorySeparator(directory), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The application is using a globally installed .NET runtime.");
            report["loadedModules"] = paths;
            report["dotnet"] = typeof(object).Assembly.Location;
            report["success"] = true;
            exitCode = 0;
        }
        catch (Exception error) { report["error"] = error.ToString(); }
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return exitCode;
    }
}
