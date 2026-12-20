using System.Windows;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>형광펜 색을 고르고 짧은 메모를 적는 창. 확인하면 <see cref="Memo"/> 와 <see cref="Color"/> 에 값이 남는다.</summary>
public partial class MemoDialog : Window
{
    public string Memo { get; private set; } = "";
    public HighlightColor Color { get; private set; }

    public MemoDialog(HighlightColor color, string memo)
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        Color = color;
        Memo = memo;
        (color switch { HighlightColor.Green => GreenOption, HighlightColor.Pink => PinkOption, _ => YellowOption }).IsChecked = true;
        MemoBox.Text = memo;
        Loaded += (_, _) =>
        {
            MemoBox.Focus();
            MemoBox.CaretIndex = MemoBox.Text.Length;
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Color = GreenOption.IsChecked == true ? HighlightColor.Green
              : PinkOption.IsChecked == true ? HighlightColor.Pink
              : HighlightColor.Yellow;
        Memo = PdfAnnotation.ClampMemo(MemoBox.Text);
        DialogResult = true;
    }
}
