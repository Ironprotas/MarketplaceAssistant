using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class RuntimeSecretsTests
{
    [Fact]
    public void Apply_KeepsValuesInMemory_AndClearRemovesThem()
    {
        var secrets = new RuntimeSecrets();
        secrets.Apply("bot-token", "42", "http://localhost:1234/v1", "qwen", "local-key");

        var status = secrets.Status;
        Assert.True(status.TelegramTokenSet);
        Assert.True(status.ChatIdSet);
        Assert.True(status.LlmUrlSet);
        Assert.True(status.LlmModelSet);
        Assert.True(status.LlmApiKeySet);

        var telegram = secrets.EffectiveTelegram(new TelegramOptions());
        Assert.Equal("bot-token", telegram.BotToken);
        Assert.Equal("42", telegram.ChatId);

        secrets.Clear();
        Assert.False(secrets.Status.TelegramTokenSet);
        Assert.False(secrets.Status.LlmApiKeySet);
        Assert.Equal("", secrets.EffectiveTelegram(new TelegramOptions()).BotToken);
    }

    [Fact]
    public void ContainerRewritesLoopbackModelAddress()
    {
        Assert.Equal(
            "http://host.docker.internal:1234/v1",
            LlmAdvisor.PrepareBaseUrl("http://localhost:1234/v1", runningInContainer: true));
        Assert.Equal(
            "http://localhost:1234/v1",
            LlmAdvisor.PrepareBaseUrl("http://localhost:1234/v1", runningInContainer: false));
    }

    [Fact]
    public void EmptyApply_DoesNotErasePreviousValue()
    {
        var secrets = new RuntimeSecrets();
        secrets.Apply("bot-token", "42", null, null, null);
        secrets.Apply("   ", null, "http://localhost:1234/v1", "qwen", null);

        var telegram = secrets.EffectiveTelegram(new TelegramOptions { BotToken = "from-env", ChatId = "from-env" });
        Assert.Equal("bot-token", telegram.BotToken);
        Assert.Equal("42", telegram.ChatId);
        Assert.Equal("qwen", secrets.EffectiveLlm(new LlmOptions()).Model);
    }

    [Fact]
    public async Task RuntimeToken_IsUsedForSend_AndIsNotWrittenToReport()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (_, _) => Task.FromResult(FakeHttpMessageHandler.Json("""{"ok":true}"""))
        };
        var service = TestData.CreateService(work, handler, telegram: false);
        var run = await service.AnalyzeDemoAsync();

        var secretsField = typeof(BriefService).GetField("_secrets", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var secrets = (RuntimeSecrets)secretsField!.GetValue(service)!;
        secrets.Apply("runtime-token", "777", null, null, null);

        Assert.True(service.TelegramConfigured);
        var delivery = await service.SendAsync(run);
        Assert.True(delivery.Ok);
        Assert.Contains("runtime-token", handler.Requests.Last().RequestUri?.ToString());
        var report = await File.ReadAllTextAsync(Directory.GetFiles(Path.Combine(work, "reports")).Single());
        Assert.DoesNotContain("runtime-token", report);
        Assert.DoesNotContain("777", report);
    }

    [Fact]
    public async Task TokenWithoutChatId_ResolvesChatFromBotUpdates()
    {
        var work = TestData.PrepareWorkDir();
        var handler = new FakeHttpMessageHandler
        {
            Responder = (request, _) =>
            {
                var url = request.RequestUri?.ToString() ?? "";
                if (url.Contains("getUpdates", StringComparison.Ordinal))
                {
                    return Task.FromResult(FakeHttpMessageHandler.Json("""
                        {"ok":true,"result":[{"update_id":1,"message":{"chat":{"id":424242}}}]}
                        """));
                }

                return Task.FromResult(FakeHttpMessageHandler.Json("""{"ok":true}"""));
            }
        };
        var service = TestData.CreateService(work, handler, telegram: false);
        var secretsField = typeof(BriefService).GetField("_secrets", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var secrets = (RuntimeSecrets)secretsField!.GetValue(service)!;
        secrets.Apply("runtime-token", null, null, null, null);

        await service.EnsureTelegramChatIdAsync();

        Assert.True(service.TelegramConfigured);
        Assert.Equal("424242", service.CurrentChatId);
        Assert.Contains(handler.Requests, request => request.RequestUri?.ToString().Contains("getUpdates", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(handler.Requests, request => request.RequestUri?.ToString().Contains("sendMessage", StringComparison.Ordinal) == true);

        var run = await service.AnalyzeDemoAsync();
        var delivery = await service.SendAsync(run);
        Assert.True(delivery.Ok);
        Assert.Contains(handler.Bodies, body => body.Contains("424242", StringComparison.Ordinal));
    }
}
