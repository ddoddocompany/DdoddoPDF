using System.Windows;
using System.Windows.Controls;
using DdoddoPDF.App.Services;
using DdoddoPDF.Core;
using DdoddoPDF.Core.Ai;

namespace DdoddoPDF.App;

/// <summary>AI 요약 설정·플랜: 무료 / Pro / BYOK 비교, 내 키 저장·시험·삭제, Pro 활성화·조회·해제·결제.</summary>
public partial class ProPlanWindow : Window
{
    private readonly AiServices _ai;
    private readonly CancellationTokenSource _closing = new();
    private bool _busy;

    internal ProPlanWindow(AiServices ai)
    {
        _ai = ai;
        InitializeComponent();
        ThemeManager.Attach(this);
        MaxHeight = Math.Min(MaxHeight, SystemParameters.WorkArea.Height);
        ModelBox.Text = ai.Settings.AiModelId;
        if (ai.ActiveMode == "pro") Tabs.SelectedItem = ProTab;
        Closed += (_, _) => _closing.Cancel();
        Refresh();
    }

    internal string Message => MessageText.Text;

    private void Refresh()
    {
        bool hasKey = _ai.Keys.HasGeminiKey, hasLicense = _ai.Keys.HasLicenseKey;
        string mode = _ai.ActiveMode;
        ActiveText.Text = "AI 요약에 쓰는 방식: " + mode switch { "byok" => "내 Gemini API 키", "pro" => "Pro 구독", _ => "아직 없음" };

        ByokState.Text = hasKey ? "키가 이 PC 에 저장되어 있어요. 바꾸려면 새 키를 넣고 저장하세요." : "저장된 키가 없어요.";
        DeleteKeyButton.IsEnabled = hasKey && !_busy;
        UseByokButton.IsEnabled = hasKey && mode != "byok" && !_busy;
        SaveKeyButton.IsEnabled = TestKeyButton.IsEnabled = !_busy;

        bool available = _ai.ProAvailable;
        var status = _ai.LastStatus;
        ProState.Text = !available ? "Pro 구독은 아직 준비 중이에요. 열리면 이 화면에서 바로 쓸 수 있어요."
            : status != null && hasLicense
                ? $"{status.PlanName} · 이번 달 남은 횟수 {status.CreditsRemaining} / {status.CreditsLimit}회"
                    + (status.DevicesLimit > 0 ? $" · 등록한 PC {status.DevicesActive} / {status.DevicesLimit}대" : "")
            : hasLicense ? "이 PC 에 라이선스가 등록되어 있어요." : "결제한 뒤 받은 라이선스 키를 넣고 활성화하세요.";
        ActivateButton.IsEnabled = available && !_busy;
        LicenseBox.IsEnabled = available;
        StatusButton.IsEnabled = available && hasLicense && !_busy;
        DeactivateButton.IsEnabled = available && hasLicense && !_busy;
        UseProButton.IsEnabled = hasLicense && mode != "pro" && !_busy;

        BuyAnnualButton.IsEnabled = _ai.AnnualCheckoutUrl != null;
        BuyMonthlyButton.IsEnabled = _ai.MonthlyCheckoutUrl != null;
        CheckoutNote.Text = BuyAnnualButton.IsEnabled || BuyMonthlyButton.IsEnabled ? "" : "결제 페이지는 준비 중이에요.";
    }

    private void Say(string message) => MessageText.Text = message;

    // 한 번에 하나만. 창을 닫으면 진행 중인 요청도 취소한다.
    private async Task RunAsync(string working, Func<CancellationToken, Task<string>> work)
    {
        if (_busy) return;
        _busy = true;
        Say(working);
        Refresh();
        try { Say(await work(_closing.Token)); }
        catch (OperationCanceledException) { Say("취소했어요."); }
        catch (Exception ex) when (AiServices.Describe(ex) is not null) { Say(AiServices.Describe(ex)!); }
        finally { _busy = false; Refresh(); }
    }

    // ---------- 내 키 ----------

    private void SaveModel()
    {
        string model = ByokGeminiProvider.NormalizeModel(ModelBox.Text);
        ModelBox.Text = model;
        if (model != _ai.Settings.AiModelId) _ai.Save(_ai.Settings with { AiModelId = model });
    }

    private async void SaveKey_Click(object sender, RoutedEventArgs e) => await SaveKeyAsync();

    internal Task SaveKeyAsync() => RunAsync("저장하는 중…", _ =>
    {
        SaveModel();
        string key = KeyBox.Password.Trim();
        if (key.Length == 0)
            return Task.FromResult(_ai.Keys.HasGeminiKey ? "모델 설정을 저장했어요." : "API 키를 넣어 주세요.");
        if (!ByokGeminiProvider.LooksLikeKey(key))
            return Task.FromResult("API 키 모양이 올바르지 않아요. 복사한 키를 그대로 붙여 넣어 주세요.");
        _ai.Keys.SetGeminiKey(key);
        KeyBox.Clear();
        _ai.SetMode("byok");
        return Task.FromResult("키를 암호화해 저장했어요. '연결 테스트'로 확인할 수 있어요.");
    });

