using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public sealed class UpdateCheckerTests
{
    [Theory]
    [InlineData("v1.2.3", "1.2.4", -1)]
    [InlineData("1.10.0", "1.9.9", 1)]
    [InlineData("v1.2.3", "1.2.3", 0)]
    [InlineData("1.2.3-rc.1", "1.2.3", -1)]
    [InlineData("1.2.3-rc.2", "1.2.3-rc.10", -1)]
    public void CompareVersions_OrdersSemanticVersions(string current, string latest, int expectedSign)
    {
        Assert.Equal(expectedSign, Math.Sign(UpdateChecker.CompareVersions(current, latest)));
    }

    [Fact]
    public void ParseReleaseJson_ReturnsUpdateAndReleaseDetails()
    {
        const string json = """{"tag_name":"v0.2.0","html_url":"https://github.com/ddoddocompany/DdoddoPDF/releases/tag/v0.2.0","body":"## 바뀐 점\n- 빠른 실행"}""";

        var result = UpdateChecker.ParseReleaseJson(json, "0.1.0");

        Assert.Equal(UpdateStatus.UpdateAvailable, result.Status);
        Assert.Equal("v0.2.0", result.LatestVersion);
        Assert.Equal("- 빠른 실행", UpdateChecker.ExtractChangelogSection(result.ReleaseNotes));
    }

    [Fact]
    public void ParseReleaseJson_ReturnsUpToDateWhenVersionsMatch()
    {
        const string json = """{"tag_name":"v0.1.0","html_url":"https://github.com/ddoddocompany/DdoddoPDF/releases/tag/v0.1.0","body":""}""";

        Assert.Equal(UpdateStatus.UpToDate, UpdateChecker.ParseReleaseJson(json, "0.1.0").Status);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"tag_name\":\"v1.0.0\",\"html_url\":\"https://example.com/release\"}")]
    [InlineData("{\"tag_name\":\"v999999999999999999999.0.0\",\"html_url\":\"https://github.com/ddoddocompany/DdoddoPDF/releases/tag/v1.0.0\"}")]
    public void ParseReleaseJson_RejectsInvalidOrUntrustedRelease(string json)
    {
        Assert.Equal(UpdateStatus.NotAvailable, UpdateChecker.ParseReleaseJson(json, "0.1.0").Status);
    }

    [Theory]
    [InlineData("https://github.com/ddoddocompany/DdoddoPDF/releases/tag/v1.0.0", true)]
    [InlineData("https://github.com/ddoddocompany/DdoddoPDF", true)]
    [InlineData("http://github.com/ddoddocompany/DdoddoPDF/releases", false)]
    [InlineData("https://github.com.evil.test/ddoddocompany/DdoddoPDF/releases", false)]
    [InlineData("https://github.com/other/repo/releases", false)]
    [InlineData("https://user@github.com/ddoddocompany/DdoddoPDF/releases", false)]
    [InlineData("https://github.com:444/ddoddocompany/DdoddoPDF/releases", false)]
    public void IsAllowedReleaseUrl_EnforcesRepositoryHttpsScope(string url, bool expected)
    {
        Assert.Equal(expected, UpdateChecker.IsAllowedReleaseUrl(url));
    }

    [Fact]
    public void ExtractChangelogSection_StopsAtNextHeadingAndIgnoresOtherSections()
    {
        const string notes = "## 요약\n숨김\n\n## 바뀐 점\r\n- 개선\r\n\r\n## 알려진 문제\r\n숨김";

        Assert.Equal("- 개선", UpdateChecker.ExtractChangelogSection(notes));
        Assert.Equal(string.Empty, UpdateChecker.ExtractChangelogSection("## 요약\n내용"));
    }

    [Fact]
    public async Task CheckLatestAsync_ReturnsNotAvailableForOfflineAndNotFound()
    {
        using var offline = new HttpClient(new ThrowingHandler());
        using var missing = new HttpClient(new StatusHandler(System.Net.HttpStatusCode.NotFound));

        Assert.Equal(UpdateStatus.NotAvailable, (await UpdateChecker.CheckLatestAsync(offline)).Status);
        Assert.Equal(UpdateStatus.NotAvailable, (await UpdateChecker.CheckLatestAsync(missing)).Status);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("offline"));
    }

    private sealed class StatusHandler(System.Net.HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }
}
