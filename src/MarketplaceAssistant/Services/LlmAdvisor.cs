using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MarketplaceAssistant;

public sealed class LlmAdvisor
{
    public const int MaxCompletionTokens = 1200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions RequestJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = true
    };

    private readonly HttpClient _http;

    public LlmAdvisor(HttpClient http)
    {
        _http = http;
    }

    public async Task<RecommendationOutcome> ApplyAsync(
        AnalysisResult analysis,
        string promptsDirectory,
        string? baseUrl,
        string? model,
        string? apiKey,
        bool enabled,
        AnalysisSettings settings,
        CancellationToken cancellationToken = default,
        string? reasoningEffort = null,
        LlmCallSettings? callSettings = null)
    {
        ApplyRules(analysis);
        var modelName = NormalizeModel(model);
        var limits = callSettings ?? LlmCallSettings.From(new LlmOptions());

        var top = analysis.RankedProblems.Take(settings.TopCount).ToList();
        var sent = top.Where(NeedsModelChoice).ToList();
        if (!enabled)
        {
            return RulesOutcome(analysis, "запрос к модели отключён", modelName);
        }

        if (top.Count == 0)
        {
            return RulesOutcome(analysis, "проблемных товаров нет, запрос к модели не нужен", modelName);
        }

        if (sent.Count == 0)
        {
            return RulesOutcome(analysis, "у товаров топ-списка одно допустимое действие, запрос к модели не нужен", modelName);
        }

        if (string.IsNullOrWhiteSpace(baseUrl) && string.IsNullOrWhiteSpace(model))
        {
            return RulesOutcome(analysis, "не заданы адрес и имя модели", modelName);
        }

        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return RulesOutcome(analysis, "не задан адрес модели", modelName);
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            return RulesOutcome(analysis, "не задано имя модели", modelName);
        }

        if (sent.Any(product => !SkuRules.IsValid(product.Sku)))
        {
            ApplyFallback(sent);
            return Finish(analysis, "fallback", "SKU не прошёл проверку формата", modelName, null, null, sent.Count, 0);
        }

        var started = Stopwatch.StartNew();
        var requestCount = 0;
        LlmUsage? lastUsage = null;
        try
        {
            var systemPrompt = await File.ReadAllTextAsync(Path.Combine(promptsDirectory, "system.txt"), cancellationToken);
            var userTemplate = await File.ReadAllTextAsync(Path.Combine(promptsDirectory, "user.txt"), cancellationToken);
            var itemsJson = BuildItemsJson(analysis, sent);
            var userPrompt = userTemplate
                .Replace("{{REPORT_DATE}}", analysis.Totals.ReportDate.ToString("yyyy-MM-dd"), StringComparison.Ordinal)
                .Replace("{{ITEMS}}", itemsJson, StringComparison.Ordinal);
            var payloadJson = BuildPayloadJson(baseUrl, model, systemPrompt, userPrompt, reasoningEffort);

            using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budgetCts.CancelAfter(limits.TotalBudget);

            for (var attempt = 1; attempt <= limits.MaxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var remaining = limits.TotalBudget - started.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    return FallbackAfterCall(analysis, sent, "таймаут запроса к модели", modelName, started, lastUsage, requestCount);
                }

                requestCount++;

                var attemptTimeout = remaining < limits.AttemptTimeout ? remaining : limits.AttemptTimeout;
                try
                {
                    using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(budgetCts.Token);
                    attemptCts.CancelAfter(attemptTimeout);
                    using var request = CreateRequest(baseUrl, apiKey, payloadJson);
                    using var response = await _http.SendAsync(request, attemptCts.Token);
                    var body = await response.Content.ReadAsStringAsync(attemptCts.Token);
                    lastUsage = TryReadUsage(body) ?? lastUsage;

                    if (response.IsSuccessStatusCode)
                    {
                        return CompleteSuccessfulBody(analysis, sent, body, modelName, started, lastUsage, requestCount);
                    }

                    var status = (int)response.StatusCode;
                    var reason = $"модель вернула HTTP {status}";
                    if (!IsRetryableStatus(response.StatusCode) || attempt >= limits.MaxAttempts)
                    {
                        return FallbackAfterCall(analysis, sent, reason, modelName, started, lastUsage, requestCount);
                    }

                    var delay = ResolveRetryDelay(response, limits.RetryDelay);
                    if (!await TryWaitBeforeRetryAsync(delay, limits.TotalBudget - started.Elapsed, budgetCts.Token, cancellationToken))
                    {
                        return FallbackAfterCall(analysis, sent, reason, modelName, started, lastUsage, requestCount);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    return FallbackAfterCall(analysis, sent, "таймаут запроса к модели", modelName, started, lastUsage, requestCount);
                }
                catch (Exception ex) when (IsTransientNetworkError(ex))
                {
                    if (attempt >= limits.MaxAttempts ||
                        !await TryWaitBeforeRetryAsync(limits.RetryDelay, limits.TotalBudget - started.Elapsed, budgetCts.Token, cancellationToken))
                    {
                        return FallbackAfterCall(analysis, sent, "не удалось подключиться к модели", modelName, started, lastUsage, requestCount);
                    }
                }
            }

            return FallbackAfterCall(analysis, sent, "ошибка запроса к модели", modelName, started, lastUsage, requestCount);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return FallbackAfterCall(analysis, sent, "таймаут запроса к модели", modelName, started, lastUsage, requestCount);
        }
        catch (HttpRequestException)
        {
            return FallbackAfterCall(analysis, sent, "не удалось подключиться к модели", modelName, started, lastUsage, requestCount);
        }
        catch (Exception)
        {
            return FallbackAfterCall(analysis, sent, "ошибка запроса к модели", modelName, started, lastUsage, requestCount);
        }
    }

    public static bool NeedsModelChoice(ProductAnalysis product) => product.AllowedActionCodes.Count > 1;

    public static void ApplyRules(AnalysisResult analysis)
    {
        foreach (var product in analysis.Products.Where(p => p.Signals.Count > 0))
        {
            ApplyRule(product);
        }
    }

    public static void ApplyFallback(IEnumerable<ProductAnalysis> products)
    {
        foreach (var product in products.Where(p => p.Signals.Count > 0))
        {
            ApplyRule(product);
            product.Source = RecommendationSource.Fallback;
        }
    }

    public static string? ResolveReasoningEffort(string? baseUrl, string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        return IsLocalProvider(baseUrl) ? "none" : null;
    }

    private static void ApplyRule(ProductAnalysis product)
    {
        product.RecommendedActionCode = product.DefaultActionCode;
        product.RecommendedActionText = ActionCatalog.GetText(product.DefaultActionCode);
        product.RecommendationReason = RuleExplanations.For(product.DefaultActionCode);
        product.Source = RecommendationSource.Rules;
    }

    private static RecommendationOutcome RulesOutcome(AnalysisResult analysis, string reason, string? model) =>
        Finish(analysis, "rules", reason, model, null, null, 0, 0);

    private static RecommendationOutcome FallbackAfterCall(
        AnalysisResult analysis,
        IReadOnlyList<ProductAnalysis> sent,
        string reason,
        string? model,
        Stopwatch started,
        LlmUsage? usage,
        int requestCount)
    {
        ApplyFallback(sent);
        return Finish(analysis, "fallback", reason, model, started.ElapsedMilliseconds, usage, sent.Count, requestCount);
    }

    private RecommendationOutcome CompleteSuccessfulBody(
        AnalysisResult analysis,
        IReadOnlyList<ProductAnalysis> sent,
        string body,
        string? model,
        Stopwatch started,
        LlmUsage? usage,
        int requestCount)
    {
        var parsed = ParseCompletion(body);
        usage = parsed.Usage ?? usage;
        if (string.IsNullOrWhiteSpace(parsed.Content))
        {
            ApplyFallback(sent);
            return Finish(analysis, "fallback", "в ответе модели нет текста", model, started.ElapsedMilliseconds, usage, sent.Count, requestCount);
        }

        var applied = ApplyModelActions(analysis, sent, parsed.Content, out var reason);
        if (applied == 0)
        {
            ApplyFallback(sent);
            return Finish(analysis, "fallback", reason, model, started.ElapsedMilliseconds, usage, sent.Count, requestCount);
        }

        var fallbackNote = string.IsNullOrWhiteSpace(reason) ? null : reason;
        return Finish(analysis, "llm", fallbackNote, model, started.ElapsedMilliseconds, usage, sent.Count, requestCount);
    }

    private static string BuildPayloadJson(
        string baseUrl,
        string model,
        string systemPrompt,
        string userPrompt,
        string? reasoningEffort)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["temperature"] = 0,
            ["max_tokens"] = MaxCompletionTokens,
            ["messages"] = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        };
        var effort = ResolveReasoningEffort(baseUrl, reasoningEffort);
        if (!string.IsNullOrWhiteSpace(effort))
        {
            payload["reasoning_effort"] = effort;
        }

        return JsonSerializer.Serialize(payload);
    }

    private static HttpRequestMessage CreateRequest(string baseUrl, string? apiKey, string payloadJson)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, CombineUrl(baseUrl, "chat/completions"));
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        request.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");
        return request;
    }

    public static bool IsRetryableStatus(HttpStatusCode status) =>
        status is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    public static TimeSpan ResolveRetryDelay(HttpResponseMessage response, TimeSpan fallbackDelay)
    {
        var retryAfter = ReadRetryAfter(response);
        return retryAfter ?? fallbackDelay;
    }

    public static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        }

        if (response.Headers.RetryAfter?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
        }

        if (response.Headers.TryGetValues("Retry-After", out var values) &&
            int.TryParse(values.FirstOrDefault(), out var seconds) &&
            seconds >= 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return null;
    }

    private static async Task<bool> TryWaitBeforeRetryAsync(
        TimeSpan delay,
        TimeSpan remaining,
        CancellationToken budgetToken,
        CancellationToken userToken)
    {
        if (delay < TimeSpan.Zero)
        {
            delay = TimeSpan.Zero;
        }

        if (remaining <= TimeSpan.Zero || delay > remaining)
        {
            return false;
        }

        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, budgetToken);
        }

        userToken.ThrowIfCancellationRequested();
        return delay < remaining || delay == TimeSpan.Zero;
    }

    private static bool IsTransientNetworkError(Exception exception) =>
        exception is HttpRequestException or IOException or SocketException ||
        exception.InnerException is IOException or SocketException;

    private static string? NormalizeModel(string? model) =>
        string.IsNullOrWhiteSpace(model) ? null : model.Trim();

    private static RecommendationOutcome Finish(
        AnalysisResult analysis,
        string source,
        string? reason,
        string? model,
        long? duration,
        LlmUsage? usage,
        int sentCount,
        int requestCount)
    {
        var problems = analysis.Products.Where(product => product.Signals.Count > 0).ToList();
        return new RecommendationOutcome
        {
            Source = source,
            FallbackReason = reason,
            LlmDurationMs = duration,
            Usage = usage,
            Model = model,
            ProblemCount = analysis.Totals.ProblemCount,
            SentToModelCount = sentCount,
            RulesCount = problems.Count(product => product.Source == RecommendationSource.Rules),
            FallbackCount = problems.Count(product => product.Source == RecommendationSource.Fallback),
            LlmRequestCount = requestCount
        };
    }

    private static bool IsLocalProvider(string? baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) &&
        (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
         uri.Host == "127.0.0.1" ||
         string.Equals(uri.Host, "host.docker.internal", StringComparison.OrdinalIgnoreCase));

    public static string PrepareBaseUrl(string baseUrl, bool runningInContainer)
    {
        var trimmed = baseUrl.Trim();
        if (!runningInContainer || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return trimmed;
        }

        if (!string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) &&
            uri.Host != "127.0.0.1")
        {
            return trimmed;
        }

        var builder = new UriBuilder(uri) { Host = "host.docker.internal" };
        return builder.Uri.GetComponents(
            UriComponents.Scheme | UriComponents.UserInfo | UriComponents.Host | UriComponents.Port | UriComponents.Path,
            UriFormat.UriEscaped).TrimEnd('/');
    }

    public static string CombineUrl(string baseUrl, string relative)
    {
        var trimmed = baseUrl.TrimEnd('/');
        if (trimmed.EndsWith("/" + relative.TrimStart('/'), StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return trimmed + "/" + relative.TrimStart('/');
    }

    public static string BuildItemsJson(AnalysisResult analysis, IReadOnlyList<ProductAnalysis> top)
    {
        var items = top.Select(product => ToRequest(analysis, product)).ToArray();
        return JsonSerializer.Serialize(items, RequestJsonOptions);
    }

    private static LlmProductRequest ToRequest(AnalysisResult analysis, ProductAnalysis product)
    {
        var priority = analysis.RankedProblems.FindIndex(candidate => candidate.Sku == product.Sku) + 1;
        return new LlmProductRequest
        {
            Sku = product.Sku,
            Priority = priority,
            Orders = product.Orders,
            Revenue = product.Revenue,
            AdvertisingCost = product.AdSpend,
            AdvertisingRatio = product.DrrPercent,
            CostPrice = product.CostPrice,
            Commission = product.Commission,
            Logistics = product.Logistics,
            FinancialResult = product.Result,
            FinancialResultBeforeAds = product.ResultBeforeAds,
            Stock = product.Stock,
            StockDays = product.StockDays,
            AverageDailyOrders = product.AverageOrders,
            OrdersChangePercent = product.OrderChangePercent,
            Signals = product.Signals.Select(signal => signal.Code).ToArray(),
            AllowedActions = product.AllowedActionCodes.Select(code => new LlmAllowedActionRequest
            {
                Code = code,
                Description = ActionCatalog.GetText(code)
            }).ToArray(),
            History = product.History.Select(day => new LlmHistoryDayRequest
            {
                Date = day.Date.ToString("yyyy-MM-dd"),
                Orders = day.Orders,
                Revenue = day.Revenue,
                AdvertisingCost = day.AdSpend,
                Stock = day.Stock
            }).ToArray()
        };
    }

    private static int ApplyModelActions(
        AnalysisResult analysis,
        IReadOnlyList<ProductAnalysis> sent,
        string content,
        out string reason)
    {
        reason = "";
        var json = ExtractJson(content);
        LlmResponse? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<LlmResponse>(json, JsonOptions);
        }
        catch (JsonException)
        {
            reason = "модель вернула битый JSON";
            return 0;
        }

        if (parsed?.Items is null)
        {
            reason = "в ответе модели нет массива items";
            return 0;
        }

        var known = analysis.Products.Select(product => product.Sku).ToHashSet(StringComparer.Ordinal);
        var expected = sent.Select(product => product.Sku).ToHashSet(StringComparer.Ordinal);
        var grouped = parsed.Items
            .GroupBy(item => item.Sku ?? "", StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        var applied = 0;
        var problems = new List<string>();
        foreach (var product in sent)
        {
            if (!grouped.TryGetValue(product.Sku, out var matches) || matches.Count == 0)
            {
                ApplyFallback([product]);
                problems.Add($"модель пропустила SKU {product.Sku}");
                continue;
            }

            if (matches.Count > 1)
            {
                ApplyFallback([product]);
                problems.Add($"модель вернула дубль SKU {product.Sku}");
                continue;
            }

            var item = matches[0];
            if (!known.Contains(product.Sku) || !expected.Contains(item.Sku ?? ""))
            {
                ApplyFallback([product]);
                problems.Add($"SKU {product.Sku} не был отправлен модели");
                continue;
            }

            if (string.IsNullOrWhiteSpace(item.Action) ||
                !ActionCatalog.IsKnown(item.Action) ||
                !product.AllowedActionCodes.Contains(item.Action, StringComparer.Ordinal))
            {
                ApplyFallback([product]);
                problems.Add($"недопустимое действие для SKU {product.Sku}");
                continue;
            }

            if (!RecommendationReasonRules.TryNormalize(item.Reason, out var explanation))
            {
                ApplyFallback([product]);
                problems.Add($"пояснение для SKU {product.Sku} не прошло проверку");
                continue;
            }

            product.RecommendedActionCode = item.Action;
            product.RecommendedActionText = ActionCatalog.GetText(item.Action);
            product.RecommendationReason = explanation;
            product.Source = RecommendationSource.LiveLlm;
            applied++;
        }

        if (grouped.Keys.Any(sku => !string.IsNullOrWhiteSpace(sku) && !expected.Contains(sku)))
        {
            problems.Add("модель вернула SKU, который не отправлялся");
        }

        reason = problems.Count == 0 ? "" : string.Join("; ", problems);
        return applied;
    }

    private static string ExtractJson(string content)
    {
        var text = content.Trim();
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            return text[start..(end + 1)];
        }

        return text;
    }

    private static (string? Content, LlmUsage? Usage) ParseCompletion(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string? content = null;
            if (root.TryGetProperty("choices", out var choices) &&
                choices.GetArrayLength() > 0 &&
                choices[0].TryGetProperty("message", out var message))
            {
                content = ReadMessageText(message, "content");
                if (string.IsNullOrWhiteSpace(content))
                {
                    content = ReadMessageText(message, "reasoning_content");
                }
            }

            return (content, TryReadUsage(root));
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static LlmUsage? TryReadUsage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return TryReadUsage(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static LlmUsage? TryReadUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage))
        {
            return null;
        }

        return new LlmUsage
        {
            PromptTokens = ReadInt(usage, "prompt_tokens"),
            CompletionTokens = ReadInt(usage, "completion_tokens"),
            TotalTokens = ReadInt(usage, "total_tokens")
        };
    }

    private static int? ReadInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : null;

    private static string? ReadMessageText(JsonElement message, string name) =>
        message.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private sealed class LlmResponse
    {
        public List<LlmItem>? Items { get; set; }
    }

    public static int EstimateCompletionTokens(int productCount)
    {
        const int charactersPerItem = 8 + 32 + RecommendationReasonRules.MaxLength + 90;
        var characters = 20 + Math.Max(productCount, 0) * charactersPerItem;
        return (characters + 1) / 2;
    }

    private sealed class LlmItem
    {
        public string? Sku { get; set; }
        public string? Action { get; set; }
        public string? Reason { get; set; }
    }
}
