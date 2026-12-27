namespace MarketplaceAssistant;

public sealed class TelegramOptions
{
    public string BotToken { get; set; } = "";
    public string ChatId { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 15;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(BotToken) && !string.IsNullOrWhiteSpace(ChatId);
}

public sealed class LlmOptions
{
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string ReasoningEffort { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 45;
    public int MaxRetries { get; set; } = 1;
    public int RetryDelaySeconds { get; set; } = 2;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(Model);
}

public sealed class LlmCallSettings
{
    public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromSeconds(45);
    public int MaxRetries { get; init; } = 1;
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    public int MaxAttempts => Math.Max(MaxRetries, 0) + 1;

    public TimeSpan TotalBudget =>
        TimeSpan.FromTicks(AttemptTimeout.Ticks * MaxAttempts + RetryDelay.Ticks * Math.Max(MaxRetries, 0));

    public static LlmCallSettings From(LlmOptions options)
    {
        var timeoutSeconds = options.TimeoutSeconds > 0 ? options.TimeoutSeconds : 45;
        var retries = options.MaxRetries < 0 ? 0 : options.MaxRetries;
        var delaySeconds = options.RetryDelaySeconds < 0 ? 0 : options.RetryDelaySeconds;
        return new LlmCallSettings
        {
            AttemptTimeout = TimeSpan.FromSeconds(timeoutSeconds),
            MaxRetries = retries,
            RetryDelay = TimeSpan.FromSeconds(delaySeconds)
        };
    }
}
