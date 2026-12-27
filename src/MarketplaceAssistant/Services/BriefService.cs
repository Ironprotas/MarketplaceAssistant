using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MarketplaceAssistant;

public sealed class BriefService
{
    public const int MaxUploadBytes = 1_000_000;

    private readonly HttpClient _http;
    private readonly IWebHostEnvironment _env;
    private readonly TelegramOptions _telegram;
    private readonly LlmOptions _llm;
    private readonly RuntimeSecrets _secrets;
    private readonly ILogger<BriefService> _logger;
    private readonly AnalysisSettings _settings;

    public BriefService(
        HttpClient http,
        IWebHostEnvironment env,
        IOptions<TelegramOptions> telegram,
        IOptions<LlmOptions> llm,
        RuntimeSecrets secrets,
        ILogger<BriefService> logger)
    {
        _http = http;
        _env = env;
        _telegram = telegram.Value;
        _llm = llm.Value;
        _secrets = secrets;
        _logger = logger;
        _settings = AnalysisSettings.Default;
    }

    public bool TelegramConfigured => CurrentTelegram().IsConfigured;
    public bool TelegramTokenSet => !string.IsNullOrWhiteSpace(CurrentTelegram().BotToken);
    public bool ChatIdSet => !string.IsNullOrWhiteSpace(CurrentTelegram().ChatId);
    public string? CurrentChatId => ChatIdSet ? CurrentTelegram().ChatId : null;
    public bool LlmConfigured => CurrentLlm().IsConfigured;
    public string? LlmModel => string.IsNullOrWhiteSpace(CurrentLlm().Model) ? null : CurrentLlm().Model;
    public SecretStatus SecretStatus => _secrets.Status;
    public string? TelegramSetupHint { get; private set; }

    public async Task EnsureTelegramChatIdAsync(CancellationToken cancellationToken = default)
    {
        TelegramSetupHint = null;
        var telegram = CurrentTelegram();
        if (string.IsNullOrWhiteSpace(telegram.BotToken) || !string.IsNullOrWhiteSpace(telegram.ChatId))
        {
            return;
        }

        var sender = new TelegramSender(_http);
        var resolved = await WithTelegramTimeout(
            token => sender.ResolveChatIdAsync(telegram.BotToken, token),
            cancellationToken);
        if (!string.IsNullOrWhiteSpace(resolved.ChatId))
        {
            _secrets.Apply(null, resolved.ChatId, null, null, null);
            return;
        }

        TelegramSetupHint = SecretRedactor.Redact(resolved.Error, telegram.BotToken);
    }

    public async Task<BriefRun> AnalyzeDemoAsync(CancellationToken cancellationToken = default)
    {
        var path = PathResolver.FindDataFile(_env.ContentRootPath);
        await using var stream = File.OpenRead(path);
        return await AnalyzeAsync(stream, demo: true, useAi: true, cancellationToken);
    }

    public async Task<BriefRun> AnalyzePreparedDemoAsync(CancellationToken cancellationToken = default)
    {
        var path = PathResolver.FindDataFile(_env.ContentRootPath);
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        var started = Stopwatch.StartNew();
        await using var stream = new MemoryStream(bytes, writable: false);
        var rows = SalesCsvReader.Read(stream);
        var analysis = Analyzer.Analyze(rows, _settings);
        LlmAdvisor.ApplyRules(analysis);
        var csvSha256 = DemoSnapshotStore.HashBytes(bytes);
        var prompts = PathResolver.FindPromptsDirectory(_env.ContentRootPath);
        var promptVersion = DemoSnapshotStore.ComputePromptVersion(prompts);
        var snapshotPath = PathResolver.DemoSnapshotPath(_env.ContentRootPath);
        var snapshot = DemoSnapshotStore.TryRead(snapshotPath);
        RecommendationOutcome recommendations;
        if (snapshot is null)
        {
            recommendations = RulesDemo(analysis, "Сохранённый ответ модели не найден. Используются бизнес-правила.");
            _logger.LogInformation("Демо-сводка использует бизнес-правила: сохранённый ответ модели не найден.");
        }
        else if (!DemoSnapshotStore.Matches(snapshot, csvSha256, promptVersion) ||
                 !DemoSnapshotStore.TryApply(analysis, snapshot, _settings.TopCount))
        {
            LlmAdvisor.ApplyRules(analysis);
            recommendations = RulesDemo(analysis, "Сохранённый ответ модели не подходит к текущему CSV или промпту. Используются бизнес-правила.");
            _logger.LogInformation("Демо-сводка использует бизнес-правила: сохранённый ответ модели не совпал с CSV или промптом.");
        }
        else
        {
            recommendations = new RecommendationOutcome
            {
                Source = "demo",
                Model = snapshot.Model,
                ProblemCount = analysis.Totals.ProblemCount,
                SentToModelCount = 0,
                RulesCount = analysis.Products.Count(product => product.Signals.Count > 0 && product.Source == RecommendationSource.Rules),
                FallbackCount = 0,
                LlmRequestCount = 0
            };
            _logger.LogInformation("Демо-сводка использует ранее сохранённый ответ модели.");
        }

        return await FinishRunAsync(analysis, recommendations, started, demo: true, csvSha256, cancellationToken);
    }

