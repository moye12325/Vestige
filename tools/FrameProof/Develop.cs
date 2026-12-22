using System.Diagnostics;
using System.Text.Json;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace FrameProof;

internal static partial class Program
{
    static int DevelopEdge => synthetic ? 720 : 1600;
    static readonly DevelopSettings Edit = new(65, 18, -32, 21, 13, -9, 17);

    static DevelopSettings Recipe()
    {
        stage = "recipe";
        string folder = Folder("recipe");
        string path = Path.Combine(folder, "1.vestige-edit");
        DevelopRecipe.SaveNew(path, Edit);
        var bytes = File.ReadAllBytes(path);
        using var json = JsonDocument.Parse(bytes);
        var fields = json.RootElement.EnumerateObject().ToArray();
        string[] allowed = ["Schema", "Exposure", "Contrast", "Highlights", "Shadows", "Temperature", "Tint", "Saturation", "Blacks", "Whites"];
        Check(fields.Length == allowed.Length && fields.All(p => p.Value.TryGetInt32(out _)) &&
              fields.Select(p => p.Name).ToHashSet().SetEquals(allowed) && json.RootElement.GetProperty("Schema").GetInt32() == 4);
        var loaded = DevelopRecipe.Read(path);
        Check(loaded == Edit);
        try { DevelopRecipe.SaveNew(path, new()); throw new InvalidOperationException(); }
        catch (IOException) { }
        Check(bytes.SequenceEqual(File.ReadAllBytes(path)));
        var values = fields.ToDictionary(p => p.Name, p => p.Value.GetInt32());
        for (int i = 0; i < 2; i++)
        {
            string invalid = Path.Combine(folder, $"{i + 2}.vestige-edit");
            values["Schema"] = i == 0 ? 2 : 4;
            if (i == 1) values["Exposure"] = 301;
            File.WriteAllBytes(invalid, JsonSerializer.SerializeToUtf8Bytes(values));
            try { DevelopRecipe.Read(invalid); throw new InvalidOperationException(); }
            catch (InvalidDataException) { }
        }
        Check(Directory.GetFileSystemEntries(folder).Length == 3);
        Console.WriteLine("PASS recipe count=1 blocked=3");
        return loaded;
    }

    static async Task Guards(PhotoFile file)
    {
        stage = "conflicts";
        string folder = Folder("conflicts");
        string Target(string name) => Path.Combine(folder, name);
        byte[] marker = [3, 5, 7];
        string[] existing = [Target("1.JPG"), Target("2.JPEG"), Target("3.NEF")];
        foreach (string path in existing) File.WriteAllBytes(path, marker);
        async Task Block(PhotoFile source, string path)
        {
            try { await DevelopExport.SaveAsync(source, Edit, path, default); }
            catch (IOException) { return; }
            throw new InvalidOperationException();
        }
        await Block(file, file.FullPath);
        for (int i = 1; i <= 3; i++) await Block(file, Target($"{i}.jpg"));
        await Block(file with { ModifiedTicks = file.ModifiedTicks - 1 }, Target("4.jpg"));
        Check(existing.All(path => marker.SequenceEqual(File.ReadAllBytes(path))));
        Check(Directory.GetFileSystemEntries(folder).Length == existing.Length);
        Console.WriteLine("PASS conflicts blocked=5");
        stage = "cancel";
        var canceled = new CancellationToken(true);
        var source = FramePhoto.Load(file, DevelopEdge).Image;
        try { DevelopRenderer.Render(source, Edit, canceled); throw new InvalidOperationException(); }
        catch (OperationCanceledException ex) when (ex.CancellationToken == canceled) { }
        try { await DevelopExport.SaveAsync(file, Edit, Target("5.jpg"), canceled); throw new InvalidOperationException(); }
        catch (OperationCanceledException ex) when (ex.CancellationToken == canceled) { }
        Check(Directory.GetFileSystemEntries(folder).Length == existing.Length);
        // Cancel deterministically after the full-size render inside the shared export pipeline.
        using var pending = new CancellationTokenSource();
        try
        {
            await PhotoExport.SaveAsync(file, Target("6.jpg"), photo =>
            {
                var result = DevelopRenderer.Render(photo.Image, Edit, pending.Token);
                pending.Cancel();
                return result;
            }, pending.Token);
            throw new InvalidOperationException();
        }
        catch (OperationCanceledException ex) when (ex.CancellationToken == pending.Token) { }
        Check(pending.IsCancellationRequested && Directory.GetFileSystemEntries(folder).Length == existing.Length);
        Console.WriteLine("PASS cancel blocked=3");
    }

