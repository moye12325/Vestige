using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class FrameWindowSlotTests
{
    [STATestMethod]
    public void InitialGalleryUsesVisibleSlotsAndClearingThemNeverRestoresHiddenText()
    {
        using var workspace = new TestWorkspace();
        var file = FramingTests.Sample(workspace);
        var window = new FrameWindow([file], presetPath: Path.Combine(workspace.Root, "presets.json"));
        try
        {
            Assert.AreEqual(8d, window.BorderSlider.Value);
            Assert.AreEqual((int)FrameSlotContent.Title, window.BottomLeftSlot.SelectedIndex);
            Assert.AreEqual((int)FrameSlotContent.Parameters, window.BottomCenterSlot.SelectedIndex);
            Assert.AreEqual((int)FrameSlotContent.Signature, window.BottomRightSlot.SelectedIndex);
            window.ResetSlots.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.SignatureInput.Text = "123";
            window.TitleInput.Text = "Hidden";
            Assert.AreEqual(Visibility.Collapsed, window.TitleArea.Visibility);
            Assert.AreEqual(Visibility.Collapsed, window.SignatureArea.Visibility);
            window.TemplatePicker.SelectedIndex = (int)FrameTemplate.Camera;
            Assert.AreNotEqual(0, window.BottomLeftSlot.SelectedIndex);
            Assert.AreNotEqual(0, window.BottomRightSlot.SelectedIndex);
            Assert.AreEqual(Visibility.Collapsed, window.TitleArea.Visibility);
            window.TopRightSlot.SelectedIndex = (int)FrameSlotContent.Title;
            Assert.AreEqual(Visibility.Visible, window.TitleArea.Visibility);
            Assert.AreEqual("Hidden", window.TitleInput.Text);
        }
        finally { window.Close(); }
    }

    [STATestMethod]
    public void EachExampleRestoresTheEntireLayoutAndBorderLockTracksTheBase()
    {
        using var workspace = new TestWorkspace();
        var window = new FrameWindow([FramingTests.Sample(workspace)], presetPath: Path.Combine(workspace.Root, "presets.json"));
        try
        {
            var expected = new (FrameTemplate Kind, int Border, int Bottom, FramePaper Paper)[]
            {
                (FrameTemplate.Gallery, 8, 14, FramePaper.White), (FrameTemplate.Camera, 6, 18, FramePaper.White),
                (FrameTemplate.Museum, 14, 22, FramePaper.Warm), (FrameTemplate.Cinema, 16, 16, FramePaper.Charcoal),
                (FrameTemplate.Film, 7, 9, FramePaper.Charcoal), (FrameTemplate.Float, 10, 10, FramePaper.Warm)
            };
            Assert.HasCount(expected.Length, window.Examples.Children.Cast<Button>().ToArray());
            window.KeepLayout.IsChecked = true;
            foreach (var (card, spec) in window.Examples.Children.Cast<Button>().Zip(expected))
            {
                window.LockBordersCheck.IsChecked = true;
                window.BorderSlider.Value = 25;
                Assert.AreEqual(25d, window.BottomBorderSlider.Value);
                Assert.IsFalse(window.BottomBorderSlider.IsEnabled);
                window.ShowMetadataCheck.IsChecked = false;
                window.TitleInput.Text = "Old title";
                window.TopCenterSlot.SelectedIndex = (int)FrameSlotContent.CaptureDate;
                card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var style = FrameExamples.For(spec.Kind);
                Assert.AreEqual((int)spec.Kind, window.TemplatePicker.SelectedIndex);
                Assert.AreEqual((double)spec.Border, window.BorderSlider.Value);
                Assert.AreEqual((double)spec.Bottom, window.BottomBorderSlider.Value);
                Assert.AreEqual((int)spec.Paper, window.PaperPicker.SelectedIndex);
                Assert.IsTrue(window.BottomBorderSlider.IsEnabled);
                Assert.IsTrue(window.ShowMetadataCheck.IsChecked);
                Assert.AreEqual(spec.Kind == FrameTemplate.Museum, window.DebossCheck.IsChecked);
                Assert.AreEqual(style.Title, window.TitleInput.Text);
                Assert.AreEqual(style.Signature, window.SignatureInput.Text);
                Assert.AreEqual(0, window.TopCenterSlot.SelectedIndex);
                Assert.AreEqual((int)style.BottomLeft, window.BottomLeftSlot.SelectedIndex);
                Assert.AreEqual((int)style.BottomCenter, window.BottomCenterSlot.SelectedIndex);
                Assert.AreEqual((int)style.BottomRight, window.BottomRightSlot.SelectedIndex);
                window.BottomBorderSlider.Value = 35;
                Assert.AreEqual((double)spec.Border, window.BorderSlider.Value);
            }
        }
        finally { window.Close(); }
    }

    [STATestMethod]
    public void KeepLayoutPreservesAllSixPositionsAndShortWindowCanReachEntireInspector()
    {
        using var workspace = new TestWorkspace();
        var window = new FrameWindow([FramingTests.Sample(workspace)], presetPath: Path.Combine(workspace.Root, "presets.json"))
        {
            Width = 760, Height = 520, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000
        };
        try
        {
            window.Show();
            ComboBox[] slots = [window.TopLeftSlot, window.TopCenterSlot, window.TopRightSlot,
                window.BottomLeftSlot, window.BottomCenterSlot, window.BottomRightSlot];
            Assert.IsTrue(window.SlotExample.IsVisible);
            var viewport = (ScrollViewer)window.Settings.Parent;
            void AssertInView(FrameworkElement control)
            {
                window.UpdateLayout();
                var bounds = control.TransformToAncestor(viewport).TransformBounds(new Rect(control.RenderSize));
                Assert.IsTrue(new Rect(viewport.RenderSize).Contains(bounds), $"{control.Name} {bounds} in {viewport.RenderSize}");
            }
            window.KeepLayout.IsChecked = true;
            window.MarkArea.IsExpanded = window.PresetArea.IsExpanded = true;
            viewport.ScrollToEnd();
            window.UpdateLayout();
            AssertInView(window.SettingsNote);
            AssertInView(window.ApplyPreset);
            window.ClearMark.BringIntoView();
            AssertInView(window.ClearMark);
            window.TopLeftSlot.SelectedIndex = (int)FrameSlotContent.Camera;
            window.TopCenterSlot.SelectedIndex = (int)FrameSlotContent.Lens;
            window.TopRightSlot.SelectedIndex = (int)FrameSlotContent.Number;
            window.SlotExample.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AssertInView(window.TitleInput);
            window.TitleInput.Text = "Study";
            window.SignatureInput.Text = "Kane";
            FrameSlotContent[] expected = [FrameSlotContent.Camera, FrameSlotContent.Lens, FrameSlotContent.Number,
                FrameSlotContent.Title, FrameSlotContent.Parameters, FrameSlotContent.Signature];
            foreach (var template in Enum.GetValues<FrameTemplate>())
            {
                window.TemplatePicker.SelectedIndex = (int)template;
                window.UpdateLayout();
                CollectionAssert.AreEqual(expected, slots.Select(s => (FrameSlotContent)s.SelectedIndex).ToArray());
                window.SlotArea.BringIntoView();
                window.UpdateLayout();
                foreach (var slot in slots)
                {
                    Assert.IsTrue(slot.IsVisible && slot.IsEnabled, $"{template} {slot.Name}");
                    var bounds = slot.TransformToAncestor(window.Editor).TransformBounds(new Rect(slot.RenderSize));
                    Assert.IsTrue(new Rect(window.Editor.RenderSize).Contains(bounds), $"{template} {slot.Name} {bounds}");
                }
                Assert.IsTrue(window.TitleInput.IsVisible && window.SignatureInput.IsVisible && window.ExifArea.IsVisible);
                Assert.AreEqual("Study", window.TitleInput.Text);
                Assert.AreEqual("Kane", window.SignatureInput.Text);
            }
            window.ResetSlots.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.IsTrue(slots.All(s => s.SelectedIndex == 0 && s.IsVisible));
            window.TemplatePicker.SelectedIndex = (int)FrameTemplate.Frost;
            window.BottomRightSlot.SelectedIndex = (int)FrameSlotContent.Mark;
            Assert.IsTrue(window.MarkArea.IsVisible && window.MarkArea.IsExpanded);
            Assert.IsTrue(window.ShowMetadataCheck.IsChecked);
            AssertInView(window.ClearMark);
        }
        finally { window.Close(); }
    }

    [STATestMethod]
    public void ExampleUsesSignatureInsteadOfPlateLogoAndResetRestoresLogo()
    {
        using var workspace = new TestWorkspace();
        var file = FramingTests.Sample(workspace);
        string path = Path.Combine(workspace.Root, "presets.json");
        var presets = new FramePresets(path);
        var mark = FramePhoto.Load(file, 64).Image;
        presets.Save("logo", new(FrameTemplate.Camera, Mark: mark, MarkScale: 75));
        presets.Save("signature", new(FrameTemplate.Signature, Mark: mark, MarkScale: 130));
        var window = new FrameWindow([file], presetPath: path);
        try
        {
            void Apply(string name)
            {
                window.PresetName.Text = name;
                window.ApplyPreset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            Apply("logo");
            window.SlotExample.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual((int)FrameSlotContent.Signature, window.BottomRightSlot.SelectedIndex);
            Assert.IsNull(window.MarkPreview.Source);
            Apply("signature");
            window.TemplatePicker.SelectedIndex = (int)FrameTemplate.Camera;
            Assert.AreEqual(75d, window.MarkScaleSlider.Value);
            window.SlotExample.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual((int)FrameSlotContent.Mark, window.BottomRightSlot.SelectedIndex);
            Assert.IsInstanceOfType<BitmapSource>(window.MarkPreview.Source);
            Assert.AreEqual(130d, window.MarkScaleSlider.Value);
            window.ResetSlots.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(75d, window.MarkScaleSlider.Value);
        }
        finally { window.Close(); }
    }
}
