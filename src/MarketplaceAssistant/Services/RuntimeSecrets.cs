namespace MarketplaceAssistant;

public sealed class RuntimeSecrets
{
    private readonly object _gate = new();
    private string _botToken = "";
    private string _chatId = "";
    private string _baseUrl = "";
    private string _model = "";
    private string _apiKey = "";

    public void Apply(string? botToken, string? chatId, string? baseUrl, string? model, string? apiKey)
    {
        lock (_gate)
        {
            SetIfPresent(ref _botToken, botToken);
            SetIfPresent(ref _chatId, chatId);
            SetIfPresent(ref _baseUrl, baseUrl);
            SetIfPresent(ref _model, model);
            SetIfPresent(ref _apiKey, apiKey);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _botToken = "";
            _chatId = "";
            _baseUrl = "";
            _model = "";
            _apiKey = "";
        }
    }

    public SecretStatus Status
    {
        get
        {
            lock (_gate)
            {
                return new SecretStatus(
                    !string.IsNullOrWhiteSpace(_botToken),
                    !string.IsNullOrWhiteSpace(_chatId),
                    !string.IsNullOrWhiteSpace(_baseUrl),
                    !string.IsNullOrWhiteSpace(_model),
                    !string.IsNullOrWhiteSpace(_apiKey));
            }
        }
    }

    public TelegramOptions EffectiveTelegram(TelegramOptions fallback)
    {
        lock (_gate)
        {
            return new TelegramOptions
            {
                BotToken = Pick(_botToken, fallback.BotToken),
                ChatId = Pick(_chatId, fallback.ChatId),
                TimeoutSeconds = fallback.TimeoutSeconds
            };
        }
    }

    public LlmOptions EffectiveLlm(LlmOptions fallback)
    {
        lock (_gate)
        {
            return new LlmOptions
            {
                BaseUrl = Pick(_baseUrl, fallback.BaseUrl),
                Model = Pick(_model, fallback.Model),
                ApiKey = Pick(_apiKey, fallback.ApiKey),
                ReasoningEffort = fallback.ReasoningEffort,
                TimeoutSeconds = fallback.TimeoutSeconds,
                MaxRetries = fallback.MaxRetries,
                RetryDelaySeconds = fallback.RetryDelaySeconds
            };
        }
    }

    private static void SetIfPresent(ref string target, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            target = value.Trim();
        }
    }

    private static string Pick(string current, string fallback) =>
        string.IsNullOrWhiteSpace(current) ? fallback : current;
}

public sealed record SecretStatus(
    bool TelegramTokenSet,
    bool ChatIdSet,
    bool LlmUrlSet,
    bool LlmModelSet,
    bool LlmApiKeySet);
