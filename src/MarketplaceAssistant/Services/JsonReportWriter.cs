using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MarketplaceAssistant;

public static class JsonReportWriter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Write(
        string outputDirectory,
        AnalysisResult analysis,
        string message,
        RecommendationOutcome recommendations,
        DeliveryOutcome delivery,
        long totalDurationMs,
        string runId)
    {
        Directory.CreateDirectory(outputDirectory);
        var path = Path.Combine(outputDirectory, $"brief-{analysis.Totals.ReportDate:yyyy-MM-dd}-{runId}.json");
        var report = new
        {
            runId,
            reportDate = analysis.Totals.ReportDate.ToString("yyyy-MM-dd"),
            adviceSource = recommendations.Source,
            fallbackReason = recommendations.FallbackReason,
            totals = analysis.Totals,
            products = analysis.Products.Select(ToProductDto),
            top = analysis.RankedProblems.Take(AnalysisSettings.Default.TopCount).Select(p => p.Sku),
            message,
            delivery,
            timings = new
            {
                totalMs = totalDurationMs,
                llmMs = recommendations.LlmDurationMs
            },
            llmUsage = recommendations.Usage,
            diagnostics = new
            {
                problemCount = recommendations.ProblemCount,
                sentToModelCount = recommendations.SentToModelCount,
                rulesCount = recommendations.RulesCount,
                fallbackCount = recommendations.FallbackCount,
                llmRequestCount = recommendations.LlmRequestCount,
                inputTokens = recommendations.Usage?.PromptTokens,
                outputTokens = recommendations.Usage?.CompletionTokens,
                totalTokens = recommendations.Usage?.TotalTokens,
                llmDurationMs = recommendations.LlmDurationMs
            }
        };

        File.WriteAllText(path, JsonSerializer.Serialize(report, Options));
        return path;
    }

    private static object ToProductDto(ProductAnalysis product) => new
    {
        sku = product.Sku,
        name = product.Name,
        orders = product.Orders,
        previousOrders = product.PreviousOrders,
        revenue = product.Revenue,
        adSpend = product.AdSpend,
        stock = product.Stock,
        averageOrders = product.AverageOrders,
        stockDays = product.StockDays,
        drrPercent = product.DrrPercent,
        result = product.Result,
        resultBeforeAds = product.ResultBeforeAds,
        orderChangePercent = product.OrderChangePercent,
        marginKnown = product.MarginKnown,
        signals = product.Signals.Select(s => new { code = s.Code, urgent = s.IsUrgent, reason = s.Reason }),
        defaultActionCode = string.IsNullOrEmpty(product.DefaultActionCode) ? null : product.DefaultActionCode,
        recommendedActionCode = string.IsNullOrEmpty(product.RecommendedActionCode) ? null : product.RecommendedActionCode,
        recommendedActionText = string.IsNullOrEmpty(product.RecommendedActionText) ? null : product.RecommendedActionText,
        recommendationReason = string.IsNullOrEmpty(product.RecommendationReason) ? null : product.RecommendationReason,
        recommendationSource = product.Signals.Count == 0 ? null : product.Source.ToString()
    };
}