    public async Task<BriefRun> AnalyzeUploadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        return await AnalyzeAsync(stream, demo: false, useAi: true, cancellationToken);
    }

    public async Task<BriefRun> AnalyzeAsync(Stream stream, bool demo, bool useAi, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.StartNew();
        await using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        buffer.Position = 0;
        var rows = SalesCsvReader.Read(buffer);
        var analysis = Analyzer.Analyze(rows, _settings);
        var prompts = PathResolver.FindPromptsDirectory(_env.ContentRootPath);
        var llm = CurrentLlm();
        var advisor = new LlmAdvisor(_http);
        var recommendations = await advisor.ApplyAsync(
            analysis,
            prompts,
            llm.BaseUrl,
            llm.Model,
            llm.ApiKey,
            enabled: useAi,
            _settings,
            cancellationToken,
            llm.ReasoningEffort,
            LlmCallSettings.From(llm));
        if (recommendations.Source == "llm")
        {
            _logger.LogInformation("Рекомендации получены от модели.");
        }
        else if (recommendations.Source == "fallback")
        {
            _logger.LogInformation("Рекомендации взяты из резервного режима: {Reason}", recommendations.FallbackReason);
        }
        else
        {
            _logger.LogInformation("Рекомендации взяты из правил: {Reason}", recommendations.FallbackReason);
        }

        return await FinishRunAsync(
            analysis,
            recommendations,
            started,
            demo,
            DemoSnapshotStore.HashBytes(bytes),
            cancellationToken);
    }

    public string SaveDemoSnapshot(BriefRun run)
    {
        if (!run.CanSaveDemoSnapshot || string.IsNullOrWhiteSpace(run.Recommendations.Model) || string.IsNullOrWhiteSpace(run.CsvSha256))
        {
            return "Сохранить можно только настоящий ответ модели.";
        }

        var demoPath = PathResolver.FindDataFile(_env.ContentRootPath);
        var demoHash = DemoSnapshotStore.HashFile(demoPath);
        if (!string.Equals(run.CsvSha256, demoHash, StringComparison.OrdinalIgnoreCase))
        {
            return "Демонстрационный ответ сохраняется только для встроенного data/sales.csv.";
        }

        var prompts = PathResolver.FindPromptsDirectory(_env.ContentRootPath);
        var items = run.Analysis.Products
            .Where(product => product.Source == RecommendationSource.LiveLlm)
            .Select(product => new DemoSnapshotItem
            {
                Sku = product.Sku,
                Action = product.RecommendedActionCode,
                Reason = product.RecommendationReason
            })
            .ToList();
        if (items.Count == 0)
        {
            return "Сохранить можно только настоящий ответ модели.";
        }

        var snapshot = new DemoSnapshot
        {
            Model = run.Recommendations.Model,
            GeneratedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            CsvSha256 = run.CsvSha256,
            PromptVersion = DemoSnapshotStore.ComputePromptVersion(prompts),
            Response = new DemoSnapshotResponse { Items = items }
        };
        var path = PathResolver.DemoSnapshotPath(_env.ContentRootPath);
        DemoSnapshotStore.Write(path, snapshot);
        _logger.LogInformation("Сохранён демонстрационный ответ модели.");
        return "Ответ модели сохранён в data/demo-ai-response.json.";
    }

    private static RecommendationOutcome RulesDemo(AnalysisResult analysis, string? reason) => new()
    {
        Source = "rules",
        FallbackReason = reason,
        ProblemCount = analysis.Totals.ProblemCount,
        SentToModelCount = 0,
        RulesCount = analysis.Products.Count(product => product.Signals.Count > 0),
        FallbackCount = 0,
        LlmRequestCount = 0
    };

    private Task<BriefRun> FinishRunAsync(
        AnalysisResult analysis,
        RecommendationOutcome recommendations,
        Stopwatch started,
        bool demo,
        string csvSha256,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var message = BriefFormatter.Format(analysis, _settings);
        var run = new BriefRun
        {
            RunId = Guid.NewGuid().ToString("N")[..8],
            Analysis = analysis,
            Message = message,
            Recommendations = recommendations,
            DurationMs = started.ElapsedMilliseconds,
            Demo = demo,
            CsvSha256 = csvSha256
        };

        try
        {
            run.ReportPath = JsonReportWriter.Write(
                PathResolver.ReportsDirectory(_env.ContentRootPath),
                analysis,
                message,
                recommendations,
                run.Delivery,
                run.DurationMs,
                run.RunId);
        }
        catch (Exception)
        {
            run.ReportError = "Не удалось сохранить JSON-отчёт. Предпросмотр доступен.";
        }

        return Task.FromResult(run);
    }

    public async Task<DeliveryOutcome> SendAsync(BriefRun run, CancellationToken cancellationToken = default)
    {
        if (run.SentSuccessfully)
        {
            return run.Delivery;
        }

        if (run.SendInProgress)
        {
            return new DeliveryOutcome
            {
                Attempted = false,
                Ok = false,
                Error = "Отправка уже выполняется."
            };
        }

        var telegram = CurrentTelegram();
        if (!telegram.IsConfigured)
        {
            return new DeliveryOutcome
            {
                Attempted = false,
                Ok = false,
                Error = "Введите токен бота и Chat ID в блоке «Ключи» и нажмите «Применить ключи»."
            };
        }

        run.SendInProgress = true;
        DeliveryOutcome delivery;
        try
        {
            var sender = new TelegramSender(_http);
            delivery = await WithTelegramTimeout(
                token => sender.SendAsync(telegram.BotToken, telegram.ChatId, run.Message, token),
                cancellationToken);
        }
        finally
        {
            run.SendInProgress = false;
        }

        delivery = new DeliveryOutcome
        {
            Attempted = delivery.Attempted,
            Ok = delivery.Ok,
            Error = string.IsNullOrWhiteSpace(delivery.Error)
                ? delivery.Error
                : SecretRedactor.Redact(delivery.Error, telegram.BotToken, telegram.ChatId)
        };
        run.Delivery = delivery;
        run.SentSuccessfully = delivery.Ok == true;
        if (delivery.Ok == true)
        {
            _logger.LogInformation("Сообщение отправлено в Telegram.");
        }
        else
        {
            _logger.LogInformation(
                "Доставка в Telegram не удалась: {Reason}",
                SecretRedactor.Redact(delivery.Error ?? "неизвестная причина", telegram.BotToken, telegram.ChatId));
        }

        try
        {
            run.ReportPath = JsonReportWriter.Write(
                PathResolver.ReportsDirectory(_env.ContentRootPath),
                run.Analysis,
                run.Message,
                run.Recommendations,
                delivery,
                run.DurationMs,
                run.RunId);
        }
        catch (Exception)
        {
            run.ReportError = "Доставка обработана, но JSON-отчёт не удалось обновить.";
        }

        return delivery;
    }

    private async Task<T> WithTelegramTimeout<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        var seconds = CurrentTelegram().TimeoutSeconds;
        if (seconds <= 0)
        {
            seconds = 15;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(seconds));
        return await action(timeoutCts.Token);
    }

    private TelegramOptions CurrentTelegram() => _secrets.EffectiveTelegram(_telegram);

    private LlmOptions CurrentLlm()
    {
        var llm = _secrets.EffectiveLlm(_llm);
        if (!string.IsNullOrWhiteSpace(llm.BaseUrl))
        {
            llm.BaseUrl = LlmAdvisor.PrepareBaseUrl(llm.BaseUrl, RunningInContainer());
        }

        return llm;
    }

    private static bool RunningInContainer() =>
        string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);
}
