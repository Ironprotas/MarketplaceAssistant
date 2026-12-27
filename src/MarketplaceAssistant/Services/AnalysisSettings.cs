namespace MarketplaceAssistant;

public sealed class AnalysisSettings
{
    public decimal CriticalStockDays { get; init; } = 3m;
    public decimal LowStockDays { get; init; } = 7m;
    public decimal HighDrrPercent { get; init; } = 15m;
    public decimal OrderDropPercent { get; init; } = 30m;
    public int MinPreviousOrdersForDrop { get; init; } = 5;
    public int TopCount { get; init; } = 5;

    public static AnalysisSettings Default { get; } = new();
}