    static async Task Develop(PhotoFile[] files)
    {
        var loaded = Recipe();
        await Guards(files[0]);
        string exports = Folder("develop");
        string crops = Folder("compose");
        string local = Folder("local");
        var localRender = new List<long>();
        var localExport = new List<long>();
        var variants = new HashSet<int>();
        var decode = new List<long>();
        var render = new List<long>();
        var export = new List<long>();
        foreach (var file in files)
        {
            stage = "develop";
            string pair = Path.ChangeExtension(file.FullPath, ".NEF");
            byte[] marker = [2, 4, 6];
            using (var sentinel = File.Open(pair, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                sentinel.Write(marker);
            try
            {
                Check(RawFileAssociations.Find(file).MatchedRawPath == pair);
                using (File.Open(pair, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    variants.Add(await DevelopOne(file, loaded, exports, decode, render, export));
                    await ComposeOne(file, loaded, crops, export.Count);
                    await LocalOne(file, loaded, local, localRender, localExport);
                }
                stage = "develop";
                Check(RawFileAssociations.Find(file).MatchedRawPath == pair && File.ReadAllBytes(pair).SequenceEqual(marker));
            }
            finally { File.Delete(pair); }
        }
        int count = files.Length;
        Check(Directory.GetFileSystemEntries(exports).Length == count);
        Check(!synthetic || variants.Count == 8);
        Console.WriteLine($"PASS orientation count={count} variants={variants.Count}");
        Console.WriteLine($"PASS develop preview={count} full={count} paired={count}");
        Check(Directory.GetFileSystemEntries(crops).Length == count * 2);
        Console.WriteLine($"PASS layout rotated={count} full={count}");
        Check(Directory.GetFileSystemEntries(local).Length == count * 2);
        Console.WriteLine($"PASS layers preview={count} full={count} kinds=3");
        Console.WriteLine($"PASS privacy count={count * 3} icc={count * 3}");
        Timing("decode", decode);
        Timing("render", render);
        Timing("export", export);
        Timing("localrender", localRender);
        Timing("localexport", localExport);
    }

    static void Timing(string kind, List<long> times)
    {
        stage = "timing";
        times.Sort();
        long Rank(double p) => times[(int)Math.Ceiling(times.Count * p) - 1];
        Check(times[0] > 0);
        Console.WriteLine($"PASS timing {kind}={times.Count} p50us={Rank(.50)} p95us={Rank(.95)} maxus={times[^1]}");
    }

    static async Task<int> DevelopOne(PhotoFile file, DevelopSettings loaded, string exports,
        List<long> decode, List<long> render, List<long> export)
    {
        stage = "decode";
        long start = Stopwatch.GetTimestamp();
        var preview = FramePhoto.Load(file, DevelopEdge);
        decode.Add(Stopwatch.GetElapsedTime(start).Ticks / 10);
        int orientation;
        using (var input = File.OpenRead(file.FullPath))
        {
            var frame = new JpegBitmapDecoder(input, BitmapCreateOptions.None, BitmapCacheOption.OnDemand).Frames[0];
            var metadata = frame.Metadata as BitmapMetadata;
            orientation = metadata?.GetQuery("/app1/ifd/{ushort=274}") is ushort tag ? tag : 1;
            VerifyOrientation(file, preview, orientation, frame.PixelWidth, frame.PixelHeight, DevelopEdge);
        }
        stage = "preview";
        var source = preview.Image;
        var before = Fingerprint(Bgra(source));
        Check(Fingerprint(Bgra(DevelopRenderer.Render(source, new()))) == before);
        start = Stopwatch.GetTimestamp();
        var edited = DevelopRenderer.Render(source, loaded);
        render.Add(Stopwatch.GetElapsedTime(start).Ticks / 10);
        Check(edited.IsFrozen && edited.PixelWidth == source.PixelWidth && edited.PixelHeight == source.PixelHeight);
        var pixels = Fingerprint(Bgra(edited));
        Check(pixels != before && Fingerprint(Bgra(DevelopRenderer.Render(source, Edit))) == pixels &&
              Fingerprint(Bgra(source)) == before);
        stage = "export";
        string target = Path.Combine(exports, file.Name);
        start = Stopwatch.GetTimestamp();
        string saved = await DevelopExport.SaveAsync(file, loaded, target, default, preview.SourceDigest);
        export.Add(Stopwatch.GetElapsedTime(start).Ticks / 10);
        Check(saved == target);
        Privacy(target);
        VerifyDevelopOutput(target, preview, edited);
        if (synthetic && export.Count == 1) NegativeControls(target, file.FullPath);
        return orientation;
    }

    static async Task ComposeOne(PhotoFile file, DevelopSettings loaded, string folder, int index)
    {
        stage = "layout";
        var preview = FramePhoto.Load(file, DevelopEdge);
        var crop = new DevelopCrop(0, .11, .23, .87, .91);
        int turns = 1 + index % 3;
        for (int i = 0; i < turns; ++i) crop = crop.RotateClockwise();
        var edit = loaded with { Crop = crop };
        string target = Path.Combine(folder, file.Name);
        string path = Path.ChangeExtension(target, ".vestige-edit");
        DevelopRecipe.SaveNew(path, edit);
        var restored = DevelopRecipe.Read(path);
        Check(restored == edit);
        var proof = DevelopRenderer.Render(preview.Image, restored);
        // Independently predict the output dimensions from the initial selection, before rotation.
        int width = (int)Math.Floor(preview.Width * .76 + .5);
        int height = (int)Math.Floor(preview.Height * .68 + .5);
        if (turns % 2 == 1) (width, height) = (height, width);
        await DevelopExport.SaveAsync(file, restored, target, default, preview.SourceDigest);
        Privacy(target);
        VerifyDevelopOutput(target, preview with { Image = crop.Apply(preview.Image), Width = width, Height = height }, proof);
    }

    static async Task LocalOne(PhotoFile file, DevelopSettings loaded, string folder, List<long> render, List<long> export)
    {
        stage = "layers";
        var preview = FramePhoto.Load(file, DevelopEdge);
        var crop = new DevelopCrop(render.Count % 4, .08, .13, .93, .87);
        var edit = loaded with
        {
            Crop = crop,
            Layers = new([
                new(new DevelopLinearMask(new(.04, .2), new(.8, .7)), new(-82, Contrast: 15, Temperature: -35), .8, inverted: true),
                new(new DevelopRadialMask(new(.42, .4), .33, .26, .72, 26), new(83, Tint: 15)),
                new(DevelopBrushMask.FromStrokes([[new(.1, .2), new(.65, .6)], [new(.35, .79)]], .11, .78),
                    new(-100, Shadows: 12, Saturation: -83), .9)
            ])
        };
        string target = Path.Combine(folder, file.Name);
        string path = Path.ChangeExtension(target, ".vestige-edit");
        DevelopRecipe.SaveNew(path, edit);
        var restored = DevelopRecipe.Read(path);
        Check(edit == restored);
        var start = Stopwatch.GetTimestamp();
        var proof = DevelopRenderer.Render(preview.Image, restored);
        render.Add(Stopwatch.GetElapsedTime(start).Ticks / 10);
        // Independently render the uncropped version and apply composition last to detect mask drift.
        var full = DevelopRenderer.Render(preview.Image, edit with { Crop = new() });
        Check(Fingerprint(Bgra(proof)) == Fingerprint(Bgra(crop.Apply(full))));
        var neutral = crop.Apply(preview.Image);
        var global = DevelopRenderer.Render(neutral, loaded);
        Check(Fingerprint(Bgra(proof)) != Fingerprint(Bgra(global)));
        start = Stopwatch.GetTimestamp();
        await DevelopExport.SaveAsync(file, restored, target, default, preview.SourceDigest);
        export.Add(Stopwatch.GetElapsedTime(start).Ticks / 10);
        Privacy(target);
        var bounds = crop.PixelBounds(preview.Width, preview.Height);
        // Output must agree with the proof more closely than with global edits alone.
        VerifyDevelopOutput(target, preview with { Image = global, Width = bounds.Width, Height = bounds.Height }, proof);
    }

    static void VerifyDevelopOutput(string target, FramePhoto preview, BitmapSource edited)
    {
        stage = "export";
        using var input = File.OpenRead(target);
        var frame = new JpegBitmapDecoder(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Check(frame.PixelWidth == preview.Width && frame.PixelHeight == preview.Height &&
              frame.Thumbnail == null && frame.ColorContexts?.Count == 1);
        stage = "pixels";
        var full = Bgra(frame);
        var reference = Bgra(edited);
        var neutral = Bgra(preview.Image);
        // Compare matching local averages across resolutions, allowing for JPEG loss and nonlinear edits.
        int radius = (int)Math.Round(6d * full.PixelWidth / edited.PixelWidth);
        int error = 0, uneditedError = 0;
        foreach (double x in new[] { .08, .31, .56, .93 })
            foreach (double y in new[] { .09, .37, .68, .92 })
            {
                var expected = Mean(reference, x * edited.PixelWidth, y * edited.PixelHeight, 6);
                var original = Mean(neutral, x * edited.PixelWidth, y * edited.PixelHeight, 6);
                var actual = Mean(full, x * full.PixelWidth, y * full.PixelHeight, radius);
                for (int c = 0; c < 3; c++)
                {
                    error += Math.Abs(actual[c] - expected[c]);
                    uneditedError += Math.Abs(actual[c] - original[c]);
                }
            }
        Check(error <= 48 * 10 && error < uneditedError);
    }
}
