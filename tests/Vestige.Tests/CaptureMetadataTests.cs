using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class CaptureMetadataTests
{
    private static PhotoFile Photo(string path)
    {
        var f = new FileInfo(path);
        return new(f.Name, f.FullName, f.Length, f.LastWriteTimeUtc.Ticks);
    }

    private static void TaggedRaw(string path)
    {
        SyntheticDng.Write(path);
        byte[] original = File.ReadAllBytes(path);
        int count = BitConverter.ToUInt16(original, 8), end = 10 + count * 12;
        // Insert an EXIF-pointer entry; relocate the old IFD payload and raw strip by 12 bytes.
        var data = new byte[original.Length + 12];
        original.AsSpan(0, end).CopyTo(data);
        BitConverter.TryWriteBytes(data.AsSpan(8), (ushort)(count + 1));
        original.AsSpan(end).CopyTo(data.AsSpan(end + 12));
        for (int i = 10; i < end; i += 12)
        {
            int tag = BitConverter.ToUInt16(data, i), type = BitConverter.ToUInt16(data, i + 2);
            uint n = BitConverter.ToUInt32(data, i + 4);
            if (tag == 273 || n * (type is 3 ? 2 : type is 4 ? 4 : type is 10 ? 8 : 1) > 4)
                BitConverter.TryWriteBytes(data.AsSpan(i + 8), BitConverter.ToUInt32(data, i + 8) + 12);
        }
        using var stream = new MemoryStream();
        stream.Write(data);
        int exif = (int)stream.Position;
        var entries = new List<(ushort Tag, ushort Type, uint Count, byte[] Bytes)>
        {
            (33434, 5, 1, BitConverter.GetBytes(1u).Concat(BitConverter.GetBytes(500u)).ToArray()),
            (33437, 5, 1, BitConverter.GetBytes(28u).Concat(BitConverter.GetBytes(10u)).ToArray()),
            (34855, 3, 1, BitConverter.GetBytes((ushort)800)),
            (36867, 2, 20, Encoding.ASCII.GetBytes("2023:06:17 12:34:56\0")),
            (37386, 5, 1, BitConverter.GetBytes(55u).Concat(BitConverter.GetBytes(1u)).ToArray()),
            (42033, 2, 15, Encoding.ASCII.GetBytes("PRIVATE-SERIAL\0")),
            (42036, 2, 10, Encoding.ASCII.GetBytes("Lens 55mm\0"))
        };
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write((ushort)entries.Count);
        int offset = exif + 2 + entries.Count * 12 + 4;
        foreach (var e in entries)
        {
            writer.Write(e.Tag); writer.Write(e.Type); writer.Write(e.Count);
            if (e.Bytes.Length > 4) { writer.Write(offset); offset += e.Bytes.Length; }
            else { writer.Write(e.Bytes); writer.Write(new byte[4 - e.Bytes.Length]); }
        }
        writer.Write(0u);
        foreach (var e in entries.Where(e => e.Bytes.Length > 4)) writer.Write(e.Bytes);
        stream.Position = end;
        writer.Write((ushort)34665); writer.Write((ushort)4); writer.Write(1u); writer.Write(exif);
        File.WriteAllBytes(path, stream.ToArray());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RawDevelopmentAndFramingPreserveRealCaptureFields(bool jpeg)
    {
        using var ws = new TestWorkspace();
        string input = Path.Combine(ws.Root, "source.dng");
        TaggedRaw(input);
        var original = File.ReadAllBytes(input);
        var raw = await RawDevelopDecoder.SelectAsync(Photo(input));
        var preview = await raw.DecodeAsync(32, 16);
        string path = Path.Combine(ws.Root, "edit" + (jpeg ? ".jpg" : ".png"));
        await DevelopExport.SaveRawAsync(raw, new(), path, preview.SourceWidth, preview.SourceHeight, default);
        foreach (var result in new[] { path, await FrameExport.SaveAsync(Photo(path), new(Border: 8, BottomBorder: 14), ws.Root, default, jpeg: jpeg) })
        {
            var photo = FramePhoto.Load(Photo(result));
            Assert.AreEqual("Vestige", photo.Make);
            // LibRaw normalizes the unknown synthetic DNG model to eight characters.
            Assert.AreEqual("Syntheti", photo.Camera);
            Assert.AreEqual("Lens 55mm", photo.Lens);
            Assert.AreEqual("55 mm", photo.FocalLength);
            Assert.AreEqual("f/2.8", photo.Aperture);
            Assert.AreEqual("1/500 s", photo.Shutter);
            Assert.AreEqual("ISO 800", photo.Iso);
            Assert.AreEqual("2023.06.17", photo.CaptureDate);
            Assert.IsEmpty(FrameMetadata.Resolve(photo, FrameExamples.For(FrameTemplate.Camera)).Examples);
            Assert.DoesNotContain("PRIVATE-SERIAL", Encoding.UTF8.GetString(File.ReadAllBytes(result)));
            var frame = BitmapFrame.Create(new Uri(result), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            Assert.AreEqual(1, frame.ColorContexts?.Count);
            if (!jpeg)
            {
                Assert.AreEqual(PixelFormats.Rgb48, frame.Format);
                VerifyPngPacket(result, photo.Capture);
            }
        }
        CollectionAssert.AreEqual(original, File.ReadAllBytes(input));
    }

    [TestMethod]
    public async Task MissingRawTimestampDoesNotInventEpochDate()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "undated.dng");
        SyntheticDng.Write(path);
        var raw = await RawDevelopDecoder.SelectAsync(Photo(path));
        var frame = await raw.DecodeAsync(32, 16);
        Assert.AreEqual("", frame.Capture.Timestamp);
    }

    [TestMethod]
    public void InvalidNativeRationalsDoNotWrapOrInventValues()
    {
        foreach (double value in new[] { double.NaN, double.PositiveInfinity, -1, 0, 1e-20, 1d / 4294967296 })
            Assert.AreEqual(0UL, CaptureMetadata.Pack(value), $"Invalid rational: {value}");
        Assert.AreEqual((500UL << 32) | 1, CaptureMetadata.Pack(.002));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task BatchRawExportKeepsCaptureFieldsWithoutPrivateData(bool jpeg)
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "batch.dng");
        TaggedRaw(path);
        var original = File.ReadAllBytes(path);
        var batch = new DevelopBatch(new DevelopArchive(ws.DatabasePath));
        string result = await batch.ExportAsync(Photo(path), ws.Root, default, jpeg: jpeg);
        var photo = FramePhoto.Load(Photo(result));
        Assert.AreEqual("Lens 55mm", photo.Lens);
        Assert.AreEqual("1/500 s", photo.Shutter);
        Assert.AreEqual("2023.06.17", photo.CaptureDate);
        Assert.DoesNotContain("PRIVATE-SERIAL", Encoding.UTF8.GetString(File.ReadAllBytes(result)));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
    }

    [TestMethod]
    public async Task HighIsoAndUnicodeSurviveBothContainersWithoutInventedFields()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        var photo = FramePhoto.Load(file);
        var capture = new CaptureMetadata("相机", "机身", "镜头 50mm", Iso: 102400);
        foreach (string extension in new[] { ".png", ".jpg" })
        {
            string path = Path.Combine(ws.Root, "unicode-" + extension[1..] + extension);
            await Task.Run(() => PhotoExport.Write(file, photo.Image, path, default, capture));
            var reread = FramePhoto.Load(Photo(path));
            Assert.AreEqual(capture, reread.Capture);
            Assert.AreEqual("", reread.Shutter);
            Assert.AreEqual("", reread.CaptureDate);
            if (extension == ".jpg")
            {
                var frame = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var metadata = (BitmapMetadata)frame.Metadata;
                Assert.AreEqual(capture.Make, metadata.GetQuery("/xmp/tiff:Make"));
                Assert.AreEqual(capture.Model, metadata.GetQuery("/xmp/tiff:Model"));
                Assert.AreEqual(capture.Lens, metadata.GetQuery("/xmp/aux:Lens"));
            }
        }
    }

    private static void InjectXmp(string path, string text, bool compressed = false)
    {
        byte[] png = File.ReadAllBytes(path);
        byte[] content = Encoding.UTF8.GetBytes(text);
        if (compressed)
        {
            using var buffer = new MemoryStream();
            using (var zip = new System.IO.Compression.ZLibStream(buffer, System.IO.Compression.CompressionLevel.Fastest, true))
                zip.Write(content);
            content = buffer.ToArray();
        }
        byte[] payload = Encoding.UTF8.GetBytes("XML:com.adobe.xmp\0")
            .Concat(new byte[] { compressed ? (byte)1 : (byte)0, 0, 0, 0 }).Concat(content).ToArray();
        using var output = File.Create(path);
        output.Write(png.AsSpan(0, png.Length - 12));
        Span<byte> number = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(number, payload.Length);
        output.Write(number);
        output.Write("iTXt"u8);
        output.Write(payload);
        uint crc = uint.MaxValue;
        foreach (byte b in "iTXt"u8.ToArray().Concat(payload))
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320u);
        }
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        output.Write(number);
        output.Write(png.AsSpan(png.Length - 12));
    }

    [TestMethod]
    [DataRow("<broken")]
    [DataRow("<!DOCTYPE x [<!ENTITY secret SYSTEM 'file:///C:/private.txt'>]><x>&secret;</x>")]
    [DataRow("oversized")]
    public async Task UntrustedOptionalPngXmpDoesNotBlockViewingOrInventMetadata(string xmp)
    {
        using var ws = new TestWorkspace();
        var source = FramingTests.Sample(ws);
        string path = Path.Combine(ws.Root, "untrusted.png");
        var photo = FramePhoto.Load(source);
        await Task.Run(() => PhotoExport.Write(source, photo.Image, path, default));
        InjectXmp(path, xmp == "oversized" ? new string('x', 65537) : xmp);
        var result = FramePhoto.Load(Photo(path));
        Assert.AreEqual(new CaptureMetadata(), result.Capture);
        Assert.AreEqual(photo.Width, result.Width);
        Assert.AreEqual(photo.Height, result.Height);
    }

    [TestMethod]
    public async Task PngInputReexportScrubsUnknownPrivateXmpAndStaleOrientation()
    {
        using var ws = new TestWorkspace();
        var source = FramingTests.Sample(ws);
        string path = Path.Combine(ws.Root, "external.png");
        var photo = FramePhoto.Load(source);
        await Task.Run(() => PhotoExport.Write(source, photo.Image, path, default));
        InjectXmp(path, """
            <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"
                xmlns:tiff="http://ns.adobe.com/tiff/1.0/" xmlns:exif="http://ns.adobe.com/exif/1.0/"
                xmlns:aux="http://ns.adobe.com/exif/1.0/aux/">
              <rdf:Description tiff:Model="External" tiff:Orientation="6" exif:GPSLatitude="PRIVATE-GPS"
                  aux:SerialNumber="PRIVATE-SERIAL" exif:FocalLength="1/0" exif:DateTimeOriginal="not-a-date" />
            </rdf:RDF>
            """);
        var loaded = FramePhoto.Load(Photo(path));
        Assert.AreEqual(new CaptureMetadata(Model: "External"), loaded.Capture);
        string result = await FrameExport.SaveAsync(Photo(path), new(Border: 8), ws.Root, default);
        string bytes = Encoding.UTF8.GetString(File.ReadAllBytes(result));
        Assert.DoesNotContain("PRIVATE-", bytes);
        Assert.DoesNotContain("Orientation", bytes);
        Assert.AreEqual(loaded.Capture, FramePhoto.Load(Photo(result)).Capture);
    }

    // Independent container/XML verification; do not round-trip only through our own reader.
    private static void VerifyPngPacket(string path, CaptureMetadata expected)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int at = 8, packets = 0;
        while (at < bytes.Length)
        {
            int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at, 4));
            string kind = Encoding.ASCII.GetString(bytes, at + 4, 4);
            uint crc = uint.MaxValue;
            foreach (byte b in bytes.AsSpan(at + 4, length + 4))
            {
                crc ^= b;
                for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320u);
            }
            Assert.AreEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at + 8 + length, 4)), ~crc);
            if (kind == "iTXt")
            {
                packets++;
                string packet = Encoding.UTF8.GetString(bytes, at + 8, length);
                StringAssert.StartsWith(packet, "XML:com.adobe.xmp\0\0\0\0\0");
                var xml = System.Xml.Linq.XDocument.Parse(packet[22..]);
                System.Xml.Linq.XNamespace rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
                var description = xml.Descendants(rdf + "Description").Single();
                var attributes = description.Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => a.Name.LocalName).Order().ToArray();
                CollectionAssert.AreEqual(new[] { "DateTimeOriginal", "ExposureTime", "FNumber", "FocalLength", "Lens", "Make", "Model", "about" }.Order().ToArray(), attributes);
                System.Xml.Linq.XNamespace exif = "http://ns.adobe.com/exif/1.0/";
                Assert.AreEqual("1/500", (string?)description.Attribute(exif + "ExposureTime"));
                Assert.AreEqual(expected.Timestamp[..10].Replace(':', '-') + "T" + expected.Timestamp[11..], (string?)description.Attribute(exif + "DateTimeOriginal"));
                Assert.AreEqual("800", description.Element(exif + "ISOSpeedRatings")?.Element(rdf + "Seq")?.Element(rdf + "li")?.Value);
            }
            at += length + 12;
        }
        Assert.AreEqual(bytes.Length, at);
        Assert.AreEqual(1, packets);
    }

    [TestMethod]
    public async Task PngPacketReaderRequiresSignatureAndRestoresStreamPosition()
    {
        using var ws = new TestWorkspace();
        var source = FramingTests.Sample(ws);
        string path = Path.Combine(ws.Root, "packet.png");
        await Task.Run(() => PhotoExport.Write(source, FramePhoto.Load(source).Image, path, default,
            new CaptureMetadata(Model: "Packet Camera")));
        var bytes = File.ReadAllBytes(path);
        using var input = new MemoryStream(bytes);
        input.Position = 3;
        Assert.AreEqual("Packet Camera", CaptureMetadata.ReadPng(input).Model);
        Assert.AreEqual(3L, input.Position);
        bytes[0] = 0;
        input.Position = 3;
        Assert.AreEqual(new CaptureMetadata(), CaptureMetadata.ReadPng(input));
        Assert.AreEqual(3L, input.Position);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public async Task PngPacketReadSupportsCompressionAndBoundsDecodedText(bool compressed, bool oversized)
    {
        using var ws = new TestWorkspace();
        var source = FramingTests.Sample(ws);
        string path = Path.Combine(ws.Root, "packet.png");
        await Task.Run(() => PhotoExport.Write(source, FramePhoto.Load(source).Image, path, default));
        const string xmp = """
            <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#" xmlns:tiff="http://ns.adobe.com/tiff/1.0/">
              <rdf:Description tiff:Model="相机" />
            </rdf:RDF>
            """;
        InjectXmp(path, oversized ? new string(' ', 70000) + xmp : xmp, compressed);
        using var input = File.OpenRead(path);
        Assert.AreEqual(oversized ? new CaptureMetadata() : new CaptureMetadata(Model: "相机"), CaptureMetadata.ReadPng(input));
        Assert.AreEqual(0L, input.Position);
    }

    [TestMethod]
    public async Task PngPacketWithInvalidCrcIsIgnored()
    {
        using var ws = new TestWorkspace();
        var source = FramingTests.Sample(ws);
        string path = Path.Combine(ws.Root, "packet.png");
        await Task.Run(() => PhotoExport.Write(source, FramePhoto.Load(source).Image, path, default,
            new CaptureMetadata(Model: "Packet Camera")));
        var bytes = File.ReadAllBytes(path);
        bytes[^13] ^= 1; // XMP chunk CRC immediately before IEND.
        using var input = new MemoryStream(bytes);
        Assert.AreEqual(new CaptureMetadata(), CaptureMetadata.ReadPng(input));
        Assert.AreEqual(0L, input.Position);
    }
}
