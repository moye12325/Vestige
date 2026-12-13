using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Proof;

internal static partial class Program
{
    private static string stage = "input";
    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Trace.Listeners.Clear();
        int result = 1;
        var dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.BeginInvoke(async () =>
        {
            try
            {
                Check(args.All(arg => arg is "synthetic" or "raw" or "rawonly") &&
                      !(args.Contains("raw") && args.Contains("rawonly")));
                await Run(args.Contains("synthetic"), args.Contains("raw"), args.Contains("rawonly"));
                result = 0;
            }
            catch { Console.WriteLine($"FAIL {stage}"); }
            finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
        });
        try { Dispatcher.Run(); }
        catch { Console.WriteLine($"FAIL {stage}"); return 1; }
        return result;
    }

    private static async Task Run(bool synthetic, bool raw, bool rawOnly)
    {
        var work = new DirectoryInfo(Path.GetTempPath());
        Check(work.Name.StartsWith("ReviewProof-", StringComparison.Ordinal) &&
              !work.FullName.StartsWith("F:", StringComparison.OrdinalIgnoreCase) &&
              AppContext.BaseDirectory.StartsWith(work.FullName.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
        CheckDirectory(work);
        var source = Environment.GetEnvironmentVariable("REVIEWPROOF_SOURCE");
        if (synthetic) source = rawOnly ? RawFixture(work) : Fixture(work);
        Environment.SetEnvironmentVariable("REVIEWPROOF_SOURCE", null);
        Check(source is not null && Path.IsPathFullyQualified(source) && !source.StartsWith('\\'));
        var origin = new DirectoryInfo(source!);
        Check(origin.Parent != null && new DriveInfo(origin.Root.Name).DriveType == DriveType.Fixed);
        CheckDirectory(origin);
        string root = Path.TrimEndingDirectorySeparator(origin.FullName);
        Check(synthetic || !string.Equals(origin.Root.Name, work.Root.Name, StringComparison.OrdinalIgnoreCase));

        stage = "scan";
        if (rawOnly)
        {
            await VerifyRawOnly(work, root, synthetic);
            return; // The general import/handoff suite would sample additional originals.
        }
        var normal = FolderCatalog.Read(root, default);
        var all = FolderCatalog.Read(root, default, includeRaw: true);
        var raws = all.Where(IsRaw).ToArray();
        Check(normal.Length >= 2 && normal.SequenceEqual(all.Where(p => !IsRaw(p))));
        Console.WriteLine($"PASS scan nonraw={normal.Length} raw={raws.Length}");
        stage = "associations";
        CheckAssociations(all);
        try
        {
            stage = "sample";
            string library = work.CreateSubdirectory("review").FullName;
            var chosen = Sample(normal, 12).ToArray();
            for (int i = 0; i < chosen.Length; i++)
                CopySample(root, chosen[i], library, i);
            if (raw)
                foreach (var file in Sample(raws, 2))
                    CopySample(root, file, library, 100 + Array.IndexOf(raws, file));
            var photos = FolderCatalog.Read(library, default);
            var combined = FolderCatalog.Read(library, default, true);
            Check(photos.Length == chosen.Length && combined.Length == photos.Length + (raw ? Math.Min(raws.Length, 2) : 0));
            await Decode(photos, combined.Where(IsRaw).ToArray());
            await Review(library, Path.Combine(work.FullName, "review.db"), photos, combined);
            stage = "transfer";
            await Task.Run(() => VerifyTransfer(work, root, all));
        }
        finally
        {
            var previous = stage;
            stage = "inventory";
            Check(all.SequenceEqual(FolderCatalog.Read(root, default, true)));
            Console.WriteLine("PASS inventory");
            stage = previous;
        }
    }

    private static void VerifyTransfer(DirectoryInfo work, string root, PhotoFile[] all)
    {
        string input = work.CreateSubdirectory("paired").FullName;
        string output = work.CreateSubdirectory("handoff").FullName;
        int count = 0;
        foreach (var group in all.GroupBy(p => Path.ChangeExtension(p.FullPath, null), StringComparer.OrdinalIgnoreCase))
        {
            var images = group.Where(IsJpeg).ToArray();
            var raws = group.Where(IsRaw).ToArray();
            if (images.Length != 1 || raws.Length != 1) continue;
            CopySample(root, images[0], input, count);
            CopySample(root, raws[0], input, count);
            if (++count == 3) break;
        }
        if (count == 0) { Console.WriteLine("SKIP transfer"); return; }
        stage = "import";
        string card = input;
        input = work.CreateSubdirectory("imported").FullName;
        var import = CardImportPlan.Prepare(card, input);
        Check(import.Files.Count == 2 * count);
        using var interrupted = new CancellationTokenSource();
        var partial = import.Copy(interrupted.Token, step => { if (step.Index == 2) interrupted.Cancel(); });
        Check(partial.Cancelled && !partial.Complete && Directory.GetFiles(input).Length == 1);
        var retry = CardImportPlan.Prepare(card, input).Copy();
        Check(retry.Complete && retry.Items.Count == 2 * count && retry.Items.Count(x => x.Status == CardImportStatus.Verified) == 1);
        foreach (var file in import.Files)
        {
            using var source = File.OpenRead(file.FullPath);
            using var copy = File.OpenRead(Path.Combine(input, file.RelativePath));
            Check(System.Security.Cryptography.SHA256.HashData(source).SequenceEqual(System.Security.Cryptography.SHA256.HashData(copy)));
        }
        Console.WriteLine($"PASS import count={retry.Items.Count}");
        stage = "photoshop";
        var photos = FolderCatalog.Read(input, default);
        Check(photos.Length == count);
        foreach (var photo in photos)
        {
            var handoff = PhotoshopHandoff.Prepare(photo);
            var opened = new List<string>();
            handoff.WithVerifiedPhoto(PhotoshopChoice.Jpeg, opened.Add);
            handoff.WithVerifiedPhoto(PhotoshopChoice.Raw, opened.Add);
            Check(opened.Count == 2 && opened[0] == photo.FullPath && opened[1] == RawFileAssociations.Find(photo).MatchedRawPath);
        }
        Console.WriteLine($"PASS photoshop count={2 * count}");
        stage = "transfer";
        var saved = new ReviewSnapshot(null, photos.ToDictionary(PhotoIdentity.From, _ => Decision.Kept));
        var plan = KeptRawPlan.Prepare(input, photos, saved, output);
        Check(plan.ReadyCount == count && !Directory.EnumerateFiles(output).Any());
        var results = plan.Copy(() => saved);
        Check(results.Count == count && results.All(result => result.Status == KeptRawResultStatus.Copied));
        foreach (var entry in plan.Entries)
        {
            using var source = File.OpenRead(entry.Raw!.Photo.FullPath);
            using var copy = File.OpenRead(entry.Target!);
            Check(System.Security.Cryptography.SHA256.HashData(source).SequenceEqual(System.Security.Cryptography.SHA256.HashData(copy)));
        }
        Check(KeptRawPlan.Prepare(input, photos, saved, output).ReadyCount == 0);
        Check(Directory.GetFiles(output).Length == count && Directory.GetFiles(input).Length == count * 2);
        Console.WriteLine($"PASS transfer count={count}");
    }

    private static void CheckDirectory(DirectoryInfo directory)
    {
        for (DirectoryInfo? part = directory; part != null; part = part.Parent)
            Check(part.Exists && !part.Attributes.HasFlag(FileAttributes.ReparsePoint));
    }

    private static bool IsRaw(PhotoFile file) => RawFormats.Supports(Path.GetExtension(file.Name));
    private static bool IsJpeg(PhotoFile file) => RawFileAssociations.IsJpeg(Path.GetExtension(file.Name));

    private static void CheckAssociations(PhotoFile[] all)
    {
        int unique = 0, ambiguous = 0, missing = 0;
        foreach (var group in all.GroupBy(p => Path.ChangeExtension(p.FullPath, null), StringComparer.OrdinalIgnoreCase))
        {
            var images = group.Where(IsJpeg).ToArray();
            var raws = group.Where(IsRaw).Select(p => p.FullPath).ToHashSet();
            foreach (var image in images)
            {
                var match = RawFileAssociations.Find(image);
                Check(raws.SetEquals(match.RawCandidates) &&
                      images.Select(p => p.FullPath).ToHashSet().SetEquals(match.ReviewImageCandidates));
                bool paired = images.Length == 1 && raws.Count == 1;
                Check(match.MatchedRawPath == (paired ? raws.Single() : null));
                Check(match.IsAmbiguous == (!paired && raws.Count > 0));
                if (paired) unique++;
                else if (match.IsAmbiguous) ambiguous++;
                else missing++;
            }
        }
        Check(unique + ambiguous + missing > 0);
        Console.WriteLine($"PASS associations unique={unique} ambiguous={ambiguous} missing={missing}");
    }

    private static IEnumerable<PhotoFile> Sample(PhotoFile[] files, int limit)
    {
        int count = Math.Min(files.Length, limit);
        for (int i = 0; i < count; i++)
            yield return files[(int)((long)i * (files.Length - 1) / Math.Max(1, count - 1))];
    }

    private static FileStream OpenSample(string root, PhotoFile file)
    {
        var item = new FileInfo(file.FullPath);
        Check(item.FullName.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase));
        CheckDirectory(item.Directory!);
        Check((item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) == 0 && item.Length == file.Length &&
              item.LastWriteTimeUtc.Ticks == file.ModifiedTicks && file.Length is > 0 and <= 536870912);
        var extension = item.Extension.ToLowerInvariant();
        Check(ImageFormats.Supports(extension) || RawFormats.Supports(extension));
        return new FileStream(item.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static void CopySample(string root, PhotoFile file, string library, int index)
    {
        using var input = OpenSample(root, file);
        var extension = Path.GetExtension(file.Name).ToLowerInvariant();
        using var output = new FileStream(Path.Combine(library, $"{index:D6}{extension}"), FileMode.CreateNew, FileAccess.Write);
        input.CopyTo(output);
        Check(output.Length == file.Length);
    }

    private static async Task Decode(PhotoFile[] photos, PhotoFile[] raws)
    {
        var decoder = new ImageThumbnails();
        stage = "thumbnails";
        foreach (var photo in photos)
        {
            var image = await decoder.LoadAsync(photo, 256, 256, default);
            Check(image is { PixelWidth: > 0, PixelHeight: > 0, IsFrozen: true });
            Check(ReferenceEquals(image, await decoder.LoadAsync(photo, 256, 256, default)));
        }
        Console.WriteLine($"PASS thumbnails count={photos.Length}");
        stage = "preview";
        foreach (var photo in photos.Take(2))
        {
            var fit = await decoder.LoadPreviewAsync(photo, 960, 640, false, default);
            var actual = await decoder.LoadPreviewAsync(photo, 960, 640, true, default);
            Check(fit?.Image is { PixelWidth: > 0, PixelHeight: > 0 } && actual?.Image is { } image &&
                  image.PixelWidth == fit.SourceWidth && image.PixelHeight == fit.SourceHeight &&
                  image.PixelWidth >= fit.Image.PixelWidth && image.PixelHeight >= fit.Image.PixelHeight);
        }
        Console.WriteLine("PASS preview count=2");
        stage = "raw";
        foreach (var photo in raws)
        {
            Check(await decoder.LoadAsync(photo, 256, 256, default) is null);
            Check(await decoder.LoadPreviewAsync(photo, 960, 640, false, default) is null);
            Check(await decoder.LoadAsync(photo, 256, 256, default, true) is { PixelWidth: > 0, PixelHeight: > 0 });
            Check((await decoder.LoadPreviewAsync(photo, 960, 640, false, default, true))?.Image is { PixelWidth: > 0, PixelHeight: > 0 });
        }
        Console.WriteLine(raws.Length == 0 ? "SKIP raw" : $"PASS raw count={raws.Length}");
    }

    private static string Fixture(DirectoryInfo work)
    {
        var directory = work.CreateSubdirectory("fixture").FullName;
        for (int i = 0; i < 8; i++)
        {
            var encoder = new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32, 32, 96, 96, PixelFormats.Gray8, null, new byte[1024], 32)));
            using var file = File.Create(Path.Combine(directory, $"{i}.jpg"));
            encoder.Save(file);
        }
        foreach (var name in new[] { "0.NEF", "1.nef", "1.arw" })
            File.WriteAllBytes(Path.Combine(directory, name), [1, 2]);
        return directory;
    }
}
