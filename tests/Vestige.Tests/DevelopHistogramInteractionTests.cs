using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopHistogramInteractionTests
{
    [TestMethod]
    [DataRow(0d, 0)]
    [DataRow(49.9d, 0)]
    [DataRow(50d, 1)]
    [DataRow(100d, 2)]
    [DataRow(150d, 3)]
    [DataRow(200d, 4)]
    [DataRow(250d, 4)]
    public void HistogramIsDividedIntoFiveToneZones(double x, int expected)
    {
        Assert.AreEqual(expected, (int)DevelopHistogramInteraction.RegionAt(x, 250));
    }

    [TestMethod]
    public void HistogramZoneSelectionClampsToTheEdgesAndRejectsAnEmptyChart()
    {
        Assert.AreEqual(0, (int)DevelopHistogramInteraction.RegionAt(-1, 250));
        Assert.AreEqual(4, (int)DevelopHistogramInteraction.RegionAt(251, 250));
        Assert.Throws<ArgumentOutOfRangeException>(() => DevelopHistogramInteraction.RegionAt(1, 0));
    }

    [TestMethod]
    public void HistogramZonesEditTheirMatchingDevelopSettings()
    {
        var edit = new DevelopSettings();
        edit = DevelopHistogramInteraction.WithValue(edit, DevelopToneRegion.Blacks, 31);
        edit = DevelopHistogramInteraction.WithValue(edit, DevelopToneRegion.Shadows, 32);
        edit = DevelopHistogramInteraction.WithValue(edit, DevelopToneRegion.Exposure, 140);
        edit = DevelopHistogramInteraction.WithValue(edit, DevelopToneRegion.Highlights, 34);
        edit = DevelopHistogramInteraction.WithValue(edit, DevelopToneRegion.Whites, 35);
        Assert.AreEqual((31, 32, 140, 34, 35),
            (edit.Blacks, edit.Shadows, edit.Exposure, edit.Highlights, edit.Whites));
    }

    [TestMethod]
    public void HistogramDragMapsVerticalMovementToTheSelectedToneRangeAndClamps()
    {
        Assert.AreEqual(100, DevelopHistogramInteraction.DragValue(DevelopToneRegion.Blacks, 0, 50, 0, 100));
        Assert.AreEqual(-100, DevelopHistogramInteraction.DragValue(DevelopToneRegion.Whites, 0, 50, 100, 100));
        Assert.AreEqual(300, DevelopHistogramInteraction.DragValue(DevelopToneRegion.Exposure, 0, 50, 0, 100));
        Assert.AreEqual(100, DevelopHistogramInteraction.DragValue(DevelopToneRegion.Shadows, 90, 50, 0, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DevelopHistogramInteraction.DragValue(DevelopToneRegion.Exposure, 0, 0, 1, 0));
    }
}
