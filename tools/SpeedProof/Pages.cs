using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Vestige;
using Vestige.Imaging;
using Vestige.Library;

namespace SpeedProof;

internal static partial class Program
{
    static void LoadTheme()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("Theme.xml")!;
        var theme = XDocument.Load(stream).Root!;
        theme.Attribute(XName.Get("Class", "http://schemas.microsoft.com/winfx/2006/xaml"))!.Remove();
        theme.Name = theme.Name.Namespace + "ResourceDictionary";
        theme.ReplaceNodes(theme.Elements().Single().Elements().ToArray());
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = (ResourceDictionary)XamlReader.Parse(theme.ToString());
    }

    static async Task Pages(PhotoFile[] files, string library, string work)
    {
        stage = "pages";
        var initial = new Timing("initial");
        var immediate = new Timing("immediate");
        var forward = new Timing("forward");
        var back = new Timing("back");
        int reused = 0, pages = 0;
        for (int round = 0; round < 6; round++)
        {
            bool rapid = round % 2 == 1;
            var store = new ReviewStore(Path.Combine(work, $"{round}.db"));
            var snapshot = store.Load(library);
            var window = new MainWindow(null, store, _ => throw new InvalidOperationException());
            try
            {
                var grid = window.PhotoGrid;
                grid.Visibility = Visibility.Visible;
                grid.Margin = new Thickness(0);
                var dpi = VisualTreeHelper.GetDpi(grid);
                var size = new Size(3 * (20 + 490 / dpi.DpiScaleX), 2 * (48 + 360 / dpi.DpiScaleY));
                grid.Measure(size);
                grid.Arrange(new Rect(size));
                var startReview = typeof(MainWindow).GetMethod("StartReview", Private)!;
                var changePage = typeof(MainWindow).GetMethod("ChangePage", Private)!;
                var decoder = Field<ImageThumbnails>(window, "thumbnails");
                int page = 0;
                int[] sequence = rapid ? [0, 1, 1, 1] : [0, 1, 1, 1, -1, -1, -1];
                foreach (int direction in sequence)
                {
                    page += direction;
                    var timing = direction == 0 ? initial : rapid ? immediate : direction > 0 ? forward : back;
                    var before = Cached(decoder);
                    var expected = files.Skip(6 * page).Take(6).ToArray();
                    if (direction == 0) Require(before.Count == 0);
                    else if (rapid) Require(!expected.Any(before.ContainsKey));
                    else Require(expected.All(before.ContainsKey));
                    var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    int remaining = 0;
                    long start = Stopwatch.GetTimestamp();
                    if (direction == 0) startReview.Invoke(window, [library, files, snapshot, null, Stopwatch.StartNew()]);
                    else changePage.Invoke(window, [direction]);
                    // Cached pages can complete synchronously. Misses finish on this same dispatcher.
                    long returned = Stopwatch.GetTimestamp();
                    var tiles = Field<object[]>(window, "tiles");
                    void Complete(object? sender, PropertyChangedEventArgs e)
                    {
                        if (e.PropertyName != "Image" || --remaining != 0) return;
                        timing.Stop(start);
                        ready.SetResult();
                    }
                    foreach (var tile in tiles)
                    {
                        if (Property<BitmapSource?>(tile, "Image") != null) continue;
                        remaining++;
                        ((INotifyPropertyChanged)tile).PropertyChanged += Complete;
                    }
                    if (remaining == 0) timing.Stop(start, returned);
                    else await ready.Task.WaitAsync(TimeSpan.FromSeconds(60));
                    Require(!window.IsVisible && Field<int>(window, "page") == page && tiles.Length == 6);
                    Require(Field<(int, int)>(window, "thumbnailSize") == (512, 384));
                    for (int i = 0; i < tiles.Length; i++)
                    {
                        ((INotifyPropertyChanged)tiles[i]).PropertyChanged -= Complete;
                        var image = Property<BitmapSource?>(tiles[i], "Image");
                        Require(Property<PhotoFile>(tiles[i], "File") == expected[i] && image is { IsFrozen: true });
                        if (direction == 0 || rapid) continue;
                        Require(ReferenceEquals(before[expected[i]], image));
                        reused++;
                    }
                    pages++;
                    // Resume at normal dispatcher priority before the product starts idle-priority prefetch.
                    if (rapid && page < 3) continue;
                    // Otherwise let the next page finish prefetching outside the timing interval.
                    var wait = Stopwatch.StartNew();
                    while (Field<object?>(window, "pageRequest") != null)
                    {
                        Require(wait.Elapsed < TimeSpan.FromSeconds(60));
                        await Task.Delay(5);
                    }
                }
            }
            finally { window.Close(); }
        }
        initial.Report(6);
        immediate.Report(9);
        forward.Report(9);
        back.Report(9);
        Console.WriteLine($"PASS pages count={pages} reused={reused}");
    }
}
