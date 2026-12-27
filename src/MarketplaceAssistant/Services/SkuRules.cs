namespace MarketplaceAssistant;

public static class SkuRules
{
    public const int MaxLength = 32;

    public static bool IsValid(string? sku)
    {
        if (string.IsNullOrWhiteSpace(sku) || sku.Length > MaxLength)
        {
            return false;
        }

        foreach (var ch in sku)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not '-' and not '_')
            {
                return false;
            }
        }

        return true;
    }
}
