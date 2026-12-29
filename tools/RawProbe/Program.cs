using System.Diagnostics;
using System.Windows.Media.Imaging;
using System.Security.Cryptography;
using Vestige.Library;
using Vestige.Imaging;

if (args.Length != 3 || args[2] is not ("png" or "jpg")) throw new ArgumentException("Supply an isolated RAW file and a new output directory and png or jpg.");
var source = new FileInfo(args[0]);
var output = Path.GetFullPath(args[1]);
if (Directory.Exists(output)) throw new IOException("Output exists");
Directory.CreateDirectory(output);
byte[] Digest() { using var stream = source.OpenRead(); return SHA256.HashData(stream); }
var digest = Digest();
var stage = "scan";
using var process = Process.GetCurrentProcess();
var timer = Stopwatch.StartNew();
void Next(string? name)
{
    timer.Stop();
    process.Refresh();
    Console.Write($"[{stage},{timer.ElapsedMilliseconds},{process.PeakWorkingSet64 / 1048576}] ");
    if (name is not null) stage = name;
    timer.Restart();
}
try
{
    var file = FolderCatalog.Read(source.DirectoryName!, default, true).Single(f => f.FullPath == source.FullName);
    var images = new ImageThumbnails();
    void Record(string name, BitmapSource? image)
    {
        if (image is null) throw new InvalidDataException(name);
        Console.Write($"{name}:{image.PixelWidth}x{image.PixelHeight} ");
    }
    Next("grid");
    Record(stage, await images.LoadAsync(file, 300, 200, default, true));
    Next("fit");
    Record(stage, (await images.LoadPreviewAsync(file, 1440, 900, false, default, true))?.Image);
    Next("actual");
    Record(stage, (await images.LoadPreviewAsync(file, 1440, 900, true, default, true))?.Image);
    Next("develop");
    var raw = await RawDevelopDecoder.SelectAsync(file);
    var preview = await raw.DecodeAsync(1600, 16);
    Record(stage, preview.Image);
    Console.Write($"orientation:{preview.Orientation} ");
    Next("auto");
    var settings = DevelopHistogram.Measure(DevelopRenderer.Render(preview.Image, new())).AutoAdjust(new());
    Next("save");
    var target = Path.Combine(output, "develop." + args[2]);
    await DevelopExport.SaveRawAsync(raw, settings, target, preview.SourceWidth, preview.SourceHeight, default);
    var f = new FileInfo(target);
    PhotoFile copy = new(f.Name, f.FullName, f.Length, f.LastWriteTimeUtc.Ticks);
    var rendered = FramePhoto.Load(copy);
    Record(stage, rendered.Image);
    Console.Write($"format:{rendered.Image.Format} ");
    if (rendered.Width != preview.SourceWidth || rendered.Height != preview.SourceHeight) throw new InvalidDataException("size");
    Next("frame");
    var framed = Path.Combine(output, "framed." + args[2]);
    await FrameExport.SaveToAsync(copy, new() { ShowMetadata = false }, framed, default);
    Record(stage, BitmapFrame.Create(new Uri(framed), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad));
}
catch (Exception e)
{
    Console.Write($"FAIL:{stage}:{e.GetType().Name} ");
    Environment.ExitCode = 1;
}
finally
{
    Next(null);
    if (!digest.SequenceEqual(Digest())) throw new IOException("Source changed");
    Console.WriteLine("source:unchanged");
}
