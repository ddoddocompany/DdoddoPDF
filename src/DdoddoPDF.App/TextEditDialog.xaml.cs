using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>문구 고치기·글 덧쓰기에서 글, 크기, 색을 정하는 창.</summary>
public partial class TextEditDialog : Window
{
    private static readonly double[] Sizes = [8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 40, 48];
    private readonly double _initialSize;

    public TextEditDialog(TextEditKind kind, string text, double fontSize, string color, string? background, string? documentColor)
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        Title = kind == TextEditKind.Replace ? "문구 고치기" : "글 넣기";
        _initialSize = fontSize;
        InputBox.Text = text;
        SizeBox.ItemsSource = Sizes.Select(s => s.ToString(CultureInfo.InvariantCulture)).ToList();
        SizeBox.Text = fontSize.ToString("0.#", CultureInfo.InvariantCulture);

        TextColor = color;
        foreach (var (name, hex) in MarkStyle.Presets.Append(("흰색", MarkStyle.White)))
            AddSwatch(ColorPanel, "TextColor", name, hex, hex == color, v => TextColor = v);

        if (kind == TextEditKind.Replace)
        {
            BackgroundColor = background ?? MarkStyle.White;
            var choices = new List<(string Name, string Color)>();
            if (documentColor != null) choices.Add(("문서 바탕색", documentColor));
            else if (BackgroundColor != MarkStyle.White) choices.Add(("지금 색", BackgroundColor));
            choices.AddRange([("흰색", MarkStyle.White), ("연회색", "#EEEEEE"), ("연노랑", "#FFF8E1"), ("검정", MarkStyle.Black)]);
            bool picked = false;
            foreach (var (name, hex) in choices)
            {
                bool selected = !picked && hex == BackgroundColor;
                picked |= selected;
                AddSwatch(BackgroundPanel, "Background", name, hex, selected, v => BackgroundColor = v);
            }
        }
        else
        {
            BackgroundRow.Visibility = Visibility.Collapsed;
            NoteText.Visibility = Visibility.Collapsed;
        }

        Loaded += (_, _) => { InputBox.Focus(); InputBox.SelectAll(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Ok_Click(this, new RoutedEventArgs()); }
        };
    }

    public string EditedText { get; private set; } = "";
    public double TextSize { get; private set; }
    public string TextColor { get; private set; }
    public string? BackgroundColor { get; private set; }

    private static void AddSwatch(Panel panel, string group, string name, string hex, bool selected, Action<string> pick)
    {
        var dot = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 5, 0),
            Background = new SolidColorBrush(MarkPainter.ColorOf(hex)),
        };
        dot.SetResourceReference(Border.BorderBrushProperty, "Muted");
        var label = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, new TextBlock { Text = name } } };
        var radio = new RadioButton { GroupName = group, Content = label, IsChecked = selected, Margin = new Thickness(0, 3, 14, 3) };
        radio.Checked += (_, _) => pick(hex);
        panel.Children.Add(radio);
    }

    /// <summary>크기 칸의 글을 숫자로. 못 읽으면 처음 값, 범위를 벗어나면 맞춘다.</summary>
    internal static double ParseSize(string? text, double fallback)
        => double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) && v > 0
            ? Math.Clamp(v, TextOverlayEdit.MinFontSize, TextOverlayEdit.MaxFontSize) : fallback;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        EditedText = InputBox.Text.Replace("\r\n", "\n").TrimEnd('\n');
        TextSize = ParseSize(SizeBox.Text, _initialSize);
        DialogResult = true;
    }
}
