using System.Net;
using System.Text.Json;
using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class LlmContractTests
{
    [Fact]
    public async Task UnknownSku_DoesNotReplaceUniquelyMatchedRecommendations()
    {
        var work = TestData.PrepareWorkDir();
        var handler = ReplyHandler("""
            {"items":[
              {"sku":"FRM-08","action":"CHECK_AVAILABILITY","reason":"Товара нет в наличии, сначала нужно проверить доступность."},
              {"sku":"VAS-03","action":"CHECK_ATTRIBUTION_AND_CARD","reason":"Реклама идёт без выручки, сначала стоит проверить карточку."},
              {"sku":"FIN-B2","action":"CHECK_CAMPAIGNS","reason":"Доля рекламы высокая, а результат остаётся положительным, поэтому сначала стоит проверить кампании."},
              {"sku":"OTHER-99","action":"CHECK_CAMPAIGNS","reason":"Этот товар модели не отправляли, его нельзя принимать."}
            ]}
            """);
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Equal("llm", run.Recommendations.Source);
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "FRM-08"));
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "VAS-03"));
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "FIN-B2"));
        Assert.Equal("CHECK_AVAILABILITY", run.Analysis.Products.Single(p => p.Sku == "FRM-08").RecommendedActionCode);
        Assert.Equal("CHECK_ATTRIBUTION_AND_CARD", run.Analysis.Products.Single(p => p.Sku == "VAS-03").RecommendedActionCode);
        Assert.Equal("CHECK_CAMPAIGNS", run.Analysis.Products.Single(p => p.Sku == "FIN-B2").RecommendedActionCode);
        Assert.DoesNotContain(run.Analysis.Products, product => product.Sku == "OTHER-99");
        Assert.Contains("не отправлялся", run.Recommendations.FallbackReason);
    }

    [Fact]
    public async Task MissingSku_FallsBackOnlyThatProduct()
    {
        var work = TestData.PrepareWorkDir();
        var handler = ReplyHandler("""
            {"items":[
              {"sku":"FRM-08","action":"CHECK_AVAILABILITY","reason":"Товара нет в наличии, сначала нужно проверить доступность."},
              {"sku":"FIN-B2","action":"CHECK_CAMPAIGNS","reason":"Доля рекламы высокая, а результат остаётся положительным, поэтому сначала стоит проверить кампании."}
            ]}
            """);
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Equal("llm", run.Recommendations.Source);
        Assert.Equal(RecommendationSource.Fallback, SourceOf(run, "VAS-03"));
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "FRM-08"));
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "FIN-B2"));
        Assert.Equal("CHECK_COSTS_AND_BIDS", run.Analysis.Products.Single(p => p.Sku == "VAS-03").RecommendedActionCode);
        Assert.Equal(1, run.Recommendations.FallbackCount);
        Assert.Contains("пропустила SKU VAS-03", run.Recommendations.FallbackReason);
    }

    [Fact]
    public async Task DuplicateSku_FallsBackOnlyThatProduct_WhenOthersMatch()
    {
        var work = TestData.PrepareWorkDir();
        var handler = ReplyHandler("""
            {"items":[
              {"sku":"FRM-08","action":"CHECK_AVAILABILITY","reason":"Товара нет в наличии, сначала нужно проверить доступность."},
              {"sku":"FRM-08","action":"CHECK_DELIVERY_AND_ADS","reason":"Товара нет в наличии, сначала нужно проверить поставку."},
              {"sku":"VAS-03","action":"CHECK_ATTRIBUTION_AND_CARD","reason":"Реклама идёт без выручки, сначала стоит проверить карточку."},
              {"sku":"FIN-B2","action":"CHECK_CAMPAIGNS","reason":"Доля рекламы высокая, а результат остаётся положительным, поэтому сначала стоит проверить кампании."}
            ]}
            """);
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Equal("llm", run.Recommendations.Source);
        Assert.Equal(RecommendationSource.Fallback, SourceOf(run, "FRM-08"));
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "VAS-03"));
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "FIN-B2"));
        Assert.Equal("CHECK_DELIVERY_AND_ADS", run.Analysis.Products.Single(p => p.Sku == "FRM-08").RecommendedActionCode);
        Assert.Equal(1, run.Recommendations.FallbackCount);
        Assert.Contains("дубль SKU FRM-08", run.Recommendations.FallbackReason);
    }

    [Fact]
    public async Task EmptyModelContent_UsesFallback_AndKeepsModelName()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) =>
            {
                var body = JsonSerializer.Serialize(new
                {
                    choices = new[] { new { message = new { content = "" } } }
                });
                return Task.FromResult(FakeHttpMessageHandler.Json(body));
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Single(handler.Requests);
        Assert.Equal("fallback", run.Recommendations.Source);
        Assert.Equal("test-model", run.Recommendations.Model);
        Assert.Equal("в ответе модели нет текста", run.Recommendations.FallbackReason);
        Assert.Equal(RecommendationSource.Fallback, SourceOf(run, "FRM-08"));
        Assert.Equal(RecommendationSource.Rules, SourceOf(run, "MUG-12"));
        Assert.Contains("23,7%", run.Message);
    }

    [Fact]
    public async Task Http503_RetriesOnce_ThenSucceeds()
    {
        var work = TestData.PrepareWorkDir();
        var calls = 0;
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) =>
            {
                calls++;
                if (calls == 1)
                {
                    return Task.FromResult(FakeHttpMessageHandler.Json("""{"error":"unavailable"}""", HttpStatusCode.ServiceUnavailable));
                }

                var body = JsonSerializer.Serialize(new
                {
                    choices = new[] { new { message = new { content = ModelReplies.Five() } } }
                });
                return Task.FromResult(FakeHttpMessageHandler.Json(body));
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("llm", run.Recommendations.Source);
        Assert.Equal(2, run.Recommendations.LlmRequestCount);
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "VAS-03"));
    }

    [Fact]
    public async Task AllProblemProductsWithSingleAction_UseRulesWithoutHttp()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,FIN-A1,10,10000,2000,90,Фонарь А,300,1000,500
            2026-10-05,FIN-C3,10,10000,2000,90,Фонарь В,300,1000,500
            2026-10-06,FIN-A1,10,10000,2000,80,Фонарь А,300,1000,500
            2026-10-06,FIN-C3,10,10000,2000,80,Фонарь В,300,1000,500
            """;
        var work = TestData.PrepareWorkDir(csv);
        var handler = new FakeHttpMessageHandler { ThrowIfCalled = true };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Empty(handler.Requests);
        Assert.Equal("rules", run.Recommendations.Source);
        Assert.Equal(0, run.Recommendations.SentToModelCount);
        Assert.Equal(0, run.Recommendations.LlmRequestCount);
        Assert.Equal(2, run.Recommendations.RulesCount);
        Assert.All(
            run.Analysis.Products.Where(product => product.Signals.Count > 0),
            product =>
            {
                Assert.Single(product.AllowedActionCodes);
                Assert.Equal(RecommendationSource.Rules, product.Source);
            });
    }

    private static FakeHttpMessageHandler ReplyHandler(string content) => new()
    {
        Responder = (_, _) =>
        {
            var body = JsonSerializer.Serialize(new
            {
                choices = new[] { new { message = new { content } } }
            });
            return Task.FromResult(FakeHttpMessageHandler.Json(body));
        }
    };

    private static RecommendationSource SourceOf(BriefRun run, string sku) =>
        run.Analysis.Products.Single(product => product.Sku == sku).Source;
}
