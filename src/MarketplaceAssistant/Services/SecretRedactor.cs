using System.Text.RegularExpressions;

namespace MarketplaceAssistant;

public static class SecretRedactor
{
    private static readonly Regex TelegramBotUrl = new(
        @"https://api\.telegram\.org/bot[^/\s]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string Redact(string? text, params string?[] secrets)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var result = TelegramBotUrl.Replace(text, "https://api.telegram.org/bot***");
        foreach (var secret in secrets)
        {
            if (!string.IsNullOrWhiteSpace(secret))
            {
                result = result.Replace(secret, "***", StringComparison.Ordinal);
            }
        }

        return result;
    }

    public static bool ContainsSecret(string? text, params string?[] secrets)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (text.Contains("api.telegram.org/bot", StringComparison.OrdinalIgnoreCase) &&
            !text.Contains("api.telegram.org/bot***", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return secrets.Any(secret =>
            !string.IsNullOrWhiteSpace(secret) &&
            text.Contains(secret, StringComparison.Ordinal));
    }
}
