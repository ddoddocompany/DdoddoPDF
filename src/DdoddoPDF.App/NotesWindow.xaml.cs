using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>Displays the release's changelog section, or the built-in first-version summary.</summary>
public partial class NotesWindow : Window
{
    private const string InitialNotes = """
        - PDF 문서를 빠르게 열고 읽을 수 있습니다.
        - 문서 안의 글자를 검색하고 필요한 쪽을 인쇄할 수 있습니다.
        - 미리보기, 목차, 확대·축소와 전체 화면 발표를 지원합니다.
        - 마크다운 문서도 열어 볼 수 있습니다.
        """;

    private NotesWindow()
    {
        InitializeComponent();
        ThemeManager.Attach(this);
    }

    public static void ShowForRelease(Window owner, UpdateCheckResult result)
    {
        var window = new NotesWindow { Owner = owner };
        string changes = UpdateChecker.ExtractChangelogSection(result.ReleaseNotes);
        bool fallback = string.IsNullOrWhiteSpace(changes);
        string version = result.LatestVersion ?? "v0.1.0";
        window.Title = $"{version}에서 바뀐 점";
        window.Heading.Text = fallback ? "또또PDF리더 v0.1.0" : $"{version}에서 바뀐 점";
        AddMarkdown(window.Notes, fallback ? InitialNotes : changes);
        window.ShowDialog();
    }

    public static async Task ShowLatestAsync(Window owner)
    {
        var result = await UpdateChecker.CheckLatestAsync();
        ShowForRelease(owner, result.Status == UpdateStatus.NotAvailable
            ? new UpdateCheckResult(UpdateStatus.NotAvailable, "v0.1.0", null, null)
            : result);
    }

    internal static void AddMarkdown(Panel panel, string markdown)
    {
        foreach (var raw in markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
            if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                var row = new Grid { Margin = new Thickness(4, 1, 0, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(new TextBlock { Text = "•", Margin = new Thickness(0, 0, 8, 0) });
                AddInlines(text, line[2..]);
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                panel.Children.Add(row);
                continue;
            }
            AddInlines(text, line.TrimStart('#').Trim());
            if (line.StartsWith('#'))
            {
                text.FontWeight = FontWeights.SemiBold;
                text.Margin = new Thickness(0, 6, 0, 2);
            }
            panel.Children.Add(text);
        }
    }

    private static void AddInlines(TextBlock block, string text)
    {
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]*\)", "$1").Replace("`", "");
        var parts = text.Split("**");
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0) continue;
            block.Inlines.Add(i % 2 == 1 ? new Bold(new Run(parts[i])) : new Run(parts[i]));
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Close();
}
