using System.Net;
using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class TelegramContractTests
{
    [Fact]
    public async Task Http429_DoesNotRetryAutomatically_AndKeepsManualResend()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) => Task.FromResult(FakeHttpMessageHandler.Json("""{"ok":false,"description":"Too Many Requests"}""", HttpStatusCode.TooManyRequests))
        };
        var service = TestData.CreateService(work, handler, telegram: true);
        var run = await service.AnalyzeDemoAsync();
        var delivery = await service.SendAsync(run);

        Assert.False(delivery.Ok);
        Assert.True(delivery.Attempted);
        Assert.Single(handler.Requests);
        Assert.Contains("HTTP 429", delivery.Error);
        Assert.False(run.SentSuccessfully);
        Assert.DoesNotContain("token", delivery.Error ?? "");
        Assert.DoesNotContain("api.telegram.org", delivery.Error ?? "");
    }

    [Fact]
    public async Task ConnectionError_MarksDeliveryFailed_WithoutLeakingSecrets()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) => throw new HttpRequestException("failed POST https://api.telegram.org/bottoken/sendMessage")
        };
        var service = TestData.CreateService(work, handler, telegram: true);
        var run = await service.AnalyzeDemoAsync();
        var delivery = await service.SendAsync(run);

        Assert.False(delivery.Ok);
        Assert.True(delivery.Attempted);
        Assert.Single(handler.Requests);
        Assert.False(run.SentSuccessfully);
        Assert.Equal("ошибка доставки в Telegram", delivery.Error);
        Assert.DoesNotContain("token", delivery.Error ?? "");
        Assert.DoesNotContain("api.telegram.org", delivery.Error ?? "");
        var report = await File.ReadAllTextAsync(run.ReportPath!);
        Assert.DoesNotContain("token", report);
        Assert.DoesNotContain("api.telegram.org", report);
    }

    [Fact]
    public void RussianBrief_UsesCyrillicLabelsRubleAndUnicodeMinus()
    {
        var analysis = Analyzer.Analyze(SalesCsvReader.Read(Path.Combine(TestData.FindRepoRoot(), "data", "sales.csv")));
        LlmAdvisor.ApplyRules(analysis);
        var brief = BriefFormatter.Format(analysis);

        Assert.StartsWith("Утренняя сводка за 2026-10-06", brief);
        Assert.Contains("Выручка:", brief);
        Assert.Contains("Реклама:", brief);
        Assert.Contains("Проблемных товаров: 7 из 12", brief);
        Assert.Contains("Действие:", brief);
        Assert.Contains("\u20BD", brief);
        Assert.Contains("\u2212", brief);
        Assert.DoesNotContain("?", brief);
    }
}
