using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige.Library;

namespace SpeedProof;

internal static partial class Program
{
    const int Count = 24;
    static string stage = "input";
    static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException();
    }

    [STAThread]
    static int Main(string[] args)
    {
        Trace.Listeners.Clear();
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var dispatcher = Dispatcher.CurrentDispatcher;
        int result = 1;
        dispatcher.BeginInvoke(async () =>
        {
            try
            {
                Require(args is [] or ["synthetic"] or ["review"]);
                await Run(args.Length == 1, args is ["review"]);
                result = 0;
            }
            catch { Console.WriteLine($"FAIL {stage}"); }
            finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
        });
        try { Dispatcher.Run(); }
        catch { Console.WriteLine($"FAIL {stage}"); return 1; }
        return result;
    }

    static string DirectoryPath(string path)
    {
        Require(Path.IsPathFullyQualified(path) && path.Length > 3 && path[1] == ':');
        var dir = new DirectoryInfo(path);
        Require(dir.Parent != null && new DriveInfo(dir.Root.Name).DriveType == DriveType.Fixed);
        for (var p = dir; p != null; p = p.Parent)
            Require(p.Exists && !p.Attributes.HasFlag(FileAttributes.ReparsePoint));
        return Path.TrimEndingDirectorySeparator(dir.FullName);
    }

    static FileStream Read(string root, PhotoFile file)
    {
        string path = Path.GetFullPath(file.FullPath);
        Require(path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase));
        DirectoryPath(Path.GetDirectoryName(path)!);
        var info = new FileInfo(path);
        Require(info.Exists && (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) == 0 &&
            info.Length == file.Length && info.LastWriteTimeUtc.Ticks == file.ModifiedTicks);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    static byte[] Hash(string root, PhotoFile file)
    {
        using var input = Read(root, file);
        return SHA256.HashData(input);
    }

    static PhotoFile[] Sample(PhotoFile[] files, int count)
    {
        Require(files.Length >= count && count > 1);
        return Enumerable.Range(0, count).Select(i => files[(int)((long)i * (files.Length - 1) / (count - 1))]).ToArray();
    }

    static async Task Run(bool synthetic, bool reviewScale)
    {
        string work = DirectoryPath(Path.GetTempPath());
        Require(char.ToUpperInvariant(work[0]) != 'F' && Path.GetFileName(work).StartsWith("SpeedProof-", StringComparison.Ordinal)
            && AppContext.BaseDirectory.StartsWith(work + "\\", StringComparison.OrdinalIgnoreCase));
        string? source = Environment.GetEnvironmentVariable("SPEEDPROOF_SOURCE");
        Environment.SetEnvironmentVariable("SPEEDPROOF_SOURCE", null);
        int count = reviewScale ? ReviewCount : Count;
        string origin = synthetic ? Fixtures(work, reviewScale, count) : DirectoryPath(source ?? "");
        Require(synthetic || char.ToUpperInvariant(origin[0]) != char.ToUpperInvariant(work[0]));
        stage = "scan";
        var inventory = FolderCatalog.Read(origin, default).Where(f => RawFileAssociations.IsJpeg(Path.GetExtension(f.Name))).ToArray();
        stage = "sample";
        var selected = Sample(inventory, count);
        string library = Directory.CreateDirectory(Path.Combine(work, "copies")).FullName;
        for (int i = 0; i < count; i++)
        {
            using var input = Read(origin, selected[i]);
            using var output = File.Open(Path.Combine(library, $"{i:D4}.jpg"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
            Require(output.Length == selected[i].Length);
        }
        var files = FolderCatalog.Read(library, default);
        Require(files.Length == count && files.Select((f, i) => f.Name == $"{i:D4}.jpg" && f.Length == selected[i].Length).All(ok => ok));
        var digests = files.Select(f => Hash(library, f)).ToArray();
        Console.WriteLine($"PASS sample jpeg={inventory.Length} count={count}");
        try
        {
            if (reviewScale) await ReviewScale(files, library, work);
            else await Benchmark(files, library, work);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Collect();
            Memory("collected");
        }
        finally
        {
            string previous = stage;
            stage = "integrity";
            Require(Directory.GetFileSystemEntries(library).Length == count);
            for (int i = 0; i < count; i++)
            {
                Require(digests[i].SequenceEqual(Hash(library, files[i])));
                Require(digests[i].SequenceEqual(Hash(origin, selected[i])));
            }
            Console.WriteLine($"PASS integrity count={count}");
            stage = previous;
        }
    }

    static string Fixtures(string work, bool reviewScale, int count)
    {
        string dir = Directory.CreateDirectory(Path.Combine(work, "fixtures")).FullName;
        int w = reviewScale ? 640 : 2048, h = reviewScale ? 426 : 1360;
        byte[] pixels = new byte[w * h * 3];
        for (int n = 0; n < count; n++)
        {
            for (int i = 0; i < w * h; i++)
            {
                pixels[i * 3] = (byte)(i % w / 8 + n * 5);
                pixels[i * 3 + 1] = (byte)(i / w / 6);
                pixels[i * 3 + 2] = (byte)((i / w ^ i % w) >> 2);
            }
            var metadata = new BitmapMetadata("jpg");
            metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)(1 + n % 8));
            if (reviewScale && n < count - 1)
            {
                // Two cameras per second; the second block in path order shoots first. Last file has no time.
                var stamp = new DateTime(2026, 1, 1).AddSeconds(n % PerCamera);
                metadata.SetQuery("/app1/ifd/exif/{ushort=36867}", stamp.ToString("yyyy:MM:dd HH:mm:ss"));
                metadata.SetQuery("/app1/ifd/exif/{ushort=37521}", n < PerCamera ? "8" : "2");
            }
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, pixels, w * 3), null, metadata, null));
            using var output = File.Open(Path.Combine(dir, $"{n:D4}.jpg"), FileMode.CreateNew, FileAccess.Write);
            encoder.Save(output);
        }
        return dir;
    }
}