    private async void TestKey_Click(object sender, RoutedEventArgs e) => await TestKeyAsync();

    internal Task TestKeyAsync() => RunAsync("연결을 확인하는 중…", async token =>
    {
        SaveModel();
        string typed = KeyBox.Password.Trim();
        if (typed.Length == 0 && !_ai.Keys.HasGeminiKey) return "API 키를 넣어 주세요.";
        await _ai.CreateByok(typed.Length > 0 ? typed : null).TestAsync(token);
        return typed.Length > 0 ? "연결에 성공했어요. '저장'을 눌러야 키가 남아요." : "저장한 키로 연결에 성공했어요.";
    });

    private async void DeleteKey_Click(object sender, RoutedEventArgs e) => await DeleteKeyAsync();

    internal Task DeleteKeyAsync() => RunAsync("지우는 중…", _ =>
    {
        _ai.Keys.SetGeminiKey(null);
        KeyBox.Clear();
        if (_ai.Settings.AiModeProvider == "byok") _ai.SetMode(_ai.Keys.HasLicenseKey ? "pro" : "none");
        return Task.FromResult("저장한 키를 지웠어요.");
    });

    private void UseByok_Click(object sender, RoutedEventArgs e) => Use("byok");
    private void UsePro_Click(object sender, RoutedEventArgs e) => Use("pro");

    private void Use(string mode)
    {
        _ai.SetMode(mode);
        Say(mode == "pro" ? "AI 요약에 Pro 구독을 써요." : "AI 요약에 내 키를 써요.");
        Refresh();
    }

    private void KeyPage_Click(object sender, RoutedEventArgs e)
    {
        if (!AiServices.OpenWebPage(AiDefaults.GeminiKeyPageUrl)) Say($"브라우저를 열지 못했어요. {AiDefaults.GeminiKeyPageUrl}");
    }

    // ---------- Pro ----------

    private async void Activate_Click(object sender, RoutedEventArgs e) => await ActivateAsync();

    internal Task ActivateAsync() => RunAsync("활성화하는 중…", async token =>
    {
        string key = LicenseBox.Text.Trim().ToUpperInvariant();
        if (key.Length == 0) return "라이선스 키를 넣어 주세요.";
        _ai.LastStatus = await _ai.CreatePro(key).ActivateAsync(Environment.MachineName, token);
        _ai.Keys.SetLicenseKey(key);   // 서버가 받아 준 키만 저장한다
        LicenseBox.Clear();
        _ai.SetMode("pro");
        return "이 PC 를 등록했어요. 이제 AI 요약을 쓸 수 있어요.";
    });

    private async void Status_Click(object sender, RoutedEventArgs e) => await CheckStatusAsync();

    internal Task CheckStatusAsync() => RunAsync("조회하는 중…", async token =>
    {
        _ai.LastStatus = null;
        _ai.LastStatus = await _ai.CreatePro().GetStatusAsync(token);
        return "최신 상태를 가져왔어요.";
    });

    private async void Deactivate_Click(object sender, RoutedEventArgs e) => await DeactivateAsync();

    internal Task DeactivateAsync() => RunAsync("해제하는 중…", async token =>
    {
        string message = "이 PC 를 해제했어요. 다른 PC 에서 같은 키를 쓸 수 있어요.";
        try { await _ai.CreatePro().DeactivateAsync(token); }
        catch (AiException ex) when (ex.Kind is AiErrorKind.InvalidKey or AiErrorKind.LicenseInactive or AiErrorKind.DeviceNotActivated)
        {
            // 서버에 풀 자리가 없는 상태. 이 PC 에 남은 키만 지운다.
            message = "이 PC 에 저장한 라이선스를 지웠어요. (" + ex.Message + ")";
        }
        // 그 밖의 오류(오프라인 등)는 위에서 던져져 키가 남는다. 지우면 서버의 자리를 풀 방법이 없어진다.
        _ai.Keys.SetLicenseKey(null);
        _ai.LastStatus = null;
        if (_ai.Settings.AiModeProvider == "pro") _ai.SetMode(_ai.Keys.HasGeminiKey ? "byok" : "none");
        return message;
    });

    private void BuyAnnual_Click(object sender, RoutedEventArgs e) => Buy(_ai.AnnualCheckoutUrl);
    private void BuyMonthly_Click(object sender, RoutedEventArgs e) => Buy(_ai.MonthlyCheckoutUrl);

    private void Buy(string? url)
    {
        if (url == null) return;
        Say(AiServices.OpenWebPage(url) ? "브라우저에서 결제 페이지를 열었어요." : $"브라우저를 열지 못했어요. {url}");
    }
}
