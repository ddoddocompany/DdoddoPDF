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
        - 높은 해상도 모니터에서도 잘 읽히도록 글자와 단추를 키웠어요.
        - 왼쪽 목차 패널이 넓어졌고, 긴 제목은 줄을 바꿔 보여 줘요. 마우스를 올리면 전체 제목이 보여요.
        - 어두운 화면에서 확대 비율, 탭, 목차, 메뉴의 글자가 잘 안 보이던 문제를 고쳤어요.
        - 마크다운 문서에서 찾으면 일치하는 곳이 모두 노랗게 표시되고, 지금 보고 있는 곳은 주황색으로 보여요.
        - 마크다운 안에 `docs/guide.md` 처럼 상대 경로로 적은 `.md` 링크를 누르면 새 탭에서 열려요.
        - PDF에서 글자를 고르고 마우스 오른쪽 버튼(또는 `Ctrl+H`)으로 형광펜을 칠할 수 있어요. 노랑, 초록, 분홍 중에서 고르고 짧은 메모도 붙일 수 있어요.
        - 형광펜과 메모는 PDF 파일을 고치지 않고 내 컴퓨터에 따로 저장돼요. 같은 PDF를 다시 열면 그대로 나타나요.
        """;

    private static string CurrentVersion => "v" + AppInfo.GetDisplayVersion();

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
        string version = result.LatestVersion ?? CurrentVersion;
        window.Title = $"{version}에서 바뀐 점";
        window.Heading.Text = fallback ? $"또또PDF리더 {CurrentVersion}" : $"{version}에서 바뀐 점";
        AddMarkdown(window.Notes, fallback ? InitialNotes : changes);
        window.ShowDialog();
    }

    public static async Task ShowLatestAsync(Window owner)
    {
        var result = await UpdateChecker.CheckLatestAsync();
        ShowForRelease(owner, result.Status == UpdateStatus.NotAvailable
            ? new UpdateCheckResult(UpdateStatus.NotAvailable, CurrentVersion, null, null)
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
