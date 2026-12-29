using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace DdoddoPDF.App;

/// <summary>
/// 창 아래 가운데에 잠깐 떴다가 사라지는 알림 알약(또또 PC 공통). 레이아웃을 밀지 않고 클릭을 가로채지 않는다.
/// 150ms 나타남, 2초 유지, 250ms 사라짐. 색은 정보 창의 공유 안내와 같다.
/// </summary>
public sealed class ToastPill : Border
{
    private readonly TextBlock _icon = new() { FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _text = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
    private Storyboard? _story;

    public ToastPill()
    {
        CornerRadius = new CornerRadius(18);
        Padding = new Thickness(14, 7, 14, 7);
        BorderThickness = new Thickness(1);
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.35, Color = Colors.Black };
        RenderTransform = new TranslateTransform();
        Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _icon, _text } };
    }

    /// <summary>마지막으로 띄운 글(시험·점검용).</summary>
    internal string Message => _text.Text;

    public void Show(string message, bool ok)
    {
        _story?.Stop(this);
        var (back, edge, text, icon) = AboutWindow.ShareToastColors(ok, ThemeManager.IsDark);
        Background = new SolidColorBrush(back);
        BorderBrush = new SolidColorBrush(edge);
        _text.Foreground = new SolidColorBrush(text);
        _text.Text = message;
        _icon.Text = ok ? "✓" : "✕";
        _icon.Foreground = new SolidColorBrush(icon);
        Visibility = Visibility.Visible;

        static LinearDoubleKeyFrame Key(double value, double ms) => new(value, TimeSpan.FromMilliseconds(ms));
        var story = new Storyboard();
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(Key(0, 0));
        fade.KeyFrames.Add(Key(1, 150));
        fade.KeyFrames.Add(Key(1, 2150));
        fade.KeyFrames.Add(Key(0, 2400));
        Storyboard.SetTarget(fade, this);
        Storyboard.SetTargetProperty(fade, new PropertyPath(OpacityProperty));
        var slide = new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(150));
        Storyboard.SetTarget(slide, this);
        Storyboard.SetTargetProperty(slide, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.Y)"));
        story.Children.Add(fade);
        story.Children.Add(slide);
        story.Completed += (_, _) =>
        {
            if (_story != story) return;   // 더 새 안내로 바뀌었다
            Visibility = Visibility.Collapsed;
        };
        _story = story;
        story.Begin(this, true);
    }
}
