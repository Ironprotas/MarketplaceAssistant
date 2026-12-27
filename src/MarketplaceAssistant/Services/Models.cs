namespace MarketplaceAssistant;

public sealed class SalesRow
{
    public int LineNumber { get; init; }
    public DateOnly Date { get; init; }
    public string Sku { get; init; } = "";
    public int Orders { get; init; }
    public decimal Revenue { get; init; }
    public decimal AdSpend { get; init; }
    public int Stock { get; init; }
    public string Name { get; init; } = "";
    public decimal? CostPrice { get; init; }
    public decimal? Commission { get; init; }
    public decimal? Logistics { get; init; }
}

public enum RecommendationSource
{
    Rules,
    LiveLlm,
    DemoSnapshot,
    Fallback
}

public enum SignalKind
{
    OutOfStock = 0,
    NegativeResult = 1,
    AdsWithoutRevenue = 2,
    CriticalStock = 3,
    LowStock = 4,
    HighDrr = 5,
    OrderDrop = 6
}

public sealed class Signal
{
    public SignalKind Kind { get; init; }
    public bool IsUrgent { get; init; }
    public string Code { get; init; } = "";
    public string Reason { get; init; } = "";
}

public sealed class ProductDayHistory
{
    public DateOnly Date { get; init; }
    public int Orders { get; init; }
    public decimal Revenue { get; init; }
    public decimal AdSpend { get; init; }
    public int Stock { get; init; }
}

public sealed class ProductAnalysis
{
    public string Sku { get; init; } = "";
    public string Name { get; init; } = "";
    public int Orders { get; init; }
    public int PreviousOrders { get; init; }
    public decimal Revenue { get; init; }
    public decimal AdSpend { get; init; }
    public int Stock { get; init; }
    public decimal AverageOrders { get; init; }
    public decimal? StockDays { get; init; }
    public decimal? DrrPercent { get; init; }
    public decimal? CostPrice { get; init; }
    public decimal? Commission { get; init; }
    public decimal? Logistics { get; init; }
    public decimal? Result { get; init; }
    public decimal? ResultBeforeAds { get; init; }
    public decimal? OrderChangePercent { get; init; }
    public bool MarginKnown { get; init; }
    public List<ProductDayHistory> History { get; init; } = [];
    public List<Signal> Signals { get; init; } = [];
    public string DefaultActionCode { get; set; } = "";
    public List<string> AllowedActionCodes { get; set; } = [];
    public string RecommendedActionCode { get; set; } = "";
    public string RecommendedActionText { get; set; } = "";
    public string RecommendationReason { get; set; } = "";
    public RecommendationSource Source { get; set; } = RecommendationSource.Rules;
    public string StatusText =>
        Signals.Count == 0 ? "Норма" : Signals.Any(s => s.IsUrgent) ? "Срочно" : "Проверить";
}

public sealed class StoreTotals
{
    public DateOnly ReportDate { get; init; }
    public DateOnly PreviousDate { get; init; }
    public decimal Revenue { get; init; }
    public decimal PreviousRevenue { get; init; }
    public decimal? RevenueChangePercent { get; init; }
    public int Orders { get; init; }
    public int PreviousOrders { get; init; }
    public decimal? OrderChangePercent { get; init; }
    public decimal AdSpend { get; init; }
    public decimal? DrrPercent { get; init; }
    public decimal? Result { get; init; }
    public bool ResultKnown { get; init; }
    public int ProductCount { get; init; }
    public int ProblemCount { get; init; }
}

public sealed class AnalysisResult
{
    public StoreTotals Totals { get; init; } = new();
    public List<ProductAnalysis> Products { get; init; } = [];
    public List<ProductAnalysis> RankedProblems { get; init; } = [];
    public List<ProductAnalysis> RankedAll { get; init; } = [];
}

public sealed class LlmUsage
{
    public int? PromptTokens { get; init; }
    public int? CompletionTokens { get; init; }
    public int? TotalTokens { get; init; }
}

public sealed class RecommendationOutcome
{
    public string Source { get; init; } = "rules";
    public string? FallbackReason { get; init; }
    public long? LlmDurationMs { get; init; }
    public LlmUsage? Usage { get; init; }
    public string? Model { get; init; }
    public int ProblemCount { get; set; }
    public int SentToModelCount { get; set; }
    public int RulesCount { get; set; }
    public int FallbackCount { get; set; }
    public int LlmRequestCount { get; set; }
}

public sealed class DeliveryOutcome
{
    public bool Attempted { get; init; }
    public bool? Ok { get; init; }
    public string? Error { get; init; }
}

public sealed class BriefRun
{
    public string RunId { get; init; } = "";
    public AnalysisResult Analysis { get; init; } = new();
    public string Message { get; set; } = "";
    public RecommendationOutcome Recommendations { get; init; } = new();
    public DeliveryOutcome Delivery { get; set; } = new();
    public string? ReportPath { get; set; }
    public string? ReportError { get; set; }
    public long DurationMs { get; init; }
    public bool Demo { get; init; }
    public bool SentSuccessfully { get; set; }
    public bool SendInProgress { get; set; }
    public string? CsvSha256 { get; init; }
    public bool CanSaveDemoSnapshot =>
        Analysis.Products.Any(product => product.Source == RecommendationSource.LiveLlm);
}
