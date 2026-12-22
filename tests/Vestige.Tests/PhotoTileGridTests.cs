using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Vestige;

namespace Vestige.Tests;

[TestClass]
public sealed class PhotoTileGridTests
{
    [TestMethod]
    public void VisibleTilesUseCenteredRowsWithoutGrowingTheirCells()
    {
        RunSta(() =>
        {
            var expectations = new Dictionary<int, Point[]>
            {
                [1] = [new(300, 150)],
                [2] = [new(150, 150), new(450, 150)],
                [4] = [new(0, 0), new(300, 0), new(600, 0), new(300, 300)],
                [5] = [new(0, 0), new(300, 0), new(600, 0), new(150, 300), new(450, 300)],
                [6] = [new(0, 0), new(300, 0), new(600, 0), new(0, 300), new(300, 300), new(600, 300)]
            };

            foreach ((int count, Point[] expectedOrigins) in expectations)
            {
                var panel = new PhotoTileGrid { Rows = 2, Columns = 3 };
                var tiles = Enumerable.Range(0, count).Select(_ => new Border()).ToArray();
                foreach (var tile in tiles) panel.Children.Add(tile);
                panel.Measure(new Size(900, 600));
                panel.Arrange(new Rect(0, 0, 900, 600));

                Rect[] slots = tiles.Select(LayoutInformation.GetLayoutSlot).ToArray();
                for (int i = 0; i < count; i++)
                {
                    Assert.AreEqual(expectedOrigins[i].X, slots[i].X, 0.01, $"count={count}, tile={i} x");
                    Assert.AreEqual(expectedOrigins[i].Y, slots[i].Y, 0.01, $"count={count}, tile={i} y");
                    Assert.AreEqual(300, slots[i].Width, 0.01, $"count={count}, tile={i} width");
                    Assert.AreEqual(300, slots[i].Height, 0.01, $"count={count}, tile={i} height");
                }
            }
        });
    }

    [TestMethod]
    public void CenteringUsesConfiguredDensityForOtherGridDimensions()
    {
        RunSta(() =>
        {
            var panel = new PhotoTileGrid { Rows = 3, Columns = 4 };
            var tiles = Enumerable.Range(0, 5).Select(_ => new Border()).ToArray();
            foreach (var tile in tiles) panel.Children.Add(tile);
            panel.Measure(new Size(1200, 900));
            panel.Arrange(new Rect(0, 0, 1200, 900));

            Rect[] slots = tiles.Select(LayoutInformation.GetLayoutSlot).ToArray();
            Assert.AreEqual(new Rect(0, 150, 300, 300), slots[0]);
            Assert.AreEqual(new Rect(900, 150, 300, 300), slots[3]);
            Assert.AreEqual(new Rect(450, 450, 300, 300), slots[4]);
        });
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
