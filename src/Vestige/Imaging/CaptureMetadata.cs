using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace Vestige.Imaging;

// An allowlist, not a copy of the source metadata. Never retain location, serials,
// maker notes, thumbnails, source paths, user comments or pre-render orientation.
internal sealed record CaptureMetadata(string Make = "", string Model = "", string Lens = "",
    ulong FocalLength = 0, ulong Aperture = 0, ulong Exposure = 0, uint Iso = 0, string Timestamp = "")
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Tiff = "http://ns.adobe.com/tiff/1.0/";
    private static readonly XNamespace Exif = "http://ns.adobe.com/exif/1.0/";
    private static readonly XNamespace Aux = "http://ns.adobe.com/exif/1.0/aux/";
    private const int MaxXmp = 65536;

    internal static string Clean(string? value) => new((value ?? "").Trim('\0', ' ').ReplaceLineEndings(" ")
        .Where(c => XmlConvert.IsXmlChar(c) && !char.IsControl(c)).Take(256).ToArray());

    private static object? Query(BitmapMetadata? metadata, string query)
    {
        try { return metadata?.GetQuery(query); }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException)
        { return null; }
    }

    internal static CaptureMetadata ReadPng(Stream input)
    {
        if (!input.CanSeek) return new();
        long origin = input.Position;
        try
        {
            input.Position = 0;
            byte[] header = new byte[8];
            if (input.Length < 8) return new();
            input.ReadExactly(header);
            if (!header.AsSpan().SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return new();
            while (input.Position <= input.Length - 12)
            {
                input.ReadExactly(header);
                uint length = BinaryPrimitives.ReadUInt32BigEndian(header);
                string kind = Encoding.ASCII.GetString(header, 4, 4);
                long payload = input.Position;
                if (length > input.Length - payload - 4) return new();
                if (kind == "IEND") return new();
                if (kind == "iTXt" && length <= MaxXmp + 1024)
                {
                    byte[] chunk = new byte[checked((int)length + 4)];
                    input.ReadExactly(chunk);
                    uint crc = uint.MaxValue;
                    foreach (byte b in header.AsSpan(4).ToArray().Concat(chunk.AsSpan(0, (int)length).ToArray()))
                    {
                        crc ^= b;
                        for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ (0xedb88320u & (uint)-(int)(crc & 1));
                    }
                    if (BinaryPrimitives.ReadUInt32BigEndian(chunk.AsSpan((int)length)) != ~crc) return new();
                    int zero = chunk.AsSpan(0, (int)length).IndexOf((byte)0);
                    if (zero < 0 || Encoding.Latin1.GetString(chunk, 0, zero) != "XML:com.adobe.xmp" || zero + 5 > length)
                    { input.Position = payload + length + 4; continue; }
                    int at = zero + 1;
                    byte compressed = chunk[at++], method = chunk[at++];
                    int languageEnd = chunk.AsSpan(at, (int)length - at).IndexOf((byte)0);
                    if (languageEnd < 0) return new();
                    at += languageEnd + 1;
                    if (at >= length) return new();
                    int translatedEnd = chunk.AsSpan(at, (int)length - at).IndexOf((byte)0);
                    if (translatedEnd < 0) return new();
                    at += translatedEnd + 1;
                    using var text = new MemoryStream();
                    if (compressed == 0) text.Write(chunk, at, (int)length - at);
                    else if (compressed == 1 && method == 0)
                    {
                        using var compressedInput = new MemoryStream(chunk, at, (int)length - at);
                        using var inflater = new ZLibStream(compressedInput, CompressionMode.Decompress);
                        byte[] buffer = new byte[4096];
                        while (true)
                        {
                            int read = inflater.Read(buffer);
                            if (read == 0) break;
                            if (text.Length + read > MaxXmp) return new();
                            text.Write(buffer, 0, read);
                        }
                    }
                    else return new();
                    if (text.Length > MaxXmp) return new();
                    return FromXmp(new UTF8Encoding(false, true).GetString(text.ToArray()));
                }
                input.Position = payload + length + 4;
            }
            return new();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or DecoderFallbackException or OverflowException)
        { return new(); }
        finally { input.Position = origin; }
    }

    internal static CaptureMetadata Read(BitmapMetadata? metadata, bool png)
    {
        object? Tag(int id) => Query(metadata, $"/app1/ifd/exif/{{ushort={id}}}");
        ulong Ratio(int id) => Tag(id) is ulong value && (value >> 32) > 0 ? value : 0;
        string Text(int id) => Clean(Tag(id) as string);
        uint iso = Tag(34855) switch { ushort n => n, uint n => n, ushort[] a when a.Length > 0 => a[0], _ => 0 };
        if (iso == ushort.MaxValue && Tag(34867) is uint actual) iso = actual;
        string timestamp = Text(36867);
        if (timestamp.Length == 0) timestamp = Text(36868);
        if (timestamp.Length == 0) timestamp = Clean(Query(metadata, "/app1/ifd/{ushort=306}") as string);
        string Label(string exifQuery, string xmpQuery) => Clean(Query(metadata, xmpQuery) as string ?? Query(metadata, exifQuery) as string);
        return new(Label("/app1/ifd/{ushort=271}", "/xmp/tiff:Make"),
            Label("/app1/ifd/{ushort=272}", "/xmp/tiff:Model"), Label("/app1/ifd/exif/{ushort=42036}", "/xmp/aux:Lens"),
            Ratio(37386), Ratio(33437), Ratio(33434), iso, ValidTimestamp(timestamp));
    }

    internal static ulong Pack(double value)
    {
        if (!double.IsFinite(value) || value < 1d / uint.MaxValue || value > uint.MaxValue) return 0;
        // Recover common reciprocal shutter speeds from the native float/TimeSpan.
        if (value < 1 && Math.Abs(1 / value - Math.Round(1 / value)) < .01)
            return ((ulong)Math.Round(1 / value) << 32) | 1;
        uint denominator = (uint)Math.Min(1000000, Math.Floor(uint.MaxValue / value));
        uint numerator = (uint)Math.Round(value * denominator);
        if (numerator == 0) return 0;
        uint a = numerator, b = denominator;
        while (b != 0) (a, b) = (b, a % b);
        return ((ulong)(denominator / a) << 32) | (numerator / a);
    }

    private static string ValidTimestamp(string value) =>
        DateTime.TryParseExact(value, "yyyy:MM:dd HH:mm:ss", Invariant, DateTimeStyles.None, out var date) && date.Year > 1900
            ? value : "";

    internal FramePhoto Apply(FramePhoto photo)
    {
        static string Number(double n) => n.ToString("0.##", Invariant);
        static string Ratio(ulong value, Func<double, string> format) => (value >> 32) == 0 || (uint)value == 0
            ? "" : format((uint)value / (double)(value >> 32));
        string shutter = Ratio(Exposure, n => n < 1 && Math.Abs(1 / n - Math.Round(1 / n)) < .01
            ? "1/" + Number(1 / n) + " s" : n.ToString("0.######", Invariant) + " s");
        return photo with { Make = Make, Camera = Model, Lens = Lens,
            FocalLength = Ratio(FocalLength, n => Number(n) + " mm"), Aperture = Ratio(Aperture, n => "f/" + Number(n)),
            Shutter = shutter, Iso = Iso > 0 ? $"ISO {Iso}" : "",
            CaptureDate = Timestamp.Length >= 10 ? Timestamp[..10].Replace(':', '.') : "", Capture = this };
    }

    internal BitmapMetadata? ToJpeg()
    {
        if (this == new CaptureMetadata()) return null;
        var metadata = new BitmapMetadata("jpg");
        void Set(string query, string value) { if (value.Length > 0) metadata.SetQuery(query, value); }
        void Ratio(int tag, ulong value) { if ((value >> 32) > 0 && (uint)value > 0) metadata.SetQuery($"/app1/ifd/exif/{{ushort={tag}}}", value); }
        // EXIF's camera/lens strings are ASCII; WIC otherwise uses the OS ANSI
        // code page and replaces Unicode with '?' on English Windows.
        void Label(string exifQuery, string xmpQuery, string value)
        {
            Set(value.Any(c => c > 127) ? xmpQuery : exifQuery, value);
        }
        Label("/app1/ifd/{ushort=271}", "/xmp/tiff:Make", Make);
        Label("/app1/ifd/{ushort=272}", "/xmp/tiff:Model", Model);
        Label("/app1/ifd/exif/{ushort=42036}", "/xmp/aux:Lens", Lens);
        Set("/app1/ifd/exif/{ushort=36867}", Timestamp);
        Ratio(37386, FocalLength); Ratio(33437, Aperture); Ratio(33434, Exposure);
        if (Iso > 0) metadata.SetQuery("/app1/ifd/exif/{ushort=34855}", (ushort)Math.Min(ushort.MaxValue, Iso));
        if (Iso > ushort.MaxValue)
        {
            metadata.SetQuery("/app1/ifd/exif/{ushort=34864}", (ushort)3);
            metadata.SetQuery("/app1/ifd/exif/{ushort=34867}", Iso);
        }
        return metadata;
    }

    private string ToXmp()
    {
        var description = new XElement(Rdf + "Description", new XAttribute(Rdf + "about", ""),
            new XAttribute(XNamespace.Xmlns + "tiff", Tiff), new XAttribute(XNamespace.Xmlns + "exif", Exif),
            new XAttribute(XNamespace.Xmlns + "aux", Aux));
        void Text(XName name, string value) { if (value.Length > 0) description.Add(new XAttribute(name, value)); }
        void Ratio(XName name, ulong value) { if ((value >> 32) > 0 && (uint)value > 0) Text(name, $"{(uint)value}/{value >> 32}"); }
        Text(Tiff + "Make", Make); Text(Tiff + "Model", Model); Text(Aux + "Lens", Lens);
        Ratio(Exif + "FocalLength", FocalLength); Ratio(Exif + "FNumber", Aperture); Ratio(Exif + "ExposureTime", Exposure);
        if (Iso > 0) description.Add(new XElement(Exif + "ISOSpeedRatings", new XElement(Rdf + "Seq", new XElement(Rdf + "li", Iso))));
        if (Timestamp.Length > 0) Text(Exif + "DateTimeOriginal", Timestamp[..10].Replace(':', '-') + "T" + Timestamp[11..]);
        return new XElement(XName.Get("xmpmeta", "adobe:ns:meta/"), new XAttribute(XNamespace.Xmlns + "x", "adobe:ns:meta/"),
            new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf), description)).ToString(SaveOptions.DisableFormatting);
    }

    private static CaptureMetadata FromXmp(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings
                { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxXmp });
            var xml = XDocument.Load(reader);
            var descriptions = xml.Descendants(Rdf + "Description").ToArray();
            string Value(XName name) => Clean(descriptions.Select(d => (string?)d.Attribute(name) ??
                (string?)d.Element(name)?.Element(Rdf + "Seq")?.Element(Rdf + "li") ?? (string?)d.Element(name)).FirstOrDefault(v => v != null));
            ulong Ratio(XName name)
            {
                string[] parts = Value(name).Split('/');
                if (parts.Length == 2 && uint.TryParse(parts[0], out uint n) && uint.TryParse(parts[1], out uint d) && d > 0)
                    return ((ulong)d << 32) | n;
                return double.TryParse(Value(name), NumberStyles.Float, Invariant, out var value) ? Pack(value) : 0;
            }
            uint.TryParse(Value(Exif + "ISOSpeedRatings"), out uint iso);
            string stamp = Value(Exif + "DateTimeOriginal");
            string timestamp = stamp.Length == 19 ? ValidTimestamp(stamp[..10].Replace('-', ':') + " " + stamp[11..]) : "";
            return new(Value(Tiff + "Make"), Value(Tiff + "Model"), Value(Aux + "Lens"),
                Ratio(Exif + "FocalLength"), Ratio(Exif + "FNumber"), Ratio(Exif + "ExposureTime"), iso, timestamp);
        }
        catch (XmlException) { return new(); } // Malformed optional metadata must not block photo viewing.
    }

    // WIC's PNG encoder does not write XMP. Append an uncompressed, UTF-8 iTXt
    // packet before IEND; no pixel data, ICC bytes or IDAT chunks are rewritten.
    internal void WritePng(FileStream output)
    {
        if (this == new CaptureMetadata()) return;
        byte[] end = new byte[12];
        output.Position = output.Length - 12;
        output.ReadExactly(end);
        if (!end.AsSpan().SequenceEqual(new byte[] { 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130 }))
            throw new InvalidDataException(Ui.Text("PNG 缺少结束标记，无法保存拍摄信息。"));
        byte[] data = Encoding.UTF8.GetBytes("iTXtXML:com.adobe.xmp\0\0\0\0\0" + ToXmp());
        uint crc = uint.MaxValue;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ (0xedb88320u & (uint)-(int)(crc & 1));
        }
        output.Position -= 12;
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, (uint)data.Length - 4);
        output.Write(number); output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        output.Write(number); output.Write(end);
    }
}
