namespace MarketplaceAssistant;

public static class RecommendationReasonRules
{
    public const int MaxLength = 200;

    public static bool TryNormalize(string? reason, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(reason))
        {
            return false;
        }

        var text = reason.Trim();
        if (text.Length > MaxLength || text.Any(char.IsDigit) || !text.Any(IsCyrillic))
        {
            return false;
        }

        normalized = text;
        return true;
    }

    private static bool IsCyrillic(char value) => value is >= '\u0400' and <= '\u04FF';
}
