using System.Windows;

namespace DdoddoPDF.App;

/// <summary>책갈피 이름(짧은 메모) 고치기.</summary>
public partial class BookmarkDialog : Window
{
    public BookmarkDialog(int page, string title)
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        Caption.Text = $"{page + 1}쪽 책갈피의 이름이나 메모 (비우면 \"{page + 1}쪽\")";
        NameBox.Text = title;
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    public string BookmarkTitle => NameBox.Text;

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
