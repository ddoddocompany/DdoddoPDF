using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DdoddoPDF.App.Services;
using DdoddoPDF.Core;
using DdoddoPDF.Core.Ai;

namespace DdoddoPDF.App;

/// <summary>인용 문구를 찾아 옮겨 간 결과.</summary>
internal enum CitationJump { NoDocument, Found, Partial, PageOnly, NotFound }

/// <summary>AI 요약 패널: 열고 닫기, 요청, 인용 이동, 인용 형광펜.</summary>
public partial class MainWindow
{
    private const double AiPanelMinWidth = 300, AiPanelMaxWidth = 600;
    private const double NarrowWindow = 920;   // 이보다 좁으면 AI 패널을 여는 동안 왼쪽 패널을 접는다

    private AiServices? _aiServices;
    private bool _aiWanted;
    private double _aiWidth = 370;
    private bool _statusLoading;
    private bool _crowded;

    internal AiServices Ai
    {
        get => _aiServices ??= AiServices.CreateDefault();
        set => _aiServices = value;
    }

    private void InitAi()
    {
        AiPanel.ModeChosen += mode =>
        {
            if (_tabs.Active is not { Doc: not null } tab) return;
            AiPanel.SaveInputs(tab.Ai);
            tab.Ai.Mode = mode;
            tab.Ai.Notice = "";
            RenderAiPanel();
        };
        AiPanel.StartRequested += async () => await StartAiAsync();
        AiPanel.CancelRequested += CancelAi;
        AiPanel.CloseRequested += () => SetAiPanel(false);
        AiPanel.SettingsRequested += ShowProPlan;
        AiPanel.CitationClicked += async (page, quote) => await JumpToCitationAsync(page, quote);
        AiPanel.HighlightClicked += async (page, quote) => await HighlightCitationAsync(page, quote);
        AiPanel.CopyRequested += CopyAiResult;
        AiSplitter.DragCompleted += (_, _) => _aiWidth = AiColumn.ActualWidth;
        SizeChanged += (_, e) =>
        {
            if (!_aiWanted || !e.WidthChanged) return;
            UpdateAiLayout();
            // 왼쪽 패널은 좁음·넓음이 바뀔 때만 다시 잡는다(끌어 맞춘 너비를 지킨다).
            if (_crowded != AiCrowdsSidePanel) { _crowded = AiCrowdsSidePanel; ShowPanel(_panelWanted); }
        };
    }

    // ---------- 열고 닫기 ----------

    private void AiButton_Click(object sender, RoutedEventArgs e) => SetAiPanel(AiButton.IsChecked == true);

    private void ToggleAiPanel() => SetAiPanel(!_aiWanted);

    private bool AiPanelOpen => AiPanel.Visibility == Visibility.Visible;

    internal void SetAiPanel(bool open)
    {
        if (open && (_doc == null || _fullScreen)) open = false;
        _aiWanted = open;
        _crowded = AiCrowdsSidePanel;
        UpdateAiPanel();
        ShowPanel(_panelWanted);
        if (!open) FocusContent();
        else AiPanel.Focus();
    }

    /// <summary>탭·전체 화면이 바뀔 때: 보일지 정하고 그 탭의 내용을 그린다.</summary>
    private void UpdateAiPanel()
    {
        bool show = _aiWanted && _doc != null && !_fullScreen;
        AiButton.IsEnabled = _doc != null;
        AiButton.IsChecked = show;
        if (!show && AiColumn.ActualWidth > 0 && AiPanelOpen) _aiWidth = AiColumn.ActualWidth;
        AiPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        AiSplitter.Visibility = AiPanel.Visibility;
        UpdateAiLayout();
        if (!show) return;
        RenderAiPanel();
        _ = RefreshProStatusAsync();
    }

    private void UpdateAiLayout()
    {
        bool show = AiPanel.Visibility == Visibility.Visible;
        double window = ActualWidth > 0 ? ActualWidth : Width;
        double left = AiCrowdsSidePanel ? 0 : PanelColumn.Width.Value;
        // 왼쪽 패널을 넓게 끌어 둔 채 창이 작아지면 AI 패널이 창 밖으로 밀리므로 왼쪽을 줄인다.
        double leftRoom = Math.Max(PanelMinWidth, window - AiPanelMinWidth - 230);
        if (show && left > leftRoom) PanelColumn.Width = new GridLength(left = leftRoom);
        double room = window - left - 340;   // 본문이 남을 자리
        AiColumn.MinWidth = show ? AiPanelMinWidth : 0;
        AiColumn.MaxWidth = show ? AiPanelMaxWidth : 0;
        AiColumn.Width = new GridLength(show ? Math.Clamp(Math.Min(_aiWidth, room), AiPanelMinWidth, AiPanelMaxWidth) : 0);
    }

