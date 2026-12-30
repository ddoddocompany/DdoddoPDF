using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DdoddoPDF.Core.Ai;

namespace DdoddoPDF.App;

/// <summary>요약할 범위.</summary>
public enum AiScope { All, Nearby, Direct }

/// <summary>결과 하나(방식마다 따로 남긴다). Error 가 있으면 Result 는 없다.</summary>
internal sealed record AiOutcome(AiSummaryResult? Result, string? Error, string RangeLabel);

/// <summary>탭(문서) 하나의 AI 패널 상태. 다른 문서의 결과가 섞이지 않게 탭마다 둔다.</summary>
internal sealed class AiTabState
{
    public AiMode Mode;
    public AiScope Scope;
    public string From = "", To = "", Question = "";
    public string Notice = "";
    public string Busy = "";
    public CancellationTokenSource? Running;
    public AiMode RunningMode;
    public Dictionary<AiMode, AiOutcome> Outcomes { get; } = [];
}

/// <summary>오른쪽 AI 패널의 화면. 요청과 문서 이동은 <see cref="MainWindow"/> 가 한다.</summary>
public partial class AiPanelControl : UserControl
{
    private bool _loading;

    public AiPanelControl()
    {
        InitializeComponent();
        SummaryTab.IsChecked = true;
        // 제목 줄, 상태 줄, 결과가 보일 자리를 뺀 만큼만 입력 부분이 쓴다.
        SizeChanged += (_, e) => InputScroll.MaxHeight = Math.Max(96, e.NewSize.Height - 150);
    }

    public event Action<AiMode>? ModeChosen;
    public event Action? StartRequested;
    public event Action? CancelRequested;
    public event Action? CloseRequested;
    public event Action? SettingsRequested;
    public event Action<int, string>? CitationClicked;
    public event Action<int, string>? HighlightClicked;
    public event Action<string>? CopyRequested;

    public AiScope Scope => ScopeNearby.IsChecked == true ? AiScope.Nearby : ScopeDirect.IsChecked == true ? AiScope.Direct : AiScope.All;

    /// <summary>입력한 것을 탭 상태에 옮겨 둔다.</summary>
    internal void SaveInputs(AiTabState state)
    {
        state.Scope = Scope;
        state.From = FromBox.Text.Trim();
        state.To = ToBox.Text.Trim();
        state.Question = QuestionBox.Text;
    }

    /// <summary>탭 상태를 화면에 그린다. pageCount 를 넘는 인용에는 이동 단추를 두지 않는다.</summary>
    internal void Show(AiTabState state, int pageCount)
    {
        _loading = true;
        SummaryTab.IsChecked = state.Mode == AiMode.Summary;
        ContractTab.IsChecked = state.Mode == AiMode.Contract;
        QaTab.IsChecked = state.Mode == AiMode.Qa;
        (state.Scope switch { AiScope.Nearby => ScopeNearby, AiScope.Direct => ScopeDirect, _ => ScopeAll }).IsChecked = true;
        FromBox.Text = state.From;
        ToBox.Text = state.To;
        if (QuestionBox.Text != state.Question) QuestionBox.Text = state.Question;
        _loading = false;

        RangePanel.Visibility = state.Scope == AiScope.Direct ? Visibility.Visible : Visibility.Collapsed;
        QuestionPanel.Visibility = state.Mode == AiMode.Qa ? Visibility.Visible : Visibility.Collapsed;
        StartButton.Content = state.Mode switch { AiMode.Contract => "점검 시작", AiMode.Qa => "질문 보내기", _ => "요약 시작" };

        bool busy = state.Running != null;
        StartButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        BusyPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BusyText.Text = busy ? $"{ModeName(state.RunningMode)}: {state.Busy}" : "";
        NoticeText.Text = state.Notice;
        NoticeBox.Visibility = state.Notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        Results.Children.Clear();
        if (state.Outcomes.TryGetValue(state.Mode, out var outcome)) ShowOutcome(state.Mode, outcome, pageCount);
        else if (!busy) Results.Children.Add(Muted(state.Mode switch
        {
            AiMode.Contract => "위약금, 자동 갱신, 책임 제한처럼 살펴볼 조항을 쪽 번호와 함께 뽑아요.",
            AiMode.Qa => "열린 문서 내용만 근거로 답해요. 문서에 없으면 없다고 알려 줘요.",
            _ => "세 줄 결론과 핵심 요점을 쪽 번호와 함께 정리해요.",
        }));
    }

