using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vestige.Imaging;
using static Vestige.Imaging.FrameSlotContent;

namespace Vestige;

public partial class FrameWindow
{
    private bool rememberCollector;
    private readonly record struct Surface(int Paper, double Corner, double Border, double Bottom, bool Locked,
        bool Deboss, double Lift, double Blur);

    private static FrameTemplate CardTemplate(Button card) => Enum.Parse<FrameTemplate>((string)card.Tag);
    private static Image CardImage(Button card) => (Image)((StackPanel)card.Content).Children[0];
    private bool Has(FrameSlotContent field) => slots.Any(slot => slot.SelectedIndex == (int)field);

    private void OnSettingsWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || SettingsScroll.ScrollableHeight <= 0) return;
        if (e.OriginalSource is System.Windows.Media.Visual source && !SettingsScroll.IsAncestorOf(source)) return;
        // A focused combo or a nested list must not consume a scroll intended for the inspector.
        double distance = SystemParameters.WheelScrollLines < 0 ? SettingsScroll.ViewportHeight : SystemParameters.WheelScrollLines * 24;
        SettingsScroll.ScrollToVerticalOffset(SettingsScroll.VerticalOffset - distance * e.Delta / 120d);
        e.Handled = true;
    }

    private void OnExample(object sender, RoutedEventArgs e)
    {
        ApplyStyle(FrameExamples.For(CardTemplate((Button)sender)));
        SettingsNote.Text = "";
    }

    private void RememberSurface()
    {
        if (activeTemplate == FrameTemplate.Signature) rememberCollector = CollectorsCheck.IsChecked == true;
        surfaces[activeTemplate] = new(PaperPicker.SelectedIndex, CornerSlider.Value, BorderSlider.Value,
            BottomBorderSlider.Value, LockBordersCheck.IsChecked == true, DebossCheck.IsChecked == true,
            LiftSlider.Value, BlurSlider.Value);
    }

    private void SetSurface(FrameStyle style, bool restore)
    {
        activeTemplate = style.Template;
        if (!restore || !surfaces.TryGetValue(style.Template, out var surface))
            surface = new((int)style.Paper, style.Corner, style.Border, style.BottomBorder ?? style.Border,
                style.LockBorders, style.Deboss, style.Lift, style.Blur);
        PaperPicker.SelectedIndex = surface.Paper;
        CornerSlider.Value = surface.Corner;
        BorderSlider.Value = surface.Border;
        BottomBorderSlider.Value = surface.Bottom;
        LockBordersCheck.IsChecked = surface.Locked;
        DebossCheck.IsChecked = surface.Deboss;
        LiftSlider.Value = surface.Lift;
        BlurSlider.Value = surface.Blur;
    }

    private void SwitchTemplate()
    {
        switchingTemplate = true;
        try
        {
            RememberSurface();
            var defaults = FrameExamples.For(TemplateChoice);
            SetSurface(defaults, restore: true);
            if (KeepLayout.IsChecked != true)
            {
                SetSlots(defaults);
                if (activeTemplate == FrameTemplate.Signature && rememberCollector)
                    SetSlots(defaults with { BottomLeft = Signature, BottomCenter = None, BottomRight = Mark });
                else if (activeTemplate == FrameTemplate.Signature && (usingPlate ? inactiveMark.Mark : mark) != null)
                    SetSlots(SignatureLayout());
            }
        }
        finally { switchingTemplate = false; }
    }

    private void ApplyStyle(FrameStyle style)
    {
        applyingPreset = true;
        try
        {
            RememberSurface();
            TemplatePicker.SelectedIndex = (int)style.Template;
            SetSurface(style, restore: false);
            SetSlots(style);
            RatioPicker.SelectedIndex = (int)style.Ratio;
            BadgePicker.SelectedIndex = (int)style.Badge;
            MakeCheck.IsChecked = style.ShowMake;
            CollectorsCheck.IsChecked = style.CollectorsPrint;
            TitleInput.Text = style.Title;
            SignatureInput.Text = style.Signature;
            ShowMetadataCheck.IsChecked = style.ShowMetadata;
            edits = style.Overrides ?? new();
            FocalCheck.IsChecked = style.ShowFocalLength;
            ApertureCheck.IsChecked = style.ShowAperture;
            ShutterCheck.IsChecked = style.ShowShutter;
            IsoCheck.IsChecked = style.ShowIso;
            SelectMarkBank();
            SetMark(style.Mark);
            MarkScaleSlider.Value = style.MarkScale;
            MarkInkPicker.SelectedIndex = (int)style.MarkInk;
            FontPicker.SelectedIndex = Math.Max(0, FontPicker.Items.IndexOf(style.Font));
            OriginalToggle.IsChecked = false;
            UpdateFields();
        }
        finally { applyingPreset = false; }
        RefreshPreview();
    }

    private void SelectMarkBank()
    {
        bool plate = TemplateChoice is FrameTemplate.Camera or FrameTemplate.Frost && !Has(Mark) && !Has(Signature);
        if (usingPlate == plate) return;
        usingPlate = plate;
        var other = inactiveMark;
        inactiveMark = (mark, MarkScaleSlider.Value, MarkInkPicker.SelectedIndex);
        DisplayMark(other.Mark);
        MarkScaleSlider.Value = other.Scale;
        MarkInkPicker.SelectedIndex = other.Ink;
    }

    private void ApplyCollectorLayout()
    {
        if (TemplateChoice != FrameTemplate.Signature) return;
        switchingTemplate = true;
        try
        {
            bool collector = CollectorsCheck.IsChecked == true;
            BottomLeftSlot.SelectedIndex = (int)(collector ? Signature : None);
            BottomCenterSlot.SelectedIndex = (int)(collector ? None : mark == null ? Signature : Mark);
            BottomRightSlot.SelectedIndex = (int)(collector ? Mark : None);
        }
        finally { switchingTemplate = false; }
    }

    private void UpdateFields()
    {
        switchingTemplate = true;
        try
        {
            var template = TemplateChoice;
            bool frost = template == FrameTemplate.Frost;
            bool locked = LockBordersCheck.IsChecked == true;
            BottomBorderSlider.IsEnabled = !locked;
            if (locked) BottomBorderSlider.Value = BorderSlider.Value;
            TemplateNote.Text = template switch
            {
                FrameTemplate.Camera => Ui.Text("左侧机身与镜头，右侧品牌徽标与参数。"),
                FrameTemplate.Editorial => Ui.Text("用标题和署名编排一组作品。"),
                FrameTemplate.Frost => Ui.Text("可调玻璃雾度、圆角与投影。"),
                FrameTemplate.Palette => Ui.Text("从照片提取色彩，按明暗排列。"),
                FrameTemplate.Film => Ui.Format($"深黑底片与边孔，按选片顺序编号  {index + 1:00}。"),
                FrameTemplate.Adaptive => Ui.Text("提取画面主色，自动生成低饱和纸色。"),
                FrameTemplate.Museum => Ui.Text("暖白艺术纸，压痕与小号展签。"),
                FrameTemplate.Signature => Ui.Text("可直接生成签名，或使用透明 PNG。"),
                FrameTemplate.Float => Ui.Text("柔影让照片轻轻浮起，适合明亮的画面。"),
                FrameTemplate.Cinema when !locked => Ui.Text("左右贴边，基础边宽控制上方黑边。"),
                FrameTemplate.Cinema => Ui.Text("四边等宽，解除锁定后左右贴边。"),
                FrameTemplate.Linen => Ui.Text("细密织纹纸面，适合静物与柔和色调。"),
                _ => Ui.Text("纯白留边，适合标题、拍摄参数与签名。")
            };
            PaperLabel.Text = frost ? Ui.Text("玻璃底色") : Ui.Text("纸色");
            BlurArea.Visibility = frost ? Visibility.Visible : Visibility.Collapsed;
            LiftArea.Visibility = frost || template == FrameTemplate.Float ? Visibility.Visible : Visibility.Collapsed;
            PaperArea.Visibility = template is FrameTemplate.Film or FrameTemplate.Adaptive or FrameTemplate.Cinema ? Visibility.Collapsed : Visibility.Visible;
            TitleArea.Visibility = Has(FrameSlotContent.Title) || Has(TitleAndYear) ? Visibility.Visible : Visibility.Collapsed;
            SignatureArea.Visibility = Has(Signature) ? Visibility.Visible : Visibility.Collapsed;
            SelectMarkBank();
            CollectorsCheck.Visibility = template == FrameTemplate.Signature ? Visibility.Visible : Visibility.Collapsed;
            CollectorsCheck.IsChecked = template == FrameTemplate.Signature && BottomRightSlot.SelectedIndex == (int)Mark
                && BottomLeftSlot.SelectedIndex == (int)Signature;
            MarkArea.Header = usingPlate ? Ui.Text("字体与 PNG 标识") : Ui.Text("字体与 PNG 签名 / 标识");
            BadgePicker.IsEnabled = !usingPlate || mark == null;
            BadgeNote.Text = BadgePicker.IsEnabled ? Ui.Text("品牌徽标和 PNG 签名可分别放置。") :
                Has(Badge) || Has(BadgeAndParameters) ? Ui.Text("正在使用自选 PNG，移除后可按品牌匹配。") :
                Ui.Text("请选择一个「品牌徽标」或「徽标与参数」位置来显示自选 PNG。");
            ExifArea.Visibility = ShowMetadataCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SlotNote.Text = BorderSlider.Value == 0 && slots.Take(3).Any(x => x.SelectedIndex > 0) ? Ui.Text("顶部留白为 0，顶部内容暂不显示。") :
                BottomBorderSlider.Value == 0 && slots.Skip(3).Any(x => x.SelectedIndex > 0) ? Ui.Text("底部留白为 0，底部内容暂不显示。") :
                Has(Mark) && mark == null ? Ui.Text("请生成签名或选择一张透明 PNG。") :
                ShowMetadataCheck.IsChecked != true ? Ui.Text("相机信息已隐藏，位置设置已保留。") : Ui.Text("留空的位置不会印字。手动修改的文字可跨版式沿用。");
            UpdateMetadata();
        }
        finally { switchingTemplate = false; }
    }
}