    /// <summary>창이 좁을 때 AI 패널이 열려 있으면 왼쪽 패널은 잠시 접는다.</summary>
    private bool AiCrowdsSidePanel => _aiWanted && !_fullScreen && (ActualWidth > 0 ? ActualWidth : Width) < NarrowWindow;

    private void RenderAiPanel()
    {
        if (!AiPanelOpen || _tabs.Active is not { Doc: { } doc } tab) return;
        AiPanel.Show(tab.Ai, doc.PageCount);
        string mode = Ai.ActiveMode;
        AiPanel.ShowConnection(mode, mode switch
        {
            "byok" => "BYOK 연결됨",
            "pro" => Ai.LastStatus is { } s ? $"Pro 잔여 {s.CreditsRemaining} / {s.CreditsLimit}회" : "Pro 등록됨",
            _ => "연결 안 됨",
        });
    }

    private async Task RefreshProStatusAsync()
    {
        if (_statusLoading || Ai.LastStatus != null || Ai.ActiveMode != "pro" || !Ai.ProAvailable) return;
        _statusLoading = true;
        try { Ai.LastStatus = await Ai.CreatePro().GetStatusAsync(); }
        catch (Exception ex) when (AiServices.Describe(ex) != null) { /* 요약할 때 다시 알린다 */ }
        finally { _statusLoading = false; }
        RenderAiPanel();
    }

    private void ShowProPlan()
    {
        new ProPlanWindow(Ai) { Owner = this }.ShowDialog();
        RenderAiPanel();
        _ = RefreshProStatusAsync();
    }

    // ---------- 요청 ----------

    internal async Task StartAiAsync()
    {
        if (_tabs.Active is not { Doc: { } doc } tab) return;
        var state = tab.Ai;
        if (state.Running != null) return;
        AiPanel.SaveInputs(state);
        state.Notice = "";
        var mode = state.Mode;

        string provider = Ai.ActiveMode;
        if (provider == "none") { Notice("먼저 설정·플랜에서 Gemini API 키를 넣거나 Pro 를 등록해 주세요."); return; }
        string question = state.Question.Trim();
        if (mode == AiMode.Qa && question.Length == 0) { Notice("질문을 입력해 주세요."); return; }
        int from = 1, to = doc.PageCount;
        if (state.Scope == AiScope.Direct
            && !(int.TryParse(state.From, out from) && int.TryParse(state.To, out to) && from >= 1 && to >= from && to <= doc.PageCount))
        {
            Notice($"쪽 범위를 1부터 {doc.PageCount} 사이로, 시작이 끝보다 크지 않게 넣어 주세요.");
            return;
        }

        var cancel = new CancellationTokenSource();
        state.Running = cancel;
        state.RunningMode = mode;
        state.Busy = "문서에서 글자를 읽는 중";
        RenderAiPanel();
        bool sent = false;
        string range = "";
        try
        {
            var text = state.Scope == AiScope.Nearby
                ? await PdfTextExtractor.ExtractNearbyAsync(doc, Pages.CurrentPage + 1, cancellationToken: cancel.Token)
                : await PdfTextExtractor.ExtractAsync(doc, from, to, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if (text.ExceedsLimit)
            {
                // 보내지 않고 범위를 좁히게 한다.
                if (state.Scope == AiScope.Nearby) state.Notice = "이 쪽은 글이 너무 많아 보낼 수 없어요. 다른 쪽에서 다시 해 주세요.";
                else
                {
                    state.Scope = AiScope.Nearby;
                    state.Notice = $"한 번에 보낼 수 있는 것은 {PdfTextExtractor.MaxPages}쪽, 35만 자까지예요. 범위를 '현재 쪽 주변'으로 바꿨어요. "
                        + "이대로 다시 시작하거나 '직접 입력'으로 구간을 정해 주세요.";
                }
                return;
            }
            if (!text.HasText)
            {
                state.Notice = "이미지 기반 PDF는 텍스트 추출이 어렵습니다. 글자를 끌어서 고를 수 있는 PDF에서 써 주세요. (전송하지 않았어요)";
                return;
            }

            range = $"{text.RangeLabel} 기준";
            state.Busy = $"{text.RangeLabel}을 보냈어요. 답을 기다리는 중 (최대 1분)";
            RenderAiPanel();
            var request = new AiRequest(mode, text.Text, mode == AiMode.Qa ? question : "");
            IAiProvider ai = provider == "pro" ? Ai.CreatePro() : Ai.CreateByok();
            sent = true;
            var response = await ai.AnalyzeAsync(request, cancel.Token);
            state.Outcomes[mode] = new AiOutcome(response.Result, null, range);
            if (provider == "pro" && response is { CreditsUsed: { } used, CreditsLimit: { } limit })
                Ai.LastStatus = (Ai.LastStatus ?? new LicenseStatus("", "active", 0, limit, "", 0, 0)) with { CreditsUsed = used, CreditsLimit = limit };
        }
        catch (OperationCanceledException)
        {
            state.Notice = sent && provider == "pro"
                ? "취소했어요. 서버가 이미 처리했다면 1회가 차감될 수 있어요."
                : "취소했어요.";
            if (sent && provider == "pro") Ai.LastStatus = null;
        }
        catch (Exception ex) when (AiServices.Describe(ex) is not null)
        {
            state.Outcomes[mode] = new AiOutcome(null, AiServices.Describe(ex), range);
            if (ex is AiException { Kind: AiErrorKind.CreditsExhausted }) Ai.LastStatus = null;
        }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException)
        {
            state.Notice = "문서의 글자를 읽지 못했어요.";
        }
        finally
        {
            state.Running = null;
            state.Busy = "";
            cancel.Dispose();
            if (ReferenceEquals(_tabs.Active, tab))
            {
                RenderAiPanel();
                _ = RefreshProStatusAsync();
            }
        }

        void Notice(string message)
        {
            state.Notice = message;
            RenderAiPanel();
        }
    }

