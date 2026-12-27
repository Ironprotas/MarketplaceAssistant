using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class LlmReliabilityTests
{
    [Fact]
    public async Task MissingLlmConfig_UsesRules_WithoutHttp()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler { ThrowIfCalled = true };
        var service = TestData.CreateService(work, handler);
        var run = await service.AnalyzeDemoAsync();

        Assert.Empty(handler.Requests);
        Assert.Equal("rules", run.Recommendations.Source);
        Assert.Null(run.Recommendations.Model);
        Assert.Equal(0, run.Recommendations.LlmRequestCount);
    }

    [Fact]
    public async Task Http500_RetriesOnce_ThenSucceeds()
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
                    return Task.FromResult(FakeHttpMessageHandler.Json("""{"error":"temporary"}""", HttpStatusCode.InternalServerError));
                }

                return Task.FromResult(SuccessResponse());
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("llm", run.Recommendations.Source);
        Assert.Equal("test-model", run.Recommendations.Model);
        Assert.Equal(2, run.Recommendations.LlmRequestCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task ClientErrors_AreNotRetried(HttpStatusCode status)
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) => Task.FromResult(FakeHttpMessageHandler.Json("""{"error":"no"}""", status))
        };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Single(handler.Requests);
        Assert.Equal("fallback", run.Recommendations.Source);
        Assert.Equal("test-model", run.Recommendations.Model);
        Assert.Contains($"HTTP {(int)status}", run.Recommendations.FallbackReason);
        Assert.Equal(1, run.Recommendations.LlmRequestCount);
        Assert.All(
            run.Analysis.Products.Where(product => product.Sku is "FRM-08" or "VAS-03" or "FIN-B2"),
            product => Assert.Equal(RecommendationSource.Fallback, product.Source));
    }

    [Fact]
    public async Task BrokenJson_IsNotRetried()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) =>
            {
                var body = JsonSerializer.Serialize(new
                {
                    choices = new[] { new { message = new { content = "это не json" } } }
                });
                return Task.FromResult(FakeHttpMessageHandler.Json(body));
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true, maxRetries: 1);
        var run = await service.AnalyzeDemoAsync();

        Assert.Single(handler.Requests);
        Assert.Equal("fallback", run.Recommendations.Source);
        Assert.Equal("test-model", run.Recommendations.Model);
        Assert.Equal("модель вернула битый JSON", run.Recommendations.FallbackReason);
    }

    [Fact]
    public async Task RetryAfter_IsHonored_WhenItFitsBudget()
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
                    var response = FakeHttpMessageHandler.Json("""{"error":"slow down"}""", HttpStatusCode.TooManyRequests);
                    response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
                    return Task.FromResult(response);
                }

                return Task.FromResult(SuccessResponse());
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true, retryDelaySeconds: 2);
        var run = await service.AnalyzeDemoAsync();

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("llm", run.Recommendations.Source);
    }

    [Fact]
    public async Task RetryAfter_OutsideBudget_FallsBackWithoutSecondRequest()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) =>
            {
                var response = FakeHttpMessageHandler.Json("""{"error":"slow down"}""", HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
                return Task.FromResult(response);
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true, timeoutSeconds: 1);
        var started = DateTime.UtcNow;
        var run = await service.AnalyzeDemoAsync();

        Assert.Single(handler.Requests);
        Assert.Equal("fallback", run.Recommendations.Source);
        Assert.Equal("test-model", run.Recommendations.Model);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task TransientNetworkError_IsRetried()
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
                    throw new HttpRequestException("temporary disconnect");
                }

                return Task.FromResult(SuccessResponse());
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("llm", run.Recommendations.Source);
        Assert.Equal(2, run.Recommendations.LlmRequestCount);
    }

    [Fact]
    public async Task ExhaustedRetries_UseFallback_AndKeepModelName()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) => Task.FromResult(FakeHttpMessageHandler.Json("""{"error":"down"}""", HttpStatusCode.BadGateway))
        };
        var service = TestData.CreateService(work, handler, withLlm: true, maxRetries: 1);
        var run = await service.AnalyzeDemoAsync();

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("fallback", run.Recommendations.Source);
        Assert.Equal("test-model", run.Recommendations.Model);
        Assert.Contains("HTTP 502", run.Recommendations.FallbackReason);
        Assert.Equal(2, run.Recommendations.LlmRequestCount);
        Assert.Equal(3, run.Recommendations.FallbackCount);
    }

    [Fact]
    public async Task UserCancel_DoesNotTurnIntoFallback()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = async (_, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return SuccessResponse();
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true, timeoutSeconds: 15);
        using var cts = new CancellationTokenSource();
        var task = service.AnalyzeDemoAsync(cts.Token);
        var started = DateTime.UtcNow;
        while (handler.Requests.Count == 0 && DateTime.UtcNow - started < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(20);
        }

        Assert.NotEmpty(handler.Requests);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public void CallSettings_LimitTotalBudgetIncludingRetries()
    {
        var settings = LlmCallSettings.From(new LlmOptions
        {
            TimeoutSeconds = 45,
            MaxRetries = 1,
            RetryDelaySeconds = 2
        });

        Assert.Equal(TimeSpan.FromSeconds(45), settings.AttemptTimeout);
        Assert.Equal(2, settings.MaxAttempts);
        Assert.Equal(TimeSpan.FromSeconds(92), settings.TotalBudget);
    }

    private static HttpResponseMessage SuccessResponse()
    {
        var body = JsonSerializer.Serialize(new
        {
            choices = new[] { new { message = new { content = ModelReplies.Five() } } }
        });
        return FakeHttpMessageHandler.Json(body);
    }
}
