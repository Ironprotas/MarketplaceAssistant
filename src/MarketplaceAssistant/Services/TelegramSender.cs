using System.Text;
using System.Text.Json;

namespace MarketplaceAssistant;

public sealed class TelegramSender
{
    private readonly HttpClient _http;

    public TelegramSender(HttpClient http)
    {
        _http = http;
    }

    public async Task<ChatResolveOutcome> ResolveChatIdAsync(string token, CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.telegram.org/bot{token}/getUpdates?timeout=0");
            using var response = await _http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if ((int)response.StatusCode == 409)
            {
                return new ChatResolveOutcome
                {
                    Error = "У бота включён webhook, поэтому Chat ID нельзя получить автоматически. Введите Chat ID вручную"
                };
            }

            if (!TryReadTelegramOk(body, out var ok, out var description) || !response.IsSuccessStatusCode || !ok)
            {
                return new ChatResolveOutcome
                {
                    Error = TelegramError("получить Chat ID", response.StatusCode, description, token)
                };
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
            {
                return new ChatResolveOutcome { Error = "Telegram не отдал список сообщений боту" };
            }

            string? chatId = null;
            foreach (var update in result.EnumerateArray())
            {
                var candidate = ReadChatId(update);
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    chatId = candidate;
                }
            }

            if (string.IsNullOrWhiteSpace(chatId))
            {
                return new ChatResolveOutcome
                {
                    Error = "Напишите боту любое сообщение и снова нажмите «Применить ключи», либо введите Chat ID вручную"
                };
            }

            return new ChatResolveOutcome { ChatId = chatId };
        }
        catch (OperationCanceledException)
        {
            return new ChatResolveOutcome { Error = "истекло время запроса Chat ID к Telegram" };
        }
        catch (JsonException)
        {
            return new ChatResolveOutcome { Error = "Telegram вернул неразборчивый ответ при запросе Chat ID" };
        }
        catch (Exception)
        {
            return new ChatResolveOutcome { Error = "не удалось получить Chat ID по токену бота" };
        }
    }

    public async Task<DeliveryOutcome> SendAsync(string token, string chatId, string text, CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.telegram.org/bot{token}/sendMessage");
            var payload = JsonSerializer.Serialize(new { chat_id = chatId, text });
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var response = await _http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!TryReadTelegramOk(body, out var ok, out var description) || !response.IsSuccessStatusCode || !ok)
            {
                return new DeliveryOutcome
                {
                    Attempted = true,
                    Ok = false,
                    Error = TelegramError("отправить сообщение", response.StatusCode, description, token)
                };
            }

            return new DeliveryOutcome
            {
                Attempted = true,
                Ok = true
            };
        }
        catch (OperationCanceledException)
        {
            return new DeliveryOutcome { Attempted = true, Ok = false, Error = "истекло время отправки в Telegram. Можно повторить вручную." };
        }
        catch (JsonException)
        {
            return new DeliveryOutcome { Attempted = true, Ok = false, Error = "Telegram вернул неразборчивый ответ" };
        }
        catch (Exception)
        {
            return new DeliveryOutcome { Attempted = true, Ok = false, Error = "ошибка доставки в Telegram" };
        }
    }

    private static bool TryReadTelegramOk(string body, out bool ok, out string? description)
    {
        ok = false;
        description = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("description", out var descriptionElement) &&
                descriptionElement.ValueKind == JsonValueKind.String)
            {
                description = descriptionElement.GetString();
            }

            if (!doc.RootElement.TryGetProperty("ok", out var okElement))
            {
                return false;
            }

            ok = okElement.ValueKind == JsonValueKind.True;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string TelegramError(string action, System.Net.HttpStatusCode status, string? description, string token)
    {
        var safeDescription = SecretRedactor.Redact(description, token);
        if (!string.IsNullOrWhiteSpace(safeDescription) &&
            !SecretRedactor.ContainsSecret(safeDescription, token))
        {
            return $"Не удалось {action}: Telegram вернул HTTP {(int)status}. {safeDescription}";
        }

        if ((int)status > 0)
        {
            return $"Не удалось {action}: Telegram вернул HTTP {(int)status}";
        }

        return $"Не удалось {action}: Telegram вернул ответ без подтверждения ok";
    }

    private static string? ReadChatId(JsonElement update)
    {
        foreach (var name in new[] { "message", "edited_message", "channel_post", "edited_channel_post" })
        {
            if (update.TryGetProperty(name, out var message) &&
                message.TryGetProperty("chat", out var chat) &&
                chat.TryGetProperty("id", out var id))
            {
                return id.ValueKind == JsonValueKind.Number ? id.GetRawText() : id.GetString();
            }
        }

        if (update.TryGetProperty("callback_query", out var callback) &&
            callback.TryGetProperty("message", out var callbackMessage) &&
            callbackMessage.TryGetProperty("chat", out var callbackChat) &&
            callbackChat.TryGetProperty("id", out var callbackId))
        {
            return callbackId.ValueKind == JsonValueKind.Number ? callbackId.GetRawText() : callbackId.GetString();
        }

        return null;
    }
}

public sealed class ChatResolveOutcome
{
    public string? ChatId { get; init; }
    public string? Error { get; init; }
}
