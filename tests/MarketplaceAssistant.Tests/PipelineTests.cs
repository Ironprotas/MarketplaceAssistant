using System.Net;
using System.Text.Json;
using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class PipelineTests
{
    [Fact]
    public async Task CsvError_DoesNotCallNetwork()
    {
        var work = TestData.PrepareWorkDir("""
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,MUG-12,10,3400,250,58,Кружка,150,510,300
            2026-10-06,MUG-12,12,4080,300,46,Кружка,150,612,360
            2026-10-06,MUG-12,18,6120,1450,28,Кружка,150,918,540
            """);

        var handler = new FakeHttpMessageHandler { ThrowIfCalled = true };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var ex = await Assert.ThrowsAsync<SalesDataException>(() => service.AnalyzeDemoAsync());
        Assert.Contains("повтор пары", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task PreparedDemo_WithoutSnapshot_UsesRules_WithoutCallingModel()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler { ThrowIfCalled = true };
        var service = TestData.CreateService(work, handler);
        var run = await service.AnalyzePreparedDemoAsync();

        Assert.Empty(handler.Requests);
        Assert.Equal("rules", run.Recommendations.Source);
        Assert.All(
            run.Analysis.Products.Where(product => product.Signals.Count > 0),
            product => Assert.Equal(RecommendationSource.Rules, product.Source));
        Assert.Equal("CHECK_DELIVERY_AND_ADS", run.Analysis.Products.Single(p => p.Sku == "FRM-08").RecommendedActionCode);
        Assert.Contains("Действие: Проверить дату поставки и активную рекламу", run.Message);
        Assert.Contains("Оставшихся проблемных товаров: 2, из них срочных: 0", run.Message);
    }

    [Fact]
    public async Task Analysis_DoesNotSendTelegram()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler { ThrowIfCalled = true };
        var service = TestData.CreateService(work, handler, telegram: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Empty(handler.Requests);
        Assert.False(run.SentSuccessfully);
        Assert.Contains("MUG-12", run.Message);
        Assert.True(Directory.GetFiles(Path.Combine(work, "reports"), "brief-2026-10-06-*.json").Length == 1);
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("duplicate")]
    [InlineData("bad-action")]
    [InlineData("broken-json")]
    [InlineData("timeout")]
    public async Task InvalidModelResponse_FallsBackToRules_AndKeepsNumbers(string mode)
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = async (request, ct) =>
            {
                if (mode == "timeout")
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }

                var content = mode switch
                {
                    "foreign" => """{"items":[{"sku":"OTHER","action":"CHECK_NEXT_DELIVERY"}]}""",
                    "duplicate" => """{"items":[{"sku":"FRM-08","action":"CHECK_DELIVERY_AND_ADS"},{"sku":"FRM-08","action":"CHECK_DELIVERY_AND_ADS"}]}""",
                    "bad-action" => """{"items":[{"sku":"FRM-08","action":"CHECK_CAMPAIGNS"},{"sku":"VAS-03","action":"CHECK_COSTS_AND_BIDS"},{"sku":"FIN-B2","action":"CHECK_COSTS_AND_BIDS"},{"sku":"MUG-12","action":"CHECK_NEXT_DELIVERY"},{"sku":"TWL-22","action":"PLAN_RESTOCK"}]}""",
                    "broken-json" => "это не json",
                    _ => """{"items":[]}"""
                };

                var body = JsonSerializer.Serialize(new
                {
                    choices = new[] { new { message = new { content } } }
                });
                return FakeHttpMessageHandler.Json(body);
            }
        };

        var service = TestData.CreateService(work, handler, withLlm: true, timeoutSeconds: 1);
        var run = await service.AnalyzeDemoAsync();
        Assert.Equal("fallback", run.Recommendations.Source);
        Assert.Equal("test-model", run.Recommendations.Model);
        Assert.Equal(RecommendationSource.Fallback, run.Analysis.Products.Single(p => p.Sku == "FRM-08").Source);
        Assert.Equal(RecommendationSource.Fallback, run.Analysis.Products.Single(p => p.Sku == "VAS-03").Source);
        Assert.Equal(RecommendationSource.Fallback, run.Analysis.Products.Single(p => p.Sku == "FIN-B2").Source);
        Assert.Equal(RecommendationSource.Rules, run.Analysis.Products.Single(p => p.Sku == "MUG-12").Source);
        Assert.Equal(RecommendationSource.Rules, run.Analysis.Products.Single(p => p.Sku == "TWL-22").Source);
        Assert.Equal(RecommendationSource.Rules, run.Analysis.Products.Single(p => p.Sku == "FIN-A1").Source);
        Assert.Contains("23,7%", run.Message);

        var jsonPath = Directory.GetFiles(Path.Combine(work, "reports"), "brief-2026-10-06-*.json").Single();
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath));
        Assert.Equal("fallback", doc.RootElement.GetProperty("adviceSource").GetString());
        var mug = doc.RootElement.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("sku").GetString() == "MUG-12");
        Assert.Equal(512, mug.GetProperty("result").GetDecimal());
    }

    [Fact]
    public async Task ValidModelAndTelegramOkFalse_SavesReportAndMarksDeliveryFailed()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (request, _) =>
            {
                var url = request.RequestUri?.ToString() ?? "";
                if (url.Contains("chat/completions", StringComparison.Ordinal))
                {
                    var content = ModelReplies.Five(finAction: "CHECK_COSTS_AND_BIDS");
                    var body = JsonSerializer.Serialize(new
                    {
                        choices = new[] { new { message = new { content } } },
                        usage = new { prompt_tokens = 10, completion_tokens = 20, total_tokens = 30 }
                    });
                    return Task.FromResult(FakeHttpMessageHandler.Json(body));
                }

                return Task.FromResult(FakeHttpMessageHandler.Json("""{"ok":false}""", HttpStatusCode.OK));
            }
        };

        var service = TestData.CreateService(work, handler, withLlm: true, telegram: true);
        var run = await service.AnalyzeDemoAsync();
        Assert.Equal("llm", run.Recommendations.Source);
        Assert.Equal("CHECK_AVAILABILITY", run.Analysis.Products.Single(p => p.Sku == "FRM-08").RecommendedActionCode);
        Assert.Single(handler.Requests);
        Assert.DoesNotContain("reasoning_effort", handler.Bodies.Single());

        var delivery = await service.SendAsync(run);
        Assert.False(delivery.Ok);
        Assert.True(delivery.Attempted);
        Assert.Equal(run.Message, ExtractTelegramText(handler.Bodies.Last()));
        Assert.Equal(1, handler.Requests.Count(request => request.RequestUri?.ToString().Contains("chat/completions", StringComparison.Ordinal) == true));
        Assert.DoesNotContain("token", delivery.Error ?? "");

        var jsonPath = Directory.GetFiles(Path.Combine(work, "reports"), "brief-2026-10-06-*.json").Single();
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath));
        Assert.Equal("llm", doc.RootElement.GetProperty("adviceSource").GetString());
        Assert.False(doc.RootElement.GetProperty("delivery").GetProperty("ok").GetBoolean());
        Assert.Equal(512, doc.RootElement.GetProperty("products").EnumerateArray()
            .Single(p => p.GetProperty("sku").GetString() == "MUG-12")
            .GetProperty("result").GetDecimal());
        Assert.Equal(run.Message, doc.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task ReasoningOnlyModelResponse_UsesJsonFromReasoningContent()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) =>
            {
                var reasoning = ModelReplies.Five(finAction: "CHECK_COSTS_AND_BIDS");
                var body = JsonSerializer.Serialize(new
                {
                    choices = new[] { new { message = new { content = "", reasoning_content = reasoning } } }
                });
                return Task.FromResult(FakeHttpMessageHandler.Json(body));
            }
        };

        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();
        Assert.Equal("llm", run.Recommendations.Source);
        Assert.Equal("CHECK_NEXT_DELIVERY", run.Analysis.Products.Single(p => p.Sku == "MUG-12").RecommendedActionCode);
    }

    [Fact]
    public async Task SuccessfulSend_UsesPreviewText_AndBlocksResend()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) => Task.FromResult(FakeHttpMessageHandler.Json("""{"ok":true}"""))
        };

        var service = TestData.CreateService(work, handler, telegram: true);
        var run = await service.AnalyzeDemoAsync();
        Assert.Empty(handler.Requests);

        var first = await service.SendAsync(run);
        Assert.True(first.Ok);
        Assert.Equal(run.Message, ExtractTelegramText(handler.Bodies.Last()));
        Assert.Single(handler.Requests);

        var second = await service.SendAsync(run);
        Assert.True(second.Ok);
        Assert.Single(handler.Requests);
    }

    private static string? ExtractTelegramText(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("text").GetString();
    }
}
