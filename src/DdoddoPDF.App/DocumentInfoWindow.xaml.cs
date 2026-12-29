using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>파일과 PDF 가 적어 둔 문서 정보를 보여 준다. 값은 읽기 전용이고 복사할 수 있다.</summary>
public partial class DocumentInfoWindow : Window
{
    private const string None = "(없음)";

    internal sealed record Row(string Label, string Value);
    internal sealed record Section(string Title, IReadOnlyList<Row> Rows);

    internal DocumentInfoWindow(IReadOnlyList<Section> sections)
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        foreach (var section in sections) Groups.Children.Add(BuildSection(section));
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>창에 넣을 항목. page 는 0부터, pageSize 는 포인트.</summary>
    internal static IReadOnlyList<Section> Describe(string path, long? fileBytes, int pageCount, int page,
        (double Width, double Height) pageSize, string pageSizeText, PdfMetadata meta)
    {
        static string Or(string value) => value.Length > 0 ? value : None;
        var (w, h) = pageSize;
        string points = string.Create(CultureInfo.InvariantCulture, $"{w:0.#} × {h:0.#} pt");
        return
        [
            new("파일",
            [
                new("파일 이름", Path.GetFileName(path)),
                new("위치", Path.GetDirectoryName(path) ?? ""),
                new("파일 크기", fileBytes is { } b ? FileSizeText(b) : "알 수 없음"),
                new("PDF 버전", meta.Version.Length > 0 ? meta.Version : "알 수 없음"),
            ]),
            new("쪽",
            [
                new("쪽 수", $"{pageCount}쪽"),
                new($"{page + 1}쪽 크기", $"{pageSizeText}  ({points})"),
            ]),
            new("문서 속성",
            [
                new("제목", Or(meta.Title)),
                new("작성자", Or(meta.Author)),
                new("주제", Or(meta.Subject)),
                new("키워드", Or(meta.Keywords)),
                new("만든 프로그램", Or(meta.Creator)),
                new("PDF 변환 도구", Or(meta.Producer)),
            ]),
        ];
    }

    /// <summary>"1.4 MB (1,468,006 바이트)".</summary>
    internal static string FileSizeText(long bytes)
    {
        var c = CultureInfo.InvariantCulture;
        string exact = bytes.ToString("#,0", c) + " 바이트";
        if (bytes < 1024) return exact;
        string[] units = ["KB", "MB", "GB", "TB"];
        double v = bytes / 1024.0;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return $"{v.ToString("0.#", c)} {units[u]} ({exact})";
    }

    private UIElement BuildSection(Section section)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < section.Rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = section.Rows[i].Label, Margin = new Thickness(0, 3, 8, 3), TextWrapping = TextWrapping.Wrap };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var value = new TextBox { Text = section.Rows[i].Value, Style = (Style)FindResource("ReadValue"), Margin = new Thickness(0, 3, 0, 3) };
            System.Windows.Automation.AutomationProperties.SetName(value, section.Rows[i].Label);
            Grid.SetRow(label, i); Grid.SetRow(value, i); Grid.SetColumn(value, 1);
            grid.Children.Add(label); grid.Children.Add(value);
        }
        var title = new TextBlock { Text = section.Title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        var box = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 10),
            Child = new StackPanel { Children = { title, grid } },
        };
        box.SetResourceReference(Border.BorderBrushProperty, "Line");
        return box;
    }
}
