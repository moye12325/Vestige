using Vestige.Library;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

internal static class FrameMark
{
    public static BitmapSource Load(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Ui.Text("请选择 PNG 签名或标识。"));
        using var stream = File.OpenRead(path);
        return Decode(stream);
    }

    public static BitmapSource Decode(Stream stream)
    {
        if (stream.Length > 16 * 1024 * 1024) throw new InvalidDataException(Ui.Text("PNG 文件不能超过 16 MB。"));
        var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
        var frame = decoder.Frames[0];
        if ((long)frame.PixelWidth * frame.PixelHeight > 16_000_000)
            throw new InvalidDataException(Ui.Text("PNG 图片不能超过 1600 万像素。"));
        var mark = new WriteableBitmap(FrameEffects.Reduce(frame, 2048));
        mark.Freeze();
        return mark;
    }

    public static void SaveNew(string path, BitmapSource mark)
    {
        if (!string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Ui.Text("请将签名保存为 .png 文件。"));
        WriteNew(path, Encode(mark));
    }

    internal static void WriteNew(string path, byte[] bytes)
    {
        string pending = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".vestige-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(pending, path, overwrite: false);
            created = false;
        }
        finally
        {
            if (created) File.Delete(pending);
        }
    }

    public static byte[] Encode(BitmapSource mark)
    {
        using var output = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(mark));
        encoder.Save(output);
        return output.ToArray();
    }
}

// Store the mark with the preset. Never reopen an arbitrary file path from a saved style.
internal sealed class FramePresets(string path)
{
    private sealed record Entry(FrameStyle Style, byte[]? Png);
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };

    private Dictionary<string, Entry> Read()
    {
        if (!File.Exists(path)) return new(StringComparer.OrdinalIgnoreCase);
        using var stream = File.OpenRead(path);
        var entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(stream, Options)
            ?? throw new InvalidDataException(Ui.Text("无法读取个人预设。"));
        return new(entries, StringComparer.OrdinalIgnoreCase);
    }

    public string[] Names => Read().Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    public FrameStyle Get(string name)
    {
        var entry = Read()[name];
        if (entry?.Style is not { } style || !Enum.IsDefined(style.Template) || !Enum.IsDefined(style.Paper)
            || !Enum.IsDefined(style.TopLeft) || !Enum.IsDefined(style.TopCenter) || !Enum.IsDefined(style.TopRight)
            || !Enum.IsDefined(style.BottomLeft) || !Enum.IsDefined(style.BottomCenter) || !Enum.IsDefined(style.BottomRight)
            || !Enum.IsDefined(style.Badge) || style.Corner is < 0 or > 12 || style.Lift is < 0 or > 10
            || !Enum.IsDefined(style.MarkInk) || style.MarkScale is < 50 or > 175
            || !Enum.IsDefined(style.Ratio) || style.Border is < 0 or > 25 || style.BottomBorder is < 0 or > 35 || style.Blur is < 1 or > 10
            || style.Font is null || style.Title is null || style.Signature is null)
            throw new InvalidDataException(Ui.Text("预设内容无效，请重新保存。"));
        if (entry.Png is null) return style;
        using var stream = new MemoryStream(entry.Png);
        return style with { Mark = FrameMark.Decode(stream) };
    }

    public void Save(string name, FrameStyle style)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException(Ui.Text("请填写预设名称。"));
        var entry = new Entry(style with { Number = 1 }, style.Mark is null ? null : FrameMark.Encode(style.Mark));
        Change(entries => entries[name.Trim()] = entry);
    }

    public void Delete(string name) => Change(entries => entries.Remove(name));

    internal static void MergeMissing(string localPath, string importedPath)
    {
        var local = new FramePresets(localPath);
        var incoming = new FramePresets(importedPath).Read();
        local.Change(entries =>
        {
            foreach (var pair in incoming)
                if (!entries.ContainsKey(pair.Key)) entries.Add(pair.Key, pair.Value);
        });
    }

    private void Change(Action<Dictionary<string, Entry>> edit)
    {
        using var dataLock = VestigeDataLock.Acquire(Path.GetDirectoryName(Path.GetFullPath(path))!);
        lock (Gate)
        {
            var entries = Read();
            edit(entries);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string staged = path + $".{Guid.NewGuid():N}.tmp";
            try
            {
                using (var file = File.Create(staged)) JsonSerializer.Serialize(file, entries, Options);
                File.Move(staged, path, overwrite: true);
            }
            finally { File.Delete(staged); }
        }
    }
}