    /// <summary>아래 상태 줄과 전송 안내. 연결이 없으면 시작 방법을 알려 준다.</summary>
    internal void ShowConnection(string mode, string status)
    {
        ConnectionText.Text = status;
        PrivacyText.Text = mode switch
        {
            "byok" => "고른 범위의 글자가 내 키로 Google Gemini 에 전송돼요.",
            "pro" => "고른 범위의 글자가 또또PDF Pro 서버를 거쳐 Google Gemini 에 전송돼요.",
            _ => "설정·플랜에서 Gemini API 키를 넣거나 Pro 를 등록하면 쓸 수 있어요.",
        };
    }

    private static string ModeName(AiMode mode) => mode switch { AiMode.Contract => "계약서 점검", AiMode.Qa => "문서 Q&A", _ => "핵심 요약" };

    private void ShowOutcome(AiMode mode, AiOutcome outcome, int pageCount)
    {
        if (outcome.Error != null)
        {
            var error = Text(outcome.Error);
            error.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            Results.Children.Add(error);
            return;
        }
        if (outcome.Result is not { } result) return;

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var copy = SmallButton("결과 복사", "결과를 글로 복사");
        copy.Click += (_, _) => CopyRequested?.Invoke(ToPlainText(mode, result));
        DockPanel.SetDock(copy, Dock.Right);
        head.Children.Add(copy);
        head.Children.Add(Muted(outcome.RangeLabel));
        Results.Children.Add(head);

        if (result.Title.Length > 0)
        {
            var title = Text(result.Title);
            title.FontSize = 16;
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 0, 0, 6);
            Results.Children.Add(title);
        }

        if (result.Tldr.Count > 0)
        {
            Results.Children.Add(Heading(mode == AiMode.Contract ? "총평" : "결론"));
            foreach (var line in result.Tldr) Results.Children.Add(Text("• " + line, new Thickness(0, 0, 0, 4)));
        }

        if (result.Bullets.Count > 0)
        {
            Results.Children.Add(Heading("핵심 요점"));
            foreach (var b in result.Bullets) Results.Children.Add(Item([Text(b.Text)], b.Page, b.Quote, pageCount));
        }

        if (mode == AiMode.Contract)
        {
            Results.Children.Add(Heading("살펴볼 조항"));
            if (result.Risks.Count == 0) Results.Children.Add(Muted("눈에 띄는 주의 조항을 찾지 못했어요."));
            foreach (var r in result.Risks.OrderBy(r => r.Level))
            {
                var title = new DockPanel();
                var badge = RiskBadge(r.Level);
                DockPanel.SetDock(badge, Dock.Left);
                title.Children.Add(badge);
                var name = Text(r.Title);
                name.FontWeight = FontWeights.SemiBold;
                title.Children.Add(name);
                Results.Children.Add(Item([title, Text(r.Detail, new Thickness(0, 3, 0, 0))], r.Page, r.Quote, pageCount));
            }
            Results.Children.Add(Muted("참고용이에요. 법률 자문이 아니니 중요한 계약은 전문가에게 확인하세요."));
        }

        if (result.Answer.Length > 0)
        {
            Results.Children.Add(Heading("답변"));
            Results.Children.Add(Text(result.Answer));
        }

