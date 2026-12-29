using System.Collections;
using System.Collections.Immutable;

namespace Vestige.Imaging;

// Immutable, structurally comparable snapshots for undo and recipe round trips.
internal sealed record DevelopLayers : IReadOnlyList<DevelopLocalLayer>
{
    public const int MaxCount = 16, MaxPoints = 16384;
    private readonly ImmutableArray<DevelopLocalLayer> items;
    public int Count => items.Length;
    public int PointCount { get; }
    public DevelopLocalLayer this[int index] => items[index];
    public static DevelopLayers Empty { get; } = new([]);

    public DevelopLayers(IEnumerable<DevelopLocalLayer> layers)
    {
        items = layers.ToImmutableArray();
        if (items.Length > MaxCount) throw new ArgumentException(Ui.Format($"局部调整最多支持 {MaxCount} 层。"), nameof(layers));
        foreach (var layer in items)
        {
            ArgumentNullException.ThrowIfNull(layer);
            if (layer.Mask is not DevelopBrushMask brush) continue;
            foreach (var path in brush.Strokes)
            {
                if (path.Length > MaxPoints - PointCount)
                    throw new ArgumentException(Ui.Format($"画笔采样点不能超过 {MaxPoints} 个。"), nameof(layers));
                PointCount += path.Length;
            }
        }
    }

    public DevelopLayers Add(DevelopLocalLayer layer) => new(items.Add(layer));
    public DevelopLayers Replace(int index, DevelopLocalLayer layer) => new(items.SetItem(index, layer));
    public DevelopLayers RemoveAt(int index) => new(items.RemoveAt(index));
    public IEnumerator<DevelopLocalLayer> GetEnumerator() => ((IEnumerable<DevelopLocalLayer>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public bool Equals(DevelopLayers? other) => ReferenceEquals(this, other) ||
        other is not null && items.AsSpan().SequenceEqual(other.items.AsSpan());
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var layer in items) hash.Add(layer);
        return hash.ToHashCode();
    }
}