    private void CancelAi() => _tabs.Active?.Ai.Running?.Cancel();

    private static void CancelAi(DocTab tab) => tab.Ai.Running?.Cancel();

    /// <summary>패널 안에 초점이 있을 때의 Esc: 진행 중이면 취소, 아니면 닫기.</summary>
    private void EscapeAiPanel()
    {
        if (_tabs.Active?.Ai.Running != null) CancelAi();
        else SetAiPanel(false);
    }

    private void CopyAiResult(string text)
    {
        try { Clipboard.SetDataObject(text, true); Toast.Show("결과를 복사했어요", true); }
        catch (ExternalException) { Toast.Show("복사하지 못했어요", false); }
    }

    // ---------- 인용 ----------

    /// <summary>page(1부터)쪽으로 옮기고, 그 쪽에서 quote 를 찾아 잠시 강조한다.</summary>
    internal async Task<CitationJump> JumpToCitationAsync(int page, string quote)
    {
        if (_tabs.Active is not { Doc: { } doc } tab || page < 1 || page > doc.PageCount) return CitationJump.NoDocument;
        Pages.CancelRegionCapture();
        Pages.GoToPage(page - 1);
        if (string.IsNullOrWhiteSpace(quote)) return CitationJump.PageOnly;
        try
        {
            if (await LocateQuoteAsync(doc, page - 1, quote) is not { } found)
            {
                Toast.Show($"{page}쪽으로 옮겼지만 인용 문구를 찾지 못했어요", false);
                return CitationJump.NotFound;
            }
            if (!ReferenceEquals(_tabs.Active, tab)) return CitationJump.NoDocument;
            Pages.ShowMatch(new SearchMatch(page - 1, found.Match.Start, found.Match.Count, found.Rects));
            Pages.FlashCitation(page - 1, found.Rects);
            return found.Match.Exact ? CitationJump.Found : CitationJump.Partial;
        }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException) { return CitationJump.NotFound; }
    }

    /// <summary>인용 문구에 형광펜을 칠해 남긴다(주석 저장소). 문구를 못 찾으면 칠하지 않는다.</summary>
    internal async Task<bool> HighlightCitationAsync(int page, string quote)
    {
        var jump = await JumpToCitationAsync(page, quote);
        if (jump is not (CitationJump.Found or CitationJump.Partial)) return false;
        if (_tabs.Active is not { Doc: { } doc } tab) return false;
        try
        {
            if (await LocateQuoteAsync(doc, page - 1, quote) is not { } found || !ReferenceEquals(_tabs.Active, tab)) return false;
            switch (Pages.AddHighlightRects(page - 1, found.Rects))
            {
                case true: Toast.Show($"{page}쪽에 형광펜을 칠했어요", true); return true;
                case false: Toast.Show("이미 칠해 둔 곳이에요", true); return true;
                default: Toast.Show("형광펜을 칠하지 못했어요", false); return false;
            }
        }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException)
        {
            Toast.Show("형광펜을 칠하지 못했어요", false);
            return false;
        }
    }

    private static async Task<(QuoteMatch Match, IReadOnlyList<TextRect> Rects)?> LocateQuoteAsync(PdfDocument doc, int index, string quote)
    {
        var codes = await doc.GetPageCodePointsAsync(index);
        if (QuoteLocator.Find(codes, quote) is not { } match) return null;
        var rects = await doc.GetTextRectsAsync(index, match.Start, match.Count);
        return rects.Count == 0 ? null : (match, rects);
    }
}
