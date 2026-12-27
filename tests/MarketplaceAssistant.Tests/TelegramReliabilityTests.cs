using System.Net;
using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class TelegramReliabilityTests
{
    [Fact]
    public async Task HttpErrorAndOkFalse_AreBothRequiredForSuccess()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) => Task.FromResult(FakeHttpMessageHandler.Json("""{"ok":true}""", HttpStatusCode.BadRequest))
        };
        var service = TestData.CreateService(work, handler, telegram: true);
        var run = await service.AnalyzeDemoAsync();
        var delivery = await service.SendAsync(run);

        Assert.False(delivery.Ok);
        Assert.Contains("HTTP 400", delivery.Error);
        Assert.DoesNotContain("token", delivery.Error ?? "");
        Assert.DoesNotContain("api.telegram.org", delivery.Error ?? "");
        Assert.False(run.SentSuccessfully);
    }

    [Fact]
    public async Task SuccessRequiresHttpOkAndFieldOk()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) => Task.FromResult(FakeHttpMessageHandler.Json("""{"ok":true}"""))
        };
        var service = TestData.CreateService(work, handler, telegram: true);
        var run = await service.AnalyzeDemoAsync();
        var delivery = await service.SendAsync(run);

        Assert.True(delivery.Ok);
        Assert.Contains("/bot", handler.Requests.Single().RequestUri?.ToString());
        Assert.Contains("token", handler.Requests.Single().RequestUri?.ToString());
    }

    [Fact]
    public async Task MissingOkField_IsTreatedAsFailure()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) => Task.FromResult(FakeHttpMessageHandler.Json("""{"result":{}}"""))
        };
        var service = TestData.CreateService(work, handler, telegram: true);
        var run = await service.AnalyzeDemoAsync();
        var delivery = await service.SendAsync(run);

        Assert.False(delivery.Ok);
        Assert.False(run.SentSuccessfully);
    }

    [Fact]
    public async Task FailedSend_IsNotRetriedAutomatically_AndCanBeRetriedManually()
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
                    return Task.FromResult(FakeHttpMessageHandler.Json("""{"ok":false,"description":"temporary"}""", HttpStatusCode.BadGateway));
                }

                return Task.FromResult(FakeHttpMessageHandler.Json("""{"ok":true}"""));
            }
        };
        var service = TestData.CreateService(work, handler, telegram: true);
        var run = await service.AnalyzeDemoAsync();

        var first = await service.SendAsync(run);
        Assert.False(first.Ok);
        Assert.Single(handler.Requests);
        Assert.False(run.SentSuccessfully);

        var second = await service.SendAsync(run);
        Assert.True(second.Ok);
        Assert.Equal(2, handler.Requests.Count);
        Assert.True(run.SentSuccessfully);
    }

    [Fact]
    public async Task TokenAndFullUrl_StayOutOfErrorText()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) => Task.FromResult(FakeHttpMessageHandler.Json(
                """{"ok":false,"description":"bot token rejected at https://api.telegram.org/botsecret-token/sendMessage"}""",
                HttpStatusCode.Unauthorized))
        };
        var service = TestData.CreateService(work, handler, telegram: false);
        var secretsField = typeof(BriefService).GetField("_secrets", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var secrets = (RuntimeSecrets)secretsField!.GetValue(service)!;
        secrets.Apply("secret-token", "123", null, null, null);
        var run = await service.AnalyzeDemoAsync();
        var delivery = await service.SendAsync(run);

        Assert.False(delivery.Ok);
        Assert.DoesNotContain("secret-token", delivery.Error ?? "");
        Assert.DoesNotContain("https://api.telegram.org/botsecret-token", delivery.Error ?? "");
        var report = await File.ReadAllTextAsync(run.ReportPath!);
        Assert.DoesNotContain("secret-token", report);
    }

    [Fact]
    public async Task Send_DoesNotCallModelAgain()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (request, _) =>
            {
                var url = request.RequestUri?.ToString() ?? "";
                if (url.Contains("chat/completions", StringComparison.Ordinal))
                {
                    var content = ModelReplies.Five();
                    var body = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        choices = new[] { new { message = new { content } } }
                    });
                    return Task.FromResult(FakeHttpMessageHandler.Json(body));
                }

                return Task.FromResult(FakeHttpMessageHandler.Json("""{"ok":true}"""));
            }
        };
        var service = TestData.CreateService(work, handler, withLlm: true, telegram: true);
        var run = await service.AnalyzeDemoAsync();
        Assert.Equal(1, handler.Requests.Count(request => request.RequestUri?.ToString().Contains("chat/completions", StringComparison.Ordinal) == true));

        var delivery = await service.SendAsync(run);
        Assert.True(delivery.Ok);
        Assert.Equal(1, handler.Requests.Count(request => request.RequestUri?.ToString().Contains("chat/completions", StringComparison.Ordinal) == true));
        Assert.Equal(1, handler.Requests.Count(request => request.RequestUri?.ToString().Contains("sendMessage", StringComparison.Ordinal) == true));
    }

    [Fact]
    public async Task ConcurrentSend_IsBlockedWhileFirstAttemptRuns()
    {
        var work = TestData.PrepareWorkDir();
        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var handler = new FakeHttpMessageHandler
        {
            Responder = async (_, _) =>
            {
                started.TrySetResult();
                await release.Task;
                return FakeHttpMessageHandler.Json("""{"ok":true}""");
            }
        };
        var service = TestData.CreateService(work, handler, telegram: true);
        var run = await service.AnalyzeDemoAsync();

        var first = service.SendAsync(run);
        await started.Task;
        var second = await service.SendAsync(run);
        Assert.False(second.Ok);
        Assert.Equal("Отправка уже выполняется.", second.Error);
        release.SetResult();
        var completed = await first;
        Assert.True(completed.Ok);
        Assert.Single(handler.Requests);
    }
}
