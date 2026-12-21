using System.Windows.Threading;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class RawDevelopDecoderTests
{
    // Patch only the project's generated RGGB DNG. Quadrants: red, green, blue, gray.
    private static string Fixture(TestWorkspace ws, ushort orientation = 1)
    {
        string path = Path.Combine(ws.Root, $"合成 {orientation}.DNG");
        SyntheticDng.Write(path);
        byte[] data = File.ReadAllBytes(path);
        int offset = 0;
        for (int i = 10; i < 10 + 12 * BitConverter.ToUInt16(data, 8); i += 12)
        {
            int tag = BitConverter.ToUInt16(data, i);
            if (tag == 274) BitConverter.TryWriteBytes(data.AsSpan(i + 8), orientation);
            if (tag == 273) offset = BitConverter.ToInt32(data, i + 8);
        }
        Assert.IsGreaterThan(0, offset);
        for (int y = 0; y < 96; y++)
        for (int x = 0; x < 128; x++)
        {
            int quadrant = (y / 48) * 2 + x / 64;
            int channel = (x & 1) + (y & 1);
            ushort sample = (ushort)(quadrant == 3 ? 640 : channel == quadrant ? 2200 : 60);
            BitConverter.TryWriteBytes(data.AsSpan(offset + 2 * (y * 128 + x)), sample);
        }
        File.WriteAllBytes(path, data);
        return path;
    }

    private static PhotoFile Photo(string path)
    {
        var info = new FileInfo(path);
        return new(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
    }

    private static byte[] Bytes(BitmapSource image)
    {
        Assert.IsTrue(image.IsFrozen);
        int stride = image.PixelWidth * image.Format.BitsPerPixel / 8;
        byte[] pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static string Quadrants(BitmapSource image)
    {
        byte[] pixels = Bytes(image);
        int step = image.Format.BitsPerPixel / 24;
        string result = "";
        foreach (int y in new[] { image.PixelHeight / 4, image.PixelHeight * 3 / 4 })
        foreach (int x in new[] { image.PixelWidth / 4, image.PixelWidth * 3 / 4 })
        {
            int offset = (y * image.PixelWidth + x) * step * 3 + step - 1;
            int r = pixels[offset], g = pixels[offset + step], b = pixels[offset + 2 * step];
            result += r > g + 80 && r > b + 80 ? 'R' : g > r + 80 && g > b + 80 ? 'G' :
                b > r + 80 && b > g + 80 ? 'B' : Math.Abs(r - g) < 4 && Math.Abs(g - b) < 4 ? 'N' : '?';
        }
        return result;
    }

    [TestMethod]
    public async Task RawExportUsesUprightPreviewAndChecksDestinationAndSource()
    {
        using var ws = new TestWorkspace();
        var file = Photo(Fixture(ws, 6));
        var raw = await RawDevelopDecoder.SelectAsync(file);
        var preview = await raw.DecodeAsync(32, bitsPerChannel: 16);
        Assert.AreEqual(PixelFormats.Rgb48, preview.Image.Format);
        var stages = new List<string>();
        Assert.AreEqual(PixelFormats.Rgb48, await raw.WithFullFrameAsync((_, frame) => frame.Image.Format, default, stages.Add));
        CollectionAssert.Contains(stages, "正在解码 RAW");
        CollectionAssert.Contains(stages, "正在显影 RAW");
        CollectionAssert.Contains(stages, "正在渲染并保存");
        var input = File.ReadAllBytes(file.FullPath);
        var target = Path.Combine(ws.Root, "result.jpg");
        var settings = new DevelopSettings(-5) { Crop = new(1),
            Layers = new([new(new DevelopRadialMask(new(.5, .5), .2, .2), new(10))]) };
        Task<string> Export(string path, CancellationToken token = default) =>
            DevelopExport.SaveRawAsync(raw, settings, path, preview.SourceWidth, preview.SourceHeight, token);
        await Assert.ThrowsAsync<IOException>(() => Export(Path.ChangeExtension(file.FullPath, "jpg")));
        await Assert.ThrowsAsync<ArgumentException>(() => Export(Path.ChangeExtension(target, "dng")));
        await Assert.ThrowsAsync<OperationCanceledException>(() => Export(target, new(true)));
        await Assert.ThrowsAsync<InvalidDataException>(() => DevelopExport.SaveRawAsync(raw, settings, target, 128, 96, default));
        Assert.IsFalse(File.Exists(target));
        await Export(target);
        await Assert.ThrowsAsync<IOException>(() => Export(target));
        var frame = BitmapFrame.Create(new Uri(target), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
        Assert.AreEqual(128, frame.PixelWidth);
        Assert.AreEqual(96, frame.PixelHeight);
        Assert.AreEqual(1, frame.ColorContexts?.Count);
        Assert.AreEqual("Syntheti", (frame.Metadata as BitmapMetadata)?.CameraModel);
        var pixels = new FormatConvertedBitmap(frame, PixelFormats.Rgb24, null, 0);
        pixels.Freeze();
        Assert.AreEqual("NBGR", Quadrants(pixels));
        CollectionAssert.AreEqual(input, File.ReadAllBytes(file.FullPath));
        input[^1] ^= 1;
        File.WriteAllBytes(file.FullPath, input);
        File.SetLastWriteTimeUtc(file.FullPath, new(file.ModifiedTicks, DateTimeKind.Utc));
        var stale = Path.Combine(ws.Root, "stale.jpg");
        await Assert.ThrowsAsync<IOException>(() => Export(stale));
        Assert.IsFalse(File.Exists(stale));
        Assert.IsEmpty(Directory.EnumerateFiles(ws.Root, "*.tmp"));
    }

    [TestMethod]
    [DataRow(1, "RGBN")]
    [DataRow(2, "GRNB")]
    [DataRow(3, "NBGR")]
    [DataRow(4, "BNRG")]
    [DataRow(5, "RBGN")]
    [DataRow(6, "BRNG")]
    [DataRow(7, "NGBR")]
    [DataRow(8, "GNRB")]
    public async Task FullAndThumbnailApplyOrientationExactlyOnce(int orientation, string expected)
    {
        using var ws = new TestWorkspace();
        var source = await RawDevelopDecoder.SelectAsync(Photo(Fixture(ws, (ushort)orientation)));
        foreach (int edge in new[] { 0, 32 })
        foreach (int bits in new[] { 8, 16 })
        {
            var frame = await source.DecodeAsync(maxEdge: edge, bitsPerChannel: bits);
            Assert.AreEqual(orientation, frame.Orientation);
            Assert.AreEqual(orientation >= 5 ? 96 : 128, frame.SourceWidth);
            Assert.AreEqual(orientation >= 5 ? 128 : 96, frame.SourceHeight);
            Assert.AreEqual(frame.SourceWidth / (edge == 0 ? 1 : 4), frame.Image.PixelWidth);
            Assert.AreEqual(frame.SourceHeight / (edge == 0 ? 1 : 4), frame.Image.PixelHeight);
            Assert.AreEqual(bits == 8 ? PixelFormats.Rgb24 : PixelFormats.Rgb48, frame.Image.Format);
            Assert.AreEqual(expected, Quadrants(frame.Image));
        }
    }

    [TestMethod]
    public async Task EightAndSixteenBitSrgbMatchAndPreserveRealLowBits()
    {
        using var ws = new TestWorkspace();
        var source = await RawDevelopDecoder.SelectAsync(Photo(Fixture(ws)));
        var eight = await source.DecodeAsync();
        var sixteen = await source.DecodeAsync(bitsPerChannel: 16);
        Assert.AreEqual(PixelFormats.Rgb48, sixteen.Image.Format);
        Assert.AreEqual("RGBN", Quadrants(sixteen.Image));
        int gray = (72 * 128 + 96) * 3;
        byte[] rgb = Bytes(eight.Image), high = Bytes(sixteen.Image);
        // Linear 640/4095 gives ~40 in 8 bits. The sRGB transfer produces ~110.
        Assert.AreEqual(110d, rgb[gray], 3);
        Assert.AreEqual((double)rgb[gray], BitConverter.ToUInt16(high, 2 * gray) / 257d, 1);
        Assert.AreNotEqual(high[2 * gray], high[2 * gray + 1]);
        var small = await source.DecodeAsync(37, 16);
        Assert.AreEqual(PixelFormats.Rgb48, small.Image.Format);
        Assert.AreEqual(37, small.Image.PixelWidth);
        Assert.AreEqual("RGBN", Quadrants(small.Image));
        byte[] scaled = Bytes(small.Image);
        int pixel = (21 * 37 + 27) * 6;
        Assert.AreNotEqual(scaled[pixel], scaled[pixel + 1]);
        Assert.AreEqual((double)BitConverter.ToUInt16(high, gray * 2), BitConverter.ToUInt16(scaled, pixel), 100);
        Assert.AreEqual(128, (await source.DecodeAsync(512)).Image.PixelWidth);
        Assert.AreEqual(1, (await source.DecodeAsync(1)).Image.PixelHeight);
    }

    [STATestMethod]
    public void DispatcherProgressCoalescerQueuesOneCallbackAndDeliversLatestValue()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var received = new List<int>();
        using var progress = new DispatcherProgressCoalescer<int>(dispatcher, received.Add);
        Task.Run(() =>
        {
            for (int value = 0; value < 1000; value++) progress.Report(value);
        }).GetAwaiter().GetResult();

        dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));

        CollectionAssert.AreEqual(new[] { 999 }, received);
    }

    [TestMethod]
    public void RawProgressThrottleCoalescesFrequentReportsButAllowsForcedStageChanges()
    {
        int reports = 0;
        var throttle = new RawProgressThrottle(() => reports++, TimeSpan.FromMilliseconds(25));

        throttle.Report();
        throttle.Report();
        Assert.AreEqual(1, reports);
        throttle.Report(force: true);
        Assert.AreEqual(2, reports);
        Thread.Sleep(35);
        throttle.Report();
        Assert.AreEqual(3, reports);
    }

    [TestMethod]
    public async Task FrozenPixelsSurviveRepeatedNativeDisposalAndExclusiveReopen()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "plain.dng");
        SyntheticDng.Write(path);
        byte[] digest = SHA256.HashData(File.ReadAllBytes(path));
        var source = await RawDevelopDecoder.SelectAsync(Photo(path));
        var first = await source.DecodeAsync();
        byte[] pixels = Bytes(first.Image);
        for (int i = 0; i < 8; i++)
        {
            var next = await source.DecodeAsync();
            CollectionAssert.AreEqual(pixels, Bytes(next.Image));
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            CollectionAssert.AreEqual(digest, SHA256.HashData(exclusive));
        }
        File.Move(path, path + ".moved");
        CollectionAssert.AreEqual(pixels, await Task.Run(() => Bytes(first.Image)));
        Assert.HasCount(1, Directory.GetFiles(ws.Root));
        await Assert.ThrowsAsync<IOException>(() => source.DecodeAsync());
    }

    [TestMethod]
    public async Task RejectsStaleSelectionAndSameLengthSameTimestampChanges()
    {
        using var ws = new TestWorkspace();
        string path = Fixture(ws);
        var file = Photo(path);
        await Assert.ThrowsAsync<IOException>(() => RawDevelopDecoder.SelectAsync(file with { Length = file.Length + 1 }));
        await Assert.ThrowsAsync<IOException>(() => RawDevelopDecoder.SelectAsync(file with { ModifiedTicks = 0 }));
        var source = await RawDevelopDecoder.SelectAsync(file);
        await source.DecodeAsync(32);
        byte[] data = File.ReadAllBytes(path);
        data[^4] ^= 1;
        File.WriteAllBytes(path, data);
        File.SetLastWriteTimeUtc(path, new(file.ModifiedTicks, DateTimeKind.Utc));
        Assert.AreEqual(file, Photo(path));
        await Assert.ThrowsAsync<IOException>(() => source.DecodeAsync());
        var changed = await RawDevelopDecoder.SelectAsync(file);
        File.Move(path, path + ".old");
        File.WriteAllBytes(path, data);
        File.SetLastWriteTimeUtc(path, new(file.ModifiedTicks, DateTimeKind.Utc));
        await Assert.ThrowsAsync<IOException>(() => changed.DecodeAsync(32));
    }

    [TestMethod]
    public async Task RejectsUnsafeOrImplicitPathsBeforeOpening()
    {
        using var ws = new TestWorkspace();
        var file = Photo(Fixture(ws));
        foreach (string path in new[] { file.Name, @"\\?\" + file.FullPath, @"\\server\share\x.dng",
                 Path.Combine(ws.Root, ".", file.Name), Path.Combine(ws.Root, "NUL.dng"),
                 file.FullPath + ":stream.dng", file.FullPath + ".jpg", ws.Root + @"\..\x.dng" })
            await Assert.ThrowsAsync<ArgumentException>(() => RawDevelopDecoder.SelectAsync(file with { FullPath = path }));
    }

    [TestMethod]
    public async Task InvalidContentNeverFallsBackAndDoesNotBlockRetry()
    {
        using var ws = new TestWorkspace();
        string path = ws.CreateFile("broken.dng", new byte[2048]);
        var invalid = await RawDevelopDecoder.SelectAsync(Photo(path));
        await Assert.ThrowsAsync<InvalidDataException>(() => invalid.DecodeAsync());
        SyntheticDng.Write(path);
        var valid = await RawDevelopDecoder.SelectAsync(Photo(path));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => valid.DecodeAsync(-1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => valid.DecodeAsync(0, 12));
        Assert.IsTrue((await valid.DecodeAsync()).Image.IsFrozen);
    }

    [TestMethod]
    public async Task TruncatedDngWithIntactHeaderCannotProducePartialPixels()
    {
        using var ws = new TestWorkspace();
        string path = Fixture(ws);
        using (var file = File.OpenWrite(path)) file.SetLength(file.Length / 2);
        var source = await RawDevelopDecoder.SelectAsync(Photo(path));
        // Wrapper 1.0.2.3 reports unexpected EOF during Unpack as an I/O error.
        await Assert.ThrowsAsync<IOException>(() => source.DecodeAsync(32));
        await Assert.ThrowsAsync<IOException>(() => source.DecodeAsync());
        using var reopened = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    [TestMethod]
    public async Task CancellationAndSourceReadLockAreScopedToTheDecode()
    {
        using var ws = new TestWorkspace();
        var file = Photo(Fixture(ws));
        using var cancel = new CancellationTokenSource();
        var source = await RawDevelopDecoder.SelectAsync(file);
        bool blocked = false;
        void DuringDecode()
        {
            try { using var writer = File.Open(file.FullPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); }
            catch (IOException) { blocked = true; }
            cancel.Cancel();
        }
        await Assert.ThrowsAsync<OperationCanceledException>(() => source.DecodeCoreAsync(0, 8, cancel.Token, afterUnpack: DuringDecode));
        Assert.IsTrue(blocked);
        await Assert.ThrowsAsync<OperationCanceledException>(() => source.DecodeAsync(token: cancel.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => RawDevelopDecoder.SelectAsync(file, cancel.Token));
        Assert.AreEqual("RGBN", Quadrants((await source.DecodeAsync()).Image));
    }

    [TestMethod]
    public async Task NativeProgressCancellationAndWaitingCancellationReleaseTheWorker()
    {
        using var ws = new TestWorkspace();
        string path = Fixture(ws);
        var source = await RawDevelopDecoder.SelectAsync(Photo(path));
        using var processing = new CancellationTokenSource();
        using var queued = new CancellationTokenSource();
        using var ready = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        void Pause()
        {
            ready.Set();
            if (!resume.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
        }
        var first = source.DecodeCoreAsync(0, 16, processing.Token, afterUnpack: Pause, onProgress: processing.Cancel);
        try
        {
            Assert.IsTrue(ready.Wait(TimeSpan.FromSeconds(5)));
            var second = source.DecodeAsync(32, token: queued.Token);
            var review = RawImageDecoder.DecodeAsync(Photo(path), 32, 32, false, queued.Token);
            Assert.IsFalse(review.IsCompleted);
            queued.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => review.WaitAsync(TimeSpan.FromSeconds(3)));
            await Assert.ThrowsAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally { resume.Set(); }
        await Assert.ThrowsAsync<OperationCanceledException>(() => first);
        Assert.IsTrue(processing.IsCancellationRequested);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
        Assert.AreEqual("RGBN", Quadrants((await source.DecodeAsync(37)).Image));
    }

    [TestMethod]
    public async Task JunctionToTheSameSourceIsRejectedAtSelectionAndDecode()
    {
        using var ws = new TestWorkspace();
        string actual = Directory.CreateDirectory(Path.Combine(ws.Root, "actual")).FullName;
        string file = Path.Combine(actual, "image.dng");
        SyntheticDng.Write(file);
        var photo = Photo(file);
        var selected = await RawDevelopDecoder.SelectAsync(photo);
        string renamed = actual + ".saved";
        Directory.Move(actual, renamed);
        CreateJunction(actual, renamed);
        try
        {
            await Assert.ThrowsAsync<IOException>(() => RawDevelopDecoder.SelectAsync(photo));
            await Assert.ThrowsAsync<IOException>(() => selected.DecodeAsync());
        }
        finally { Directory.Delete(actual); }
    }

    // Same temporary junction fixture as KeptRawReparseTests.
    private static void CreateJunction(string path, string target)
    {
        Directory.CreateDirectory(path);
        using var handle = CreateFileW(path, 0x40000000, FileShare.None, IntPtr.Zero, FileMode.Open, 0x02200000, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception();
        byte[] name = Encoding.Unicode.GetBytes(@"\??\" + target);
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write(0xA0000003u); // IO_REPARSE_TAG_MOUNT_POINT
        writer.Write((ushort)(name.Length + 12));
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)name.Length);
        writer.Write((ushort)(name.Length + 2));
        writer.Write((ushort)0);
        writer.Write(name);
        writer.Write(0);
        if (!DeviceIoControl(handle, 0x900A4, data.ToArray(), (int)data.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
            throw new Win32Exception();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] data, int size,
        IntPtr output, int outputSize, out int count, IntPtr overlapped);
}
