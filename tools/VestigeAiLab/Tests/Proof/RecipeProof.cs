using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

// Only compiled into a separate, opt-in run of Vestige.Tests. No Lab types in the reader/renderer.
[TestClass]
public sealed class LabRecipeProof
{
    private static JsonElement Cli(string input, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Lab", "VestigeAiLab.dll"));
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(input);
        process.StandardInput.Close();
        if (!process.WaitForExit(30000))
        {
            process.Kill();
            Assert.Fail("Lab CLI timeout");
        }
        Assert.AreEqual(0, process.ExitCode, error.GetAwaiter().GetResult());
        return JsonSerializer.Deserialize<JsonElement>(output.GetAwaiter().GetResult());
    }

    [TestMethod]
    public void ReviewedJpegRecipeMatchesManualDevelopPixels()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var copies = root.CreateSubdirectory("copies").FullName;
            string jpeg = Path.Combine(copies, "gradient.jpg"), path = Path.Combine(root.FullName, "one.vestige-edit");
            const int width = 96, height = 80, stride = width * 3;
            byte[] pixels = new byte[height * stride];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * stride + x * 3;
                pixels[i] = (byte)(x * 2);
                pixels[i+1] = (byte)(y * 3);
                pixels[i+2] = (byte)(160 + x);
            }
            var encoder = new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width,height,96,96,PixelFormats.Bgr24,null,pixels,stride)));
            using (var output = File.Create(jpeg)) encoder.Save(output);
            var id = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(jpeg)));
            var scan = Cli("", "inspect", "--input", copies);
            var plan = JsonSerializer.Serialize(new {
                version = 1, snapshot = scan.GetProperty("snapshot").GetString(), source = "manual", style = "sunset",
                picks = new[] { new { id, exposure = 35, protect = 47, saturation = -13, smooth = 12,
                    frame = "white", confidence = 90, reason = "balance" } }
            });
            string[] args = ["recipe", "--input", copies, "--id", id, "--out", path];
            var dry = Cli(plan, args);
            Assert.IsFalse(File.Exists(path));
            Assert.AreEqual("dry-run", dry.GetProperty("status").GetString());
            Cli(plan, [.. args, "--confirm-recipe", "--review", dry.GetProperty("review").GetString()!]);
            using var file = File.OpenRead(path);
            var actual = DevelopRecipe.Decode(file);
            var manual = new DevelopSettings(Exposure: 35, Highlights: -47, Saturation: -13);
            Assert.AreEqual(manual, actual);
            Assert.AreEqual(manual, DevelopRecipe.Read(path));
            var session = new DevelopSession();
            var previous = new DevelopSettings(Contrast: 18, Tint: -6);
            session.Set(previous);
            session.Set(actual);
            Assert.AreEqual(manual, session.Current);
            session.Undo();
            Assert.AreEqual(previous, session.Current);

            using var input = File.OpenRead(jpeg);
            var frame = BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var source = new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0);
            source.Freeze();
            byte[] Render(DevelopSettings s)
            {
                var result = DevelopRenderer.Render(source, s);
                Assert.AreEqual(width, result.PixelWidth);
                Assert.AreEqual(height, result.PixelHeight);
                byte[] data = new byte[height * stride];
                new FormatConvertedBitmap(result, PixelFormats.Bgr24, null, 0).CopyPixels(data, stride, 0);
                return data;
            }
            byte[] decoded = Render(actual);
            CollectionAssert.AreEqual(Render(manual), decoded);
            CollectionAssert.AreNotEqual(Render(new()), decoded);
            Console.WriteLine($"Decoded {actual.Exposure}/{actual.Highlights}/{actual.Saturation}; {decoded.Length} matching bytes; neutral differs.");
            Assert.AreEqual(id, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(jpeg))));
        }
        finally { root.Delete(true); }
    }
}
