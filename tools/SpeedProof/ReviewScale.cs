using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige;
using Vestige.Library;

namespace SpeedProof;

internal static partial class Program
{
    const int PerCamera = 543;
    const int ReviewCount = 2 * PerCamera + 1;

    static void Click(Button button)
    {
        Require(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static PhotoFile Focused(MainWindow window) => Property<PhotoFile>(window.PhotoGrid.SelectedItem, "File");
    static PhotoFile[] Visible(MainWindow window) => Field<PhotoFile[]>(window, "photos");

    static async Task Ready(MainWindow window, Timing timing, long start)
    {
        long returned = Stopwatch.GetTimestamp();
        var tiles = Field<object[]>(window, "tiles");
        await WaitForTiles(tiles, timing, start, returned);
        Require(tiles == Field<object[]>(window, "tiles") && tiles.All(tile =>
            Property<BitmapSource?>(tile, "Image") is { IsFrozen: true }));
    }

    static async Task Sort(MainWindow window, ReviewOrder order, PhotoFile[] expected)
    {
        stage = "sort";
        var anchor = Focused(window);
        var timing = new Timing(order == ReviewOrder.Earliest ? "earliest" : "latest");
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (window.SortPicker.IsEnabled) done.TrySetResult();
        }
        window.SortPicker.IsEnabledChanged += Changed;
        long start = Stopwatch.GetTimestamp();
        window.SortPicker.SelectedIndex = (int)order;
        await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
        window.SortPicker.IsEnabledChanged -= Changed;
        await Ready(window, timing, start);
        Require(window.CancelSort.Visibility == Visibility.Collapsed && Focused(window) == anchor);
        Require(Visible(window).SequenceEqual(expected));
        timing.Report(1);
    }

    static async Task Cancel(MainWindow window)
    {
        stage = "cancel";
        var timing = new Timing("cancel");
        var before = Visible(window);
        var anchor = Focused(window);
        window.SortPicker.SelectedIndex = (int)ReviewOrder.Latest;
        // Queue behind the sort handler's initial yield. Time UI rollback, not worker termination.
        await Dispatcher.Yield(DispatcherPriority.Background);
        Require(window.CancelSort.Visibility == Visibility.Visible && !window.SortPicker.IsEnabled);
        long start = Stopwatch.GetTimestamp();
        Click(window.CancelSort);
        timing.Stop(start);
        Require(window.SortPicker.IsEnabled && window.CancelSort.Visibility == Visibility.Collapsed);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Require(window.SortPicker.SelectedIndex == (int)ReviewOrder.Earliest && Visible(window) == before && Focused(window) == anchor);
        timing.Report(1);
    }

    static async Task NextPages(MainWindow window, PhotoFile[] expected)
    {
        stage = "pages";
        var next = new Timing("next");
        for (int page = 0; page < 182; page++)
        {
            if (page > 0)
            {
                long start = Stopwatch.GetTimestamp();
                Click(window.NextButton);
                await Ready(window, next, start);
            }
            // The final partial page repeats the previous row to fill the two-row viewport.
            int offset = page == 181 ? 1083 : page * 6;
            Require(window.PageNumber.Text == $"{page + 1} / 182" && Field<int>(window, "startIndex") == offset);
            Require(Field<(int, int)>(window, "thumbnailSize") == (512, 384));
            Require(Field<object[]>(window, "tiles").Select(tile => Property<PhotoFile>(tile, "File"))
                .SequenceEqual(expected.Skip(offset).Take(6)));
        }
        Require(!window.NextButton.IsEnabled);
        next.Report(181);
    }

    static async Task Decisions(MainWindow window, PhotoFile[] expected, ReviewStore store, string library)
    {
        var reapply = new Timing("reapply");
        var mark = new Timing("mark");
        var undo = new Timing("undo");
        async Task Filter(ReviewFilter value, string metric, PhotoFile[] matching)
        {
            stage = "filter";
            var filter = new Timing(metric);
            long start = Stopwatch.GetTimestamp();
            window.FilterPicker.SelectedIndex = (int)value;
            await Ready(window, filter, start);
            Require(Visible(window).SequenceEqual(matching) && Focused(window) == matching[0]);
            filter.Report(1);
        }

        await Filter(ReviewFilter.Pending, "pending", expected);
        for (int i = 0; i < expected.Length; i++)
        {
            stage = "mark";
            Require(Focused(window) == expected[i]);
            var button = i % 2 == 0 ? window.KeepButton : window.RejectButton;
            long start = Stopwatch.GetTimestamp();
            Click(button);
            await Ready(window, mark, start);
            Require(window.ReviewProgress.Value == i + 1 && Visible(window).Length == expected.Length - i - 1);
            if (i + 1 < expected.Length) Require(Focused(window) == expected[i + 1]);
            if ((i + 1) % 50 != 0 && i + 1 != expected.Length) continue;

            stage = "undo";
            start = Stopwatch.GetTimestamp();
            Click(window.UndoButton);
            await Ready(window, undo, start);
            Require(window.ReviewProgress.Value == i && Focused(window) == expected[i]);
            start = Stopwatch.GetTimestamp();
            Click(button);
            await Ready(window, reapply, start);
            Require(window.ReviewProgress.Value == i + 1);
        }
        Require(Visible(window).Length == 0);
        await Filter(ReviewFilter.Kept, "kept", expected.Where((_, i) => i % 2 == 0).ToArray());
        await Filter(ReviewFilter.All, "restore", expected);
        stage = "store";
        var saved = store.Load(library).Decisions;
        Require(saved.Count == expected.Length && expected.Select((file, i) => saved[PhotoIdentity.From(file)] ==
            (i % 2 == 0 ? Decision.Kept : Decision.Rejected)).All(ok => ok));
        mark.Report(ReviewCount);
        undo.Report(22);
        reapply.Report(22);
    }

    static async Task ReviewScale(PhotoFile[] files, string library, string work)
    {
        stage = "pages";
        LoadTheme();
        var pairs = Enumerable.Range(0, PerCamera).SelectMany(i => new[] { files[PerCamera + i], files[i] }).ToArray();
        PhotoFile[] earliest = [.. pairs, files[^1]];
        var store = new ReviewStore(Path.Combine(work, "review.db"));
        var window = new MainWindow(null, store, _ => throw new InvalidOperationException());
        try
        {
            ArrangeGrid(window);
            typeof(MainWindow).GetMethod("StartReview", Private)!.Invoke(window,
                [library, files, store.Load(library), null, Stopwatch.StartNew()]);
            Require(Focused(window) == files[0]);
            await Sort(window, ReviewOrder.Latest, [.. pairs.Reverse(), files[^1]]);
            await Sort(window, ReviewOrder.Earliest, earliest);
            await Cancel(window);
            await NextPages(window, earliest);
            await Decisions(window, earliest, store, library);
            Require(!window.IsVisible && window.SortPicker.SelectedIndex == (int)ReviewOrder.Earliest);
            Console.WriteLine($"PASS review pages=182 marked={files.Length} undo=22");
        }
        finally { window.Close(); }

        // Repeat the product sort off the UI thread, without thumbnail work or dispatcher timings.
        stage = "sort";
        await Task.Run(() =>
        {
            var timing = new Timing("exifSort");
            for (int i = 0; i < 3; i++)
            {
                long start = Stopwatch.GetTimestamp();
                var sorted = ReviewSort.Apply(files, ReviewOrder.Earliest, default);
                timing.Stop(start);
                Require(sorted.SequenceEqual(earliest));
            }
            timing.Report(3);
        });
    }
}
