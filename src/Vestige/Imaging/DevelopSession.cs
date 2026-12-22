using System.Buffers;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

internal sealed class DevelopSession
{
    private readonly List<DevelopSettings> undo = new(), redo = new();
    private DevelopSettings? before;
    public DevelopSettings Current { get; private set; } = new();
    internal IReadOnlyList<DevelopSettings> History => undo;
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    internal sealed record State(DevelopSettings Current, DevelopSettings[] Undo, DevelopSettings[] Redo, DevelopSettings[] Snapshots);
    internal State Capture(IEnumerable<DevelopSettings> snapshots) => new(Current, [.. undo], [.. redo], [.. snapshots]);

    internal void Restore(State state)
    {
        before = null;
        Current = state.Current;
        undo.Clear(); redo.Clear();
        undo.AddRange(state.Undo);
        redo.AddRange(state.Redo);
    }

    public void BeginGesture() => before ??= Current;

    public void EndGesture()
    {
        if (before != null && before != Current) Push(before);
        before = null;
    }

    private void Push(DevelopSettings value)
    {
        if (undo.Count == 100) undo.RemoveAt(0);
        undo.Add(value);
        redo.Clear();
    }

    public void Set(DevelopSettings value)
    {
        value.Validate();
        if (Current == value) return;
        if (before == null) Push(Current);
        Current = value;
    }

    public void Undo() => Move(undo, redo);
    public void Redo() => Move(redo, undo);
    private void Move(List<DevelopSettings> source, List<DevelopSettings> destination)
    {
        EndGesture();
        if (source.Count == 0) return;
        destination.Add(Current);
        Current = source[^1];
        source.RemoveAt(source.Count - 1);
    }
}

internal sealed partial record DevelopHistogram(int[] Red, int[] Green, int[] Blue,
    int BlackCount, int WhiteCount, BitmapSource Clipping)
{
    public static DevelopHistogram Measure(BitmapSource image, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var source = image.Format == PixelFormats.Bgr24 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        int[] red = new int[256], green = new int[256], blue = new int[256];
        // A single byte per proof pixel keeps the warning out of the photo and the export pipeline.
        var map = new byte[checked(source.PixelWidth * source.PixelHeight)];
        int black = 0, white = 0, offset = 0;
        int[] luma = new int[256], chroma = new int[256], peak = new int[256];
        const int block = 32;
        int stride = checked(source.PixelWidth * 3);
        var pixels = ArrayPool<byte>.Shared.Rent(checked(stride * block));
        try
        {
            for (int row = 0; row < source.PixelHeight; row += block)
            {
                token.ThrowIfCancellationRequested();
                int rows = Math.Min(block, source.PixelHeight - row);
                source.CopyPixels(new Int32Rect(0, row, source.PixelWidth, rows), pixels, stride, 0);
                for (int i = 0; i < rows * stride; i += 3)
                {
                    blue[pixels[i]]++;
                    green[pixels[i + 1]]++;
                    red[pixels[i + 2]]++;
                    int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                    int max = Math.Max(r, Math.Max(g, b));
                    luma[(54 * r + 183 * g + 19 * b + 128) >> 8]++;
                    peak[max]++;
                    chroma[max - Math.Min(r, Math.Min(g, b))]++;
                    int sum = r + g + b;
                    if (sum == 0) { map[offset] = 1; black++; }
                    else if (sum == 3 * 255) { map[offset] = 2; white++; }
                    offset++;
                }
            }
            token.ThrowIfCancellationRequested();
            var palette = new BitmapPalette([Colors.Transparent, Color.FromRgb(36, 107, 255), Color.FromRgb(255, 52, 67)]);
            var overlay = BitmapSource.Create(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY,
                PixelFormats.Indexed8, palette, map, source.PixelWidth);
            overlay.Freeze();
            return new(red, green, blue, black, white, overlay) { Luma = luma, Chroma = chroma, Peak = peak };
        }
        finally { ArrayPool<byte>.Shared.Return(pixels, clearArray: true); }
    }
}
