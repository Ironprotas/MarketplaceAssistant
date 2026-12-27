using System.Text.Json;
using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class LlmRoutingTests
{
    [Fact]
    public async Task SingleAllowedAction_IsNotSentToModel()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,FIN-A1,10,10000,2000,90,Фонарь А,300,1000,500
            2026-10-06,FIN-A1,10,10000,2000,80,Фонарь А,300,1000,500
            """;
        var work = TestData.PrepareWorkDir(csv);
        var handler = new FakeHttpMessageHandler { ThrowIfCalled = true };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Empty(handler.Requests);
        Assert.Equal("rules", run.Recommendations.Source);
        Assert.Equal(0, run.Recommendations.SentToModelCount);
        Assert.Equal(0, run.Recommendations.LlmRequestCount);
        Assert.Equal(1, run.Recommendations.RulesCount);
        Assert.Equal(RecommendationSource.Rules, run.Analysis.Products.Single().Source);
        Assert.Equal(RuleExplanations.For(ActionCatalog.CheckCampaigns), run.Analysis.Products.Single().RecommendationReason);
    }

    [Fact]
    public async Task DemoTop_SendsOnlyProductsWithSeveralAllowedActions()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) =>
            {
                var body = JsonSerializer.Serialize(new
                {
                    choices = new[] { new { message = new { content = ModelReplies.Five() } } },
                    usage = new { prompt_tokens = 11, completion_tokens = 7, total_tokens = 18 }
                });
                return Task.FromResult(FakeHttpMessageHandler.Json(body));
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Single(handler.Requests);
        Assert.Equal(7, run.Recommendations.ProblemCount);
        Assert.Equal(3, run.Recommendations.SentToModelCount);
        Assert.Equal(1, run.Recommendations.LlmRequestCount);
        Assert.Equal(4, run.Recommendations.RulesCount);
        Assert.Equal(0, run.Recommendations.FallbackCount);
        Assert.Equal(11, run.Recommendations.Usage?.PromptTokens);
        Assert.Equal(7, run.Recommendations.Usage?.CompletionTokens);
        Assert.Equal(18, run.Recommendations.Usage?.TotalTokens);
        Assert.NotNull(run.Recommendations.LlmDurationMs);
        Assert.Equal(RecommendationSource.Rules, run.Analysis.Products.Single(p => p.Sku == "MUG-12").Source);
        Assert.Equal(["CHECK_NEXT_DELIVERY"], run.Analysis.Products.Single(p => p.Sku == "MUG-12").AllowedActionCodes);
    }

    [Fact]
    public async Task PartialInvalidSku_FallsBackOnlyThatProduct()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) =>
            {
                var content = """
                    {"items":[
                      {"sku":"FRM-08","action":"CHECK_AVAILABILITY","reason":"Товара нет в наличии, сначала нужно проверить доступность."},
                      {"sku":"VAS-03","action":"CHECK_CAMPAIGNS","reason":"Реклама идёт без выручки, сначала стоит проверить карточку."},
                      {"sku":"FIN-B2","action":"CHECK_CAMPAIGNS","reason":"Доля рекламы высокая, а результат остаётся положительным, поэтому сначала стоит проверить кампании."}
                    ]}
                    """;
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
        Assert.Equal(RecommendationSource.LiveLlm, run.Analysis.Products.Single(p => p.Sku == "FRM-08").Source);
        Assert.Equal(RecommendationSource.Fallback, run.Analysis.Products.Single(p => p.Sku == "VAS-03").Source);
        Assert.Equal(RecommendationSource.LiveLlm, run.Analysis.Products.Single(p => p.Sku == "FIN-B2").Source);
        Assert.Equal(1, run.Recommendations.FallbackCount);
        Assert.DoesNotContain("CHECK_CAMPAIGNS", run.Analysis.Products.Single(p => p.Sku == "VAS-03").RecommendedActionCode);
    }

    [Fact]
    public void CriticalStockAndHighDrr_RemovesCampaignCheck()
    {
        var analysis = Analyzer.Analyze(SalesCsvReader.Read(Path.Combine(TestData.FindRepoRoot(), "data", "sales.csv")));
        var mug = analysis.Products.Single(product => product.Sku == "MUG-12");
        Assert.DoesNotContain(ActionCatalog.CheckCampaigns, mug.AllowedActionCodes);
        Assert.Equal(ActionCatalog.CheckNextDelivery, mug.DefaultActionCode);
    }

    [Fact]
    public void LossBeforeAdsAndCriticalStock_RemovesDeliveryCheck()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,LOS-05,10,2000,100,20,Товар,400,300,100
            2026-10-06,LOS-05,10,2000,100,10,Товар,400,300,100
            """;
        var product = TestData.AnalyzeCsv(csv).Products.Single();
        Assert.True(product.ResultBeforeAds < 0);
        Assert.Contains(product.Signals, signal => signal.Kind == SignalKind.CriticalStock);
        Assert.DoesNotContain(ActionCatalog.CheckNextDelivery, product.AllowedActionCodes);
        Assert.Equal([ActionCatalog.CheckCostsAndBids], product.AllowedActionCodes);
    }

    [Fact]
    public async Task LocalProvider_SendsReasoningEffortNone_WhenUnset()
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
        var service = TestData.CreateService(work, handler, withLlm: true, baseUrl: "http://127.0.0.1:1234/v1");
        await service.AnalyzeDemoAsync();
        Assert.Contains("\"reasoning_effort\":\"none\"", handler.Bodies.Single().Replace(" ", ""));
    }

    [Fact]
    public void ConfiguredReasoningEffort_IsSentEvenForRemoteProvider()
    {
        Assert.Equal("low", LlmAdvisor.ResolveReasoningEffort("https://api.example/v1", "low"));
        Assert.Null(LlmAdvisor.ResolveReasoningEffort("https://api.example/v1", ""));
        Assert.Equal("none", LlmAdvisor.ResolveReasoningEffort("http://localhost:1234/v1", null));
    }
}
