using System.Text.Json;
using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class LlmResponseTests
{
    [Fact]
    public void CompletionBudget_CoversFiveReasonsAtMaximumLength()
    {
        var estimate = LlmAdvisor.EstimateCompletionTokens(AnalysisSettings.Default.TopCount);
        Assert.True(estimate <= LlmAdvisor.MaxCompletionTokens);
        Assert.True(estimate > 400);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Stock is low.")]
    [InlineData("Запас составляет 2 дня.")]
    [InlineData("Краткое пояснение без чисел. Краткое пояснение без чисел. Краткое пояснение без чисел. Краткое пояснение без чисел. Краткое пояснение без чисел. Краткое пояснение без чисел. Краткое пояснение без чисел. Краткое пояснение без чисел.")]
    public async Task InvalidReason_UsesFallback_AndDoesNotKeepModelText(string reason)
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) =>
            {
                var content = ModelReplies.Five().Replace(ModelReplies.CampaignReason, reason, StringComparison.Ordinal);
                var body = JsonSerializer.Serialize(new
                {
                    choices = new[] { new { message = new { content } } }
                });
                return Task.FromResult(FakeHttpMessageHandler.Json(body));
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Equal("llm", run.Recommendations.Source);
        Assert.Equal(RecommendationSource.Fallback, run.Analysis.Products.Single(product => product.Sku == "FIN-B2").Source);
        Assert.Equal(RuleExplanations.For("CHECK_COSTS_AND_BIDS"), run.Analysis.Products.Single(product => product.Sku == "FIN-B2").RecommendationReason);
        Assert.Equal(RecommendationSource.LiveLlm, run.Analysis.Products.Single(product => product.Sku == "VAS-03").Source);
        if (!string.IsNullOrWhiteSpace(reason))
        {
            Assert.DoesNotContain(reason, run.Message);
            Assert.DoesNotContain(reason, JsonReport(run));
        }
    }

    [Fact]
    public async Task ValidReason_IsStoredForTheWebReport_AndStaysOutOfTelegram()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) =>
            {
                var body = JsonSerializer.Serialize(new
                {
                    choices = new[] { new { message = new { content = ModelReplies.Five() } } }
                });
                return Task.FromResult(FakeHttpMessageHandler.Json(body));
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();
        var fin = run.Analysis.Products.Single(product => product.Sku == "FIN-B2");

        Assert.Equal(ModelReplies.CampaignReason, fin.RecommendationReason);
        Assert.DoesNotContain(ModelReplies.CampaignReason, run.Message);
        Assert.Contains("Действие: Проверить эффективность кампаний", run.Message);
        Assert.Contains(ModelReplies.CampaignReason, JsonReport(run));
        Assert.Equal(RuleExplanations.For("CHECK_CAMPAIGNS"), run.Analysis.Products.Single(product => product.Sku == "FIN-A1").RecommendationReason);
    }

    [Fact]
    public async Task SnapshotWithoutReason_UsesRules()
    {
        var work = TestData.PrepareWorkDir();
        var snapshot = new DemoSnapshot
        {
            Model = "test-saved-model",
            GeneratedAt = "2026-10-06T08:00:00Z",
            CsvSha256 = DemoSnapshotStore.HashFile(Path.Combine(work, "data", "sales.csv")),
            PromptVersion = DemoSnapshotStore.ComputePromptVersion(Path.Combine(work, "prompts")),
            Response = new DemoSnapshotResponse
            {
                Items =
                [
                    new DemoSnapshotItem { Sku = "FRM-08", Action = "CHECK_AVAILABILITY", Reason = ModelReplies.AvailabilityReason },
                    new DemoSnapshotItem { Sku = "VAS-03", Action = "CHECK_ATTRIBUTION_AND_CARD", Reason = ModelReplies.CardReason },
                    new DemoSnapshotItem { Sku = "FIN-B2", Action = "CHECK_CAMPAIGNS" }
                ]
            }
        };
        DemoSnapshotStore.Write(Path.Combine(work, "data", "demo-ai-response.json"), snapshot);
        var service = TestData.CreateService(work, new FakeHttpMessageHandler { ThrowIfCalled = true });
        var run = await service.AnalyzePreparedDemoAsync();

        Assert.Equal("rules", run.Recommendations.Source);
        Assert.All(
            run.Analysis.Products.Where(product => product.Signals.Count > 0),
            product => Assert.Equal(RuleExplanations.For(product.DefaultActionCode), product.RecommendationReason));
    }

    private static string JsonReport(BriefRun run) => File.ReadAllText(run.ReportPath!);
}
