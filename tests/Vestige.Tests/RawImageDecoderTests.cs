using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class RawImageDecoderTests
{
    [TestMethod]
    public async Task OptedInRawDecodesRealSyntheticDngAtFullAndFitSize()
    {
        using var workspace = new TestWorkspace();
        string path = Path.Combine(workspace.Root, "synthetic.dng");
        SyntheticDng.Write(path);
        var info = new FileInfo(path);
        var file = new PhotoFile(info.Name, path, info.Length, info.LastWriteTimeUtc.Ticks);
        var decoder = new ImageThumbnails();
        Assert.IsNull(await decoder.LoadAsync(file, 32, 32, CancellationToken.None));
        var fit = await decoder.LoadPreviewAsync(file, 32, 32, false, CancellationToken.None, includeRaw: true);
        Assert.IsNotNull(fit?.Image, "A valid DNG must load the native decoder and produce pixels.");
        Assert.IsTrue(fit.Image.IsFrozen);
        Assert.IsTrue(fit.Image.PixelWidth <= 32 && fit.Image.PixelHeight <= 32);
        var full = await decoder.LoadPreviewAsync(file, 32, 32, true, CancellationToken.None, includeRaw: true);
        Assert.IsNotNull(full?.Image);
        Assert.AreEqual(full.SourceWidth, full.Image.PixelWidth);
        Assert.AreEqual(full.SourceHeight, full.Image.PixelHeight);
        Assert.IsNull(await decoder.LoadAsync(file, 32, 32, CancellationToken.None), "Opt-in must not escape into the default path through the cache.");
    }

    [TestMethod]
    public async Task InvalidRawIsUnavailableAndCancellationIsHonored()
    {
        using var workspace = new TestWorkspace();
        string path = workspace.CreateFile("broken.cr3");
        var info = new FileInfo(path);
        var file = new PhotoFile(info.Name, path, info.Length, info.LastWriteTimeUtc.Ticks);
        var decoder = new ImageThumbnails();
        Assert.IsNull(await decoder.LoadAsync(file, 32, 32, CancellationToken.None, includeRaw: true));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await decoder.LoadAsync(file, 32, 32, cancellation.Token, includeRaw: true));
    }
}

// Original generated CFA TIFF/DNG data, not a renamed ordinary bitmap or camera compatibility fixture.
internal static class SyntheticDng
{
    public static void Write(string path)
    {
        const int width = 128, height = 96;
        var entries = new List<(ushort Tag, ushort Type, uint Count, byte[] Data)>();
        void Shorts(ushort tag, params ushort[] values) => entries.Add((tag, 3, (uint)values.Length, values.SelectMany(BitConverter.GetBytes).ToArray()));
        void Long(ushort tag, uint value) => entries.Add((tag, 4, 1, BitConverter.GetBytes(value)));
        void Bytes(ushort tag, params byte[] value) => entries.Add((tag, 1, (uint)value.Length, value));
        void Text(ushort tag, string value) { var b = System.Text.Encoding.ASCII.GetBytes(value + "\0"); entries.Add((tag, 2, (uint)b.Length, b)); }
        Long(256, width); Long(257, height); Shorts(258, 16); Shorts(259, 1); Shorts(262, 32803);
        Text(271, "Vestige"); Text(272, "Synthetic CFA"); Long(273, 0); Shorts(274, 1);
        Shorts(277, 1); Long(278, height); Long(279, width * height * 2); Shorts(284, 1);
        Shorts(33421, 2, 2); Bytes(33422, 0, 1, 1, 2); Bytes(50706, 1, 4, 0, 0); Bytes(50707, 1, 1, 0, 0);
        Text(50708, "Vestige Synthetic CFA"); Long(50717, 4095); Shorts(50778, 21);
        var matrix = new List<byte>();
        foreach (int v in new[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }) { matrix.AddRange(BitConverter.GetBytes(v)); matrix.AddRange(BitConverter.GetBytes(1)); }
        entries.Add((50721, 10, 9, matrix.ToArray()));
        entries.Sort((a,b) => a.Tag.CompareTo(b.Tag));
        int extra = 8 + 2 + entries.Count * 12 + 4;
        int pixels = extra + entries.Where(e => e.Data.Length > 4).Sum(e => (e.Data.Length + 1) & ~1);
        entries[entries.FindIndex(e => e.Tag == 273)] = (273, 4, 1, BitConverter.GetBytes((uint)pixels));
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0x4949); writer.Write((ushort)42); writer.Write(8u); writer.Write((ushort)entries.Count);
        foreach (var e in entries)
        {
            writer.Write(e.Tag); writer.Write(e.Type); writer.Write(e.Count);
            if (e.Data.Length <= 4) { writer.Write(e.Data); writer.Write(new byte[4 - e.Data.Length]); }
            else { writer.Write((uint)extra); extra += (e.Data.Length + 1) & ~1; }
        }
        writer.Write(0u);
        foreach (var e in entries.Where(e => e.Data.Length > 4)) { writer.Write(e.Data); if ((e.Data.Length & 1) != 0) writer.Write((byte)0); }
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) writer.Write((ushort)(500 + (x * 17 + y * 11) % 3000));
    }
}
