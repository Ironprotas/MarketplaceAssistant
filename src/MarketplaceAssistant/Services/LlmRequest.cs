using System.Text.Json.Serialization;

namespace MarketplaceAssistant;

public sealed class LlmProductRequest
{
    public string Sku { get; init; } = "";
    public int Priority { get; init; }
    public int Orders { get; init; }
    public decimal Revenue { get; init; }
    public decimal AdvertisingCost { get; init; }
    public decimal? AdvertisingRatio { get; init; }
    public decimal? CostPrice { get; init; }
    public decimal? Commission { get; init; }
    public decimal? Logistics { get; init; }
    public decimal? FinancialResult { get; init; }
    public decimal? FinancialResultBeforeAds { get; init; }
    public int Stock { get; init; }
    public decimal? StockDays { get; init; }
    public decimal AverageDailyOrders { get; init; }
    public decimal? OrdersChangePercent { get; init; }
    public string[] Signals { get; init; } = [];
    [JsonPropertyName("allowed_actions")]
    public LlmAllowedActionRequest[] AllowedActions { get; init; } = [];
    public LlmHistoryDayRequest[] History { get; init; } = [];
}

public sealed class LlmAllowedActionRequest
{
    public string Code { get; init; } = "";
    public string Description { get; init; } = "";
}

public sealed class LlmHistoryDayRequest
{
    public string Date { get; init; } = "";
    public int Orders { get; init; }
    public decimal Revenue { get; init; }
    public decimal AdvertisingCost { get; init; }
    public int Stock { get; init; }
}
