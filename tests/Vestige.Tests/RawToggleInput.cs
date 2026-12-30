using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vestige.Tests;

internal static class RawToggleInput
{
    public static void Toggle(CheckBox box, bool space)
    {
        Assert.IsTrue(box.IsEnabled);
        bool? previous = box.IsChecked;
        if (space)
        {
            // Route Space only through the test control. No OS input and no extra Click.
            foreach (var keyEvent in new[] { UIElement.KeyDownEvent, UIElement.KeyUpEvent })
                box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box),
                    Environment.TickCount, Key.Space) { RoutedEvent = keyEvent });
        }
        else
        {
            var provider = (IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)!;
            provider.Toggle();
        }
        Assert.AreEqual(!previous, box.IsChecked);
    }
}
