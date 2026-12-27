namespace MarketplaceAssistant;

public static class BriefFormatter
{
    public static string Format(AnalysisResult analysis, AnalysisSettings? settings = null)
    {
        settings ??= AnalysisSettings.Default;
        var totals = analysis.Totals;
        var lines = new List<string>
        {
            $"Утренняя сводка за {totals.ReportDate:yyyy-MM-dd}",
            $"Выручка: {DisplayFormat.MoneyPlain(totals.Revenue)} ({DisplayFormat.SignedPercentOrNone(totals.RevenueChangePercent)}), заказы: {totals.Orders} ({DisplayFormat.SignedPercentOrNone(totals.OrderChangePercent)})",
            $"Реклама: {DisplayFormat.MoneyPlain(totals.AdSpend)}, ДРР: {DisplayFormat.PercentOrNone(totals.DrrPercent)}, результат: {DisplayFormat.MoneyOrNone(totals.Result)}",
            $"Проблемных товаров: {totals.ProblemCount} из {totals.ProductCount}"
        };

        if (analysis.RankedProblems.Count == 0)
        {
            lines.Add("Сигналов нет.");
            return Trim(string.Join('\n', lines));
        }

        lines.Add("");
        var top = analysis.RankedProblems.Take(settings.TopCount).ToList();
        for (var i = 0; i < top.Count; i++)
        {
            var product = top[i];
            var reasons = string.Join("; ", product.Signals.Select(s => s.Reason));
            lines.Add($"{i + 1}. {product.Sku} — {reasons}. Действие: {product.RecommendedActionText}");
        }

        var rest = analysis.RankedProblems.Skip(settings.TopCount).ToList();
        if (rest.Count > 0)
        {
            var urgent = rest.Count(p => p.Signals.Any(s => s.IsUrgent));
            lines.Add($"Оставшихся проблемных товаров: {rest.Count}, из них срочных: {urgent}");
        }

        return Trim(string.Join('\n', lines));
    }

    private static string Trim(string text) =>
        text.Length <= 1200 ? text : text[..1197] + "...";
}