        if (result.Citations.Count > 0)
        {
            Results.Children.Add(Heading("근거"));
            foreach (var c in result.Citations)
                Results.Children.Add(Item([Muted(c.Quote.Length > 0 ? $"“{c.Quote}”" : "해당 쪽")], c.Page, c.Quote, pageCount));
        }
    }

    // 항목 하나: 글 + [p.N] 단추 + 형광펜 단추. 쪽을 알 수 없으면 단추를 두지 않는다.
    private Border Item(UIElement[] content, int page, string quote, int pageCount)
    {
        var stack = new StackPanel();
        foreach (var element in content) stack.Children.Add(element);
        if (page >= 1 && page <= pageCount)
        {
            var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            var jump = SmallButton($"p.{page}", quote.Length > 0 ? $"{page}쪽으로 이동: “{quote}”" : $"{page}쪽으로 이동");
            jump.Tag = new AiCitation(page, quote);
            jump.SetResourceReference(Control.ForegroundProperty, "Accent");
            jump.FontWeight = FontWeights.SemiBold;
            jump.Click += (_, _) => CitationClicked?.Invoke(page, quote);
            actions.Children.Add(jump);
            if (quote.Length > 0)
            {
                var mark = SmallButton("형광펜", "이 문구에 형광펜을 칠해 남겨 두기");
                mark.Tag = new AiCitation(page, quote);
                mark.Margin = new Thickness(6, 0, 0, 0);
                mark.Click += (_, _) => HighlightClicked?.Invoke(page, quote);
                actions.Children.Add(mark);
            }
            stack.Children.Add(actions);
        }
        var border = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 6, 0, 8), Child = stack };
        border.SetResourceReference(Border.BorderBrushProperty, "Line");
        return border;
    }

    private static Button SmallButton(string text, string tip)
        => new() { Content = text, ToolTip = tip, Padding = new Thickness(8, 1, 8, 2), FontSize = 12.5 };

    private static TextBlock Text(string text, Thickness margin = default)
        => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin, LineHeight = 21 };

    private static TextBlock Muted(string text)
    {
        var block = Text(text, new Thickness(0, 2, 0, 2));
        block.FontSize = 13;
        block.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return block;
    }

    private static TextBlock Heading(string text)
    {
        var block = Text(text, new Thickness(0, 12, 0, 4));
        block.FontWeight = FontWeights.SemiBold;
        block.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        return block;
    }

    // 흰 글자와의 대비가 4.5:1 이상인 고정 색. 밝은 화면·어두운 화면에서 같다.
    private static Border RiskBadge(RiskLevel level)
    {
        var (label, color) = level switch
        {
            RiskLevel.High => ("높음", Color.FromRgb(0xB3, 0x26, 0x1E)),
            RiskLevel.Medium => ("보통", Color.FromRgb(0x8A, 0x53, 0x00)),
            _ => ("참고", Color.FromRgb(0x4B, 0x55, 0x63)),
        };
        return new Border
        {
            Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 0, 8, 1),
            Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = label, Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold },
        };
    }

    /// <summary>복사용 글. 쪽 번호는 [p.N] 으로 붙인다.</summary>
    internal static string ToPlainText(AiMode mode, AiSummaryResult result)
    {
        var sb = new StringBuilder();
        static string P(int page) => page > 0 ? $" [p.{page}]" : "";
        if (result.Title.Length > 0) sb.AppendLine(result.Title).AppendLine();
        foreach (var line in result.Tldr) sb.AppendLine("• " + line);
        if (result.Bullets.Count > 0) sb.AppendLine().AppendLine("핵심 요점");
        foreach (var b in result.Bullets) sb.AppendLine($"- {b.Text}{P(b.Page)}");
        if (mode == AiMode.Contract && result.Risks.Count > 0) sb.AppendLine().AppendLine("살펴볼 조항");
        foreach (var r in result.Risks.OrderBy(r => r.Level))
            sb.AppendLine($"- [{r.Level switch { RiskLevel.High => "높음", RiskLevel.Medium => "보통", _ => "참고" }}] {r.Title}: {r.Detail}{P(r.Page)}");
        if (result.Answer.Length > 0) sb.AppendLine().AppendLine(result.Answer);
        foreach (var c in result.Citations) sb.AppendLine($"  “{c.Quote}”{P(c.Page)}");
        return sb.ToString().Trim();
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        var mode = ReferenceEquals(sender, ContractTab) ? AiMode.Contract : ReferenceEquals(sender, QaTab) ? AiMode.Qa : AiMode.Summary;
        ((System.Windows.Controls.Primitives.ToggleButton)sender).IsChecked = true;   // 다시 눌러도 꺼지지 않는다
        ModeChosen?.Invoke(mode);
    }

    private void Scope_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || RangePanel == null) return;
        RangePanel.Visibility = Scope == AiScope.Direct ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Question_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            int at = QuestionBox.SelectionStart;
            QuestionBox.SelectedText = Environment.NewLine;
            QuestionBox.SelectionStart = at + Environment.NewLine.Length;
            QuestionBox.SelectionLength = 0;
        }
        else if (StartButton.IsEnabled) StartRequested?.Invoke();
    }

    private void Start_Click(object sender, RoutedEventArgs e) => StartRequested?.Invoke();
    private void Cancel_Click(object sender, RoutedEventArgs e) => CancelRequested?.Invoke();
    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
    private void Settings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
}
