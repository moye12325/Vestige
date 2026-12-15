using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Vestige.Imaging;

namespace Vestige;

public partial class DevelopWindow
{
    private Canvas? activeWheel;
    private static readonly ImageBrush WheelBrush = CreateWheelBrush();

    private static ImageBrush CreateWheelBrush()
    {
        const int side = 180;
        var pixels = new byte[side * side * 3];
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            var point = new Vector(x - 89.5, 89.5 - y);
            var spectrum = DevelopWheel.Spectrum((float)((Math.Atan2(point.Y, point.X) * 180 / Math.PI + 360) % 360));
            float radius = (float)Math.Min(1, point.Length / 90);
            for (int c = 0; c < 3; c++)
                pixels[(y * side + x) * 3 + c] = (byte)(122 + (spectrum[2 - c] * 210 - 94) * radius);
        }
        var brush = new ImageBrush(BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgr24, null, pixels, side * 3));
        brush.Freeze();
        return brush;
    }

    private void InitializeWheels()
    {
        foreach (var wheel in new[] { ShadowWheel, MidWheel, HighlightWheel })
        {
            ((Ellipse)wheel.Children[0]).Fill = WheelBrush;
            wheel.MouseLeftButtonDown += OnWheelPress;
            wheel.MouseMove += (_, e) => { if (activeWheel == wheel) MoveWheel(wheel, e.GetPosition(wheel)); };
            wheel.MouseLeftButtonUp += (_, _) => FinishWheelGesture();
            wheel.LostMouseCapture += (_, _) => FinishWheelGesture();
            wheel.KeyDown += OnWheelKey;
        }
        SyncGrade(DevelopGrade.Neutral);
    }

    private static void PlaceWheel(Canvas wheel, DevelopWheel value, TextBlock label)
    {
        wheel.Tag = value;
        double angle = value.Hue * Math.PI / 180;
        foreach (var marker in wheel.Children.OfType<Ellipse>().Skip(1))
        {
            Canvas.SetLeft(marker, 44 + 0.5 * value.Saturation * Math.Cos(angle));
            Canvas.SetTop(marker, 44 - 0.5 * value.Saturation * Math.Sin(angle));
        }
        label.Text = $"{value.Hue}°  {value.Saturation}  {value.Luminance:+0;-0;0}";
    }

    private void SyncGrade(DevelopGrade grade)
    {
        PlaceWheel(ShadowWheel, grade.Shadows, ShadowReadout);
        PlaceWheel(MidWheel, grade.Midtones, MidReadout);
        PlaceWheel(HighlightWheel, grade.Highlights, HighlightReadout);
        ShadowLift.Value = grade.Shadows.Luminance;
        MidLift.Value = grade.Midtones.Luminance;
        HighlightLift.Value = grade.Highlights.Luminance;
        GradeBalance.Value = grade.Balance;
    }

    private DevelopGrade? ReadGrade()
    {
        var grade = new DevelopGrade(((DevelopWheel)ShadowWheel.Tag) with { Luminance = (int)ShadowLift.Value },
            ((DevelopWheel)MidWheel.Tag) with { Luminance = (int)MidLift.Value },
            ((DevelopWheel)HighlightWheel.Tag) with { Luminance = (int)HighlightLift.Value }, (int)GradeBalance.Value);
        SyncGrade(grade);
        return grade == DevelopGrade.Neutral ? null : grade;
    }

    private void OnWheelPress(object sender, MouseButtonEventArgs e)
    {
        if (original == null || saving != null || SelectedLayer != null) return;
        FinishGesture();
        ClearTools();
        var wheel = (Canvas)sender;
        wheel.Focus();
        var point = e.GetPosition(wheel);
        if (e.ClickCount >= 2) SetWheel(wheel, default);
        else if (wheel.CaptureMouse())
        {
            activeWheel = wheel;
            gestureStart = session.Current;
            session.BeginGesture();
            MoveWheel(wheel, point);
        }
        e.Handled = true;
    }

    private void OnWheelKey(object sender, KeyEventArgs e)
    {
        if (original == null || saving != null || SelectedLayer != null ||
            e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home)) return;
        FinishGesture();
        ClearTools();
        var wheel = (Canvas)sender;
        var value = (DevelopWheel)wheel.Tag;
        SetWheel(wheel, e.Key switch
        {
            Key.Left => value with { Hue = (value.Hue + 359) % 360 },
            Key.Right => value with { Hue = (value.Hue + 1) % 360 },
            Key.Up => value with { Saturation = Math.Min(100, value.Saturation + 1) },
            Key.Down => value with { Saturation = Math.Max(0, value.Saturation - 1) },
            _ => default
        });
        e.Handled = true;
    }

    private void MoveWheel(Canvas wheel, Point point)
    {
        var delta = point - new Point(50, 50);
        int hue = ((int)Math.Round(Math.Atan2(-delta.Y, delta.X) * 180 / Math.PI) + 360) % 360;
        int saturation = Math.Min(100, (int)Math.Round(delta.Length * 2));
        SetWheel(wheel, ((DevelopWheel)wheel.Tag) with { Hue = saturation == 0 ? 0 : hue, Saturation = saturation });
    }

    private void SetWheel(Canvas wheel, DevelopWheel value)
    {
        if ((DevelopWheel)wheel.Tag == value) return;
        wheel.Tag = value;
        syncing = true;
        (wheel == ShadowWheel ? ShadowLift : wheel == MidWheel ? MidLift : HighlightLift).Value = value.Luminance;
        syncing = false;
        session.Set(session.Current with { Finish = session.Current.Finish with { Grade = ReadGrade() } });
        RequestPreview();
    }

    private void FinishWheelGesture()
    {
        if (activeWheel is not { } wheel) return;
        activeWheel = null;
        if (wheel.IsMouseCaptured) wheel.ReleaseMouseCapture();
        session.EndGesture();
        gestureStart = null;
        if (!closed) UpdateButtons();
    }
}
