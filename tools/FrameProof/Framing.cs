using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige;
using Vestige.Imaging;

namespace FrameProof;

internal static partial class Program
{
    static FrameStyle PrintPreset()
    {
        stage = "marks";
        var ink = new List<byte[]>();
        foreach (var kind in Enum.GetValues<SignatureKind>())
        {
            var mark = SignatureArt.Create("Proof", kind, edge: 512);
            Check(mark.IsFrozen && mark.Format == PixelFormats.Pbgra32);
            int stride = mark.PixelWidth * 4;
            var rgba = new byte[stride * mark.PixelHeight];
            mark.CopyPixels(rgba, stride, 0);
            int solid = 0;
            for (int i = 3; i < rgba.Length; i += 4)
            {
                if (i < stride || i >= rgba.Length - stride || i % stride == 3 || i % stride == stride - 1) Check(rgba[i] == 0);
                if (rgba[i] > 160) solid++;
            }
            Check(solid > 250 && ink.All(previous => !previous.SequenceEqual(rgba)));
            ink.Add(rgba);
        }
        stage = "preset";
        var path = Path.Combine(work, "print.json");
        var gesture = SignatureArt.Create("Proof", SignatureKind.Gesture);
        new FramePresets(path).Save("edition", new(FrameTemplate.Signature, 6, Signature: "03 / 10", Mark: gesture, CollectorsPrint: true));
        var result = new FramePresets(path).Get("edition");
        Check(!File.ReadAllText(path).Contains("Proof") && result.CollectorsPrint && result.Mark?.PixelWidth == gesture.PixelWidth
            && result.Mark.PixelHeight == gesture.PixelHeight);
        return result;
    }

    static async Task Templates(Sample[] pair)
    {
        var print = PrintPreset();
        var script = SignatureArt.Create("Proof", SignatureKind.Script);
        stage = "templates";
        var templates = Enum.GetValues<FrameTemplate>();
        Check(templates.Distinct().Count() == 12);
        foreach (var sample in pair)
        {
            stage = "preview";
            var photo = FramePhoto.Load(sample.File, Edge);
            var hidden = FrameRenderer.Render(photo, new(FrameTemplate.Camera, 0, ShowCamera: false, ShowParameters: false));
            stage = "layout";
            // WIC rounds decoded short edges independently. Layout always rounds the scaled canvas up.
            double scale = Math.Max(photo.Image.PixelWidth, photo.Image.PixelHeight) / (double)Math.Max(photo.Width, photo.Height);
            Check(hidden.PixelWidth == Math.Ceiling(photo.Width * scale) && hidden.PixelHeight == Math.Ceiling(photo.Height * scale));
            var unique = new HashSet<string>();
            foreach (var template in templates)
            {
                var style = FrameExamples.For(template);
                if (template == FrameTemplate.Signature)
                    style = style with { Mark = script, BottomCenter = FrameSlotContent.Mark };
                stage = "preview";
                var render = FrameRenderer.Render(photo, style);
                Check(render.IsFrozen);
                if (template == FrameTemplate.Camera && sample.Fields.Any(x => x)) Check(render.PixelHeight > hidden.PixelHeight);
                stage = "templates";
                Check(unique.Add(Fingerprint(render)));
                await Export(sample, photo, style, render);
            }
            stage = "marks";
            await Export(sample, photo, print, FrameRenderer.Render(photo, print));
        }
        Console.WriteLine("PASS templates count=12 preview=24 full=24");
        Console.WriteLine($"PASS marks kinds={Enum.GetValues<SignatureKind>().Length} prints=2");
    }

    static string Fingerprint(BitmapSource bitmap)
    {
        int stride = bitmap.PixelWidth * 4;
        var bytes = new byte[bitmap.PixelHeight * stride];
        bitmap.CopyPixels(bytes, stride, 0);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    static async Task Export(Sample sample, FramePhoto photo, FrameStyle style, BitmapSource render)
    {
        stage = "export";
        string dir = Folder($"export{outputs}");
        string path = await FrameExport.SaveAsync(sample.File, style, dir, default, jpeg: true);
        Check(path == FrameExport.Destination(sample.File, dir, jpeg: true) && Directory.GetFileSystemEntries(dir).Length == 1);
        VerifyOutput(path, photo, style, render);
        if (synthetic && outputs == 1) NegativeControls(path, sample.File.FullPath);
        File.Delete(path);
    }

    static async Task Batch(Sample[] pair)
    {
        stage = "window";
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/Vestige;component/DefaultTheme.xaml", UriKind.Relative) };
        var files = pair.Select(p => p.File).ToArray();
        var window = new FrameWindow(files, presetPath: Path.Combine(work, "batch.json"));
        object Invoke(string name, params object[] args) => typeof(FrameWindow)
            .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args)!;
        try
        {
            Check(!window.IsVisible && window.TemplatePicker.Items.Count == 12 && window.Examples.Children.Count == 6);
            Invoke("LoadPhoto");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (!window.SaveOne.IsEnabled || window.Examples.Children.Cast<System.Windows.Controls.Button>()
                       .Any(card => ((System.Windows.Controls.StackPanel)card.Content).Children[0] is not System.Windows.Controls.Image { Source: BitmapSource }))
            {
                Check(timer.Elapsed < TimeSpan.FromSeconds(30));
                await Task.Delay(40);
            }
            var style = (FrameStyle)Invoke("StyleOptions");
            Check(style == FrameExamples.For(FrameTemplate.Gallery));
            var preview = FramePhoto.Load(files[0], 1800);
            Check(window.PhotoPreview.Source is BitmapSource displayed &&
                Fingerprint(displayed) == Fingerprint(FrameRenderer.Render(preview, style)));
            window.OriginalToggle.IsChecked = true;
            Check(!window.SaveOne.IsEnabled && !window.SaveAll.IsEnabled && window.PhotoPreview.Source is BitmapSource plain
                && Fingerprint(Bgra(plain)) == Fingerprint(Bgra(preview.Image)));
            window.OriginalToggle.IsChecked = false;
            while (!window.SaveOne.IsEnabled)
            {
                Check(timer.Elapsed < TimeSpan.FromSeconds(30));
                await Task.Delay(40);
            }
            Check(window.SaveAll.IsEnabled && !window.IsVisible);
            Console.WriteLine("PASS window count=12");
            stage = "batch";
            window.JpegOutput.IsChecked = true;
            string dir = Folder("batch");
            await (Task)Invoke("PrepareAsync", files, dir);
            Check(window.StartButton.IsEnabled);
            await (Task)Invoke("ExportAsync");
            Check(Directory.GetFileSystemEntries(dir).Length == files.Length && window.ExportList.Items.Count == files.Length);
            foreach (var sample in pair)
            {
                var photo = FramePhoto.Load(sample.File, Edge);
                var render = FrameRenderer.Render(photo, style);
                VerifyOutput(FrameExport.Destination(sample.File, dir, jpeg: true), photo, style, render);
            }
            stage = "batch";
            await (Task)Invoke("PrepareAsync", files, dir);
            Check(!window.StartButton.IsEnabled && FrameExport.Conflicts(files, dir, jpeg: true).Count == 2);
            Console.WriteLine("PASS batch count=2 blocked=2");
        }
        finally { window.Close(); }
    }
}
