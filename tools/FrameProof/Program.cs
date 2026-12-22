using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows.Threading;
using Vestige.Library;
using Vestige.Imaging;

namespace FrameProof;

internal static partial class Program
{
    static string stage = "input";
    static string work = "";
    static bool synthetic;
    static int outputs;
    static void Check(bool condition)
    {
        if (!condition) throw new InvalidDataException();
    }

    [STAThread]
    static int Main(string[] args)
    {
        Trace.Listeners.Clear();
        var dispatcher = Dispatcher.CurrentDispatcher;
        int code = 1;
        dispatcher.InvokeAsync(async () =>
        {
            try
            {
                Check(args is [] or ["synthetic"] or ["develop"] or ["synthetic", "develop"]);
                synthetic = args.Contains("synthetic");
                await Run(args.Contains("develop"));
                code = 0;
            }
            catch { Console.WriteLine($"FAIL {stage}"); }
            finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
        });
        Dispatcher.Run();
        return code;
    }

    static string Local(string path)
    {
        Check(Path.IsPathFullyQualified(path) && path.Length > 3 && path[1] == ':');
        var dir = new DirectoryInfo(path);
        Check(dir.Parent != null && new DriveInfo(dir.Root.Name).DriveType == DriveType.Fixed);
        for (var p = dir; p != null; p = p.Parent)
            Check(p.Exists && !p.Attributes.HasFlag(FileAttributes.ReparsePoint));
        return Path.TrimEndingDirectorySeparator(dir.FullName);
    }

    static bool Inside(string root, string path) => Path.GetFullPath(path).StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
    static string Folder(string name) => Directory.CreateDirectory(Path.Combine(work, name)).FullName;
    static FileStream Open(string root, PhotoFile file)
    {
        Check(Inside(root, file.FullPath));
        Local(Path.GetDirectoryName(file.FullPath)!);
        Check((File.GetAttributes(file.FullPath) & (FileAttributes.ReparsePoint | FileAttributes.Offline)) == 0);
        FramePhoto.Verify(file);
        return File.Open(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    static byte[] Digest(string root, PhotoFile file)
    {
        using var stream = Open(root, file);
        return SHA256.HashData(stream);
    }

    static async Task Run(bool develop)
    {
        work = Local(Path.GetTempPath());
        Check(char.ToUpperInvariant(work[0]) != 'F' && Path.GetFileName(work).StartsWith("FrameProof-", StringComparison.Ordinal)
            && Inside(work, AppContext.BaseDirectory));
        string? input = Environment.GetEnvironmentVariable("FRAMEPROOF_SOURCE");
        Environment.SetEnvironmentVariable("FRAMEPROOF_SOURCE", null);
        string source = synthetic ? Fixtures() : Local(input ?? "");
        Check(synthetic || !(Inside(source, work) || Inside(work, source) || string.Equals(work, source, StringComparison.OrdinalIgnoreCase)));
        stage = "scan";
        var available = FolderCatalog.Read(source, default).Where(p => RawFileAssociations.IsJpeg(Path.GetExtension(p.Name))).ToArray();
        Console.WriteLine($"PASS scan jpeg={available.Length}");
        Check(available.Length >= (develop ? 8 : 2));
        stage = "sample";
        string copies = Folder("copies");
        int count = Math.Min(develop ? 10 : 24, available.Length);
        var originals = new List<PhotoFile>();
        for (int i = 0; i < count; i++)
        {
            var file = available[(int)((long)i * (available.Length - 1) / (count - 1))];
            using var read = Open(source, file);
            using var write = File.Open(Path.Combine(copies, $"{i:D3}.jpg"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            read.CopyTo(write);
            Check(write.Length == file.Length);
            originals.Add(file);
        }
        var files = FolderCatalog.Read(copies, default);
        Check(files.Length == count);
        var digests = files.Select(file => Digest(copies, file)).ToArray();
        try
        {
            if (develop)
            {
                for (int i = 0; i < count; i++)
                    Check(digests[i].SequenceEqual(Digest(source, originals[i])));
                Console.WriteLine($"PASS sample count={count}");
                await Develop(files);
            }
            else await Frame(files);
        }
        finally
        {
            string previous = stage;
            stage = "integrity";
            for (int i = 0; i < count; i++)
            {
                Check(digests[i].SequenceEqual(Digest(copies, files[i])));
                Check(digests[i].SequenceEqual(Digest(source, originals[i])));
            }
            Check(Directory.GetFileSystemEntries(copies).Length == count);
            Console.WriteLine($"PASS integrity count={count}");
            stage = previous;
        }
    }

    static async Task Frame(PhotoFile[] files)
    {
        int count = files.Length;
        var samples = files.Select(Inspect).ToArray();
        int wide = samples.Count(s => s.Width > s.Height), tall = samples.Count(s => s.Height > s.Width);
        Console.WriteLine($"PASS sample count={count} landscape={wide} portrait={tall} rotated={samples.Count(s => s.Orientation != 1)} scaled={samples.Count(s => s.Scaled)}");
        int variants = samples.Select(s => s.Orientation).Distinct().Count();
        Check(!synthetic || variants == 8);
        Console.WriteLine($"PASS orientation count={count} variants={variants}");
        stage = "metadata";
        int Fields(int index) => samples.Count(s => s.Fields[index]);
        int complete = samples.Count(s => s.Fields.All(v => v));
        Check(!synthetic || complete == count);
        Console.WriteLine($"PASS metadata make={Fields(0)} camera={Fields(1)} lens={Fields(2)} focal={Fields(3)} aperture={Fields(4)} shutter={Fields(5)} iso={Fields(6)} complete={complete} icc={samples.Count(s => s.Icc)}");
        stage = "sample";
        Check(wide > 0 && tall > 0);
        // Prefer reduced previews and rich metadata, then the smaller full-size canvas.
        var ordered = samples.OrderByDescending(s => s.Scaled).ThenByDescending(s => s.Fields.Count(x => x))
            .ThenByDescending(s => s.Orientation != 1).ThenBy(s => (long)s.Width * s.Height);
        Sample[] pair = [ordered.First(s => s.Width > s.Height), ordered.First(s => s.Height > s.Width)];
        await Templates(pair);
        await Batch(pair);
        stage = "privacy";
        Check(outputs == 28);
        Console.WriteLine($"PASS privacy count={outputs} icc={outputs}");
    }
}
