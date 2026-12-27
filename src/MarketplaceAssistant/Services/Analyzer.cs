namespace MarketplaceAssistant;

public static class Analyzer
{
    public static AnalysisResult Analyze(IReadOnlyList<SalesRow> rows, AnalysisSettings? settings = null)
    {
        settings ??= AnalysisSettings.Default;
        var reportDate = rows.Max(r => r.Date);
        var previousDate = reportDate.AddDays(-1);
        var dates = rows.Select(r => r.Date).Distinct().OrderBy(d => d).ToList();

        var products = rows
            .Select(r => r.Sku)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(sku => sku, StringComparer.Ordinal)
            .Select(sku => AnalyzeProduct(sku, rows, dates, reportDate, previousDate, settings))
            .ToList();

        var ranked = products
            .Where(p => p.Signals.Count > 0)
            .OrderBy(p => p.Signals.Any(s => s.IsUrgent) ? 0 : 1)
            .ThenBy(p => p.Signals.Min(s => (int)s.Kind))
            .ThenByDescending(p => p.Signals.Count)
            .ThenBy(p => p.Sku, StringComparer.Ordinal)
            .ToList();

        var rankedAll = ranked
            .Concat(products.Where(p => p.Signals.Count == 0).OrderBy(p => p.Sku, StringComparer.Ordinal))
            .ToList();

        var todayRows = rows.Where(r => r.Date == reportDate).ToList();
        var previousRows = rows.Where(r => r.Date == previousDate).ToList();
        var revenue = todayRows.Sum(r => r.Revenue);
        var previousRevenue = previousRows.Sum(r => r.Revenue);
        var adSpend = todayRows.Sum(r => r.AdSpend);
        var orders = todayRows.Sum(r => r.Orders);
        var previousOrders = previousRows.Sum(r => r.Orders);
        var resultKnown = products.All(p => p.MarginKnown);

        return new AnalysisResult
        {
            Totals = new StoreTotals
            {
                ReportDate = reportDate,
                PreviousDate = previousDate,
                Revenue = revenue,
                PreviousRevenue = previousRevenue,
                RevenueChangePercent = previousRevenue == 0 ? null : (revenue - previousRevenue) * 100m / previousRevenue,
                Orders = orders,
                PreviousOrders = previousOrders,
                OrderChangePercent = previousOrders == 0 ? null : (orders - previousOrders) * 100m / previousOrders,
                AdSpend = adSpend,
                DrrPercent = revenue == 0 ? null : adSpend * 100m / revenue,
                Result = resultKnown ? products.Sum(p => p.Result ?? 0) : null,
                ResultKnown = resultKnown,
                ProductCount = products.Count,
                ProblemCount = ranked.Count
            },
            Products = products,
            RankedProblems = ranked,
            RankedAll = rankedAll
        };
    }

    private static ProductAnalysis AnalyzeProduct(
        string sku,
        IReadOnlyList<SalesRow> rows,
        IReadOnlyList<DateOnly> dates,
        DateOnly reportDate,
        DateOnly previousDate,
        AnalysisSettings settings)
    {
        var history = dates
            .Select(date => rows.Single(r => r.Sku == sku && r.Date == date))
            .ToList();
        var today = history.Single(r => r.Date == reportDate);
        var yesterday = history.Single(r => r.Date == previousDate);
        var averageOrders = history.Average(r => (decimal)r.Orders);
        decimal? stockDays = averageOrders == 0 ? null : today.Stock / averageOrders;
        decimal? drr = today.Revenue == 0 ? null : today.AdSpend * 100m / today.Revenue;
        var marginKnown = today.CostPrice is not null && today.Commission is not null && today.Logistics is not null;
        decimal? resultBeforeAds = marginKnown
            ? today.Revenue - today.Orders * today.CostPrice - today.Commission - today.Logistics
            : null;
        decimal? result = marginKnown ? resultBeforeAds - today.AdSpend : null;
        decimal? orderChange = yesterday.Orders == 0
            ? null
            : (today.Orders - yesterday.Orders) * 100m / yesterday.Orders;

        var product = new ProductAnalysis
        {
            Sku = sku,
            Name = today.Name,
            Orders = today.Orders,
            PreviousOrders = yesterday.Orders,
            Revenue = today.Revenue,
            AdSpend = today.AdSpend,
            Stock = today.Stock,
            AverageOrders = averageOrders,
            StockDays = stockDays,
            DrrPercent = drr,
            CostPrice = today.CostPrice,
            Commission = today.Commission,
            Logistics = today.Logistics,
            Result = result,
            ResultBeforeAds = resultBeforeAds,
            OrderChangePercent = orderChange,
            MarginKnown = marginKnown,
            History = history.Select(row => new ProductDayHistory
            {
                Date = row.Date,
                Orders = row.Orders,
                Revenue = row.Revenue,
                AdSpend = row.AdSpend,
                Stock = row.Stock
            }).ToList()
        };

        AddSignals(product, yesterday, settings);
        if (product.Signals.Count > 0)
        {
            product.DefaultActionCode = ActionCatalog.DefaultFor(product.Signals.MinBy(s => (int)s.Kind)!.Kind);
            product.AllowedActionCodes = ActionCatalog.AllowedFor(product);
            ActionConstraints.Apply(product);
            product.RecommendedActionCode = product.DefaultActionCode;
            product.RecommendedActionText = ActionCatalog.GetText(product.DefaultActionCode);
        }

        return product;
    }

    private static void AddSignals(ProductAnalysis product, SalesRow yesterday, AnalysisSettings settings)
    {
        if (product.Stock == 0)
        {
            product.Signals.Add(Urgent(SignalKind.OutOfStock, "OUT_OF_STOCK", "нет в наличии: остаток 0"));
        }

        if (product.Result is < 0)
        {
            var detail = product.ResultBeforeAds is >= 0
                ? "результат до рекламы был неотрицательным, после рекламы стал отрицательным"
                : "минус был уже до рекламы, проверьте цену и расходы";
            product.Signals.Add(Urgent(
                SignalKind.NegativeResult,
                "NEGATIVE_RESULT",
                $"отрицательный результат: {DisplayFormat.Money(product.Result.Value)} после учтённых расходов; {detail}"));
        }

        if (product.Revenue == 0 && product.AdSpend > 0)
        {
            product.Signals.Add(Urgent(
                SignalKind.AdsWithoutRevenue,
                "ADS_WITHOUT_REVENUE",
                $"реклама без выручки: расходы {DisplayFormat.MoneyPlain(product.AdSpend)} при выручке 0"));
        }

        if (product.Stock > 0 && product.StockDays is > 0 and var days)
        {
            if (days < settings.CriticalStockDays)
            {
                product.Signals.Add(Urgent(
                    SignalKind.CriticalStock,
                    "CRITICAL_STOCK",
                    $"критический запас: {DisplayFormat.OneDecimal(days)} дня (остаток {product.Stock}, средние заказы {DisplayFormat.OneDecimal(product.AverageOrders)})"));
            }
            else if (days >= settings.CriticalStockDays && days < settings.LowStockDays)
            {
                product.Signals.Add(Check(
                    SignalKind.LowStock,
                    "LOW_STOCK",
                    $"низкий запас: {DisplayFormat.OneDecimal(days)} дня"));
            }
        }

        if (product.DrrPercent is > 0 && product.DrrPercent > settings.HighDrrPercent)
        {
            product.Signals.Add(Check(
                SignalKind.HighDrr,
                "HIGH_DRR",
                $"высокая ДРР: {DisplayFormat.OneDecimal(product.DrrPercent.Value)}% (реклама {DisplayFormat.MoneyPlain(product.AdSpend)}, выручка {DisplayFormat.MoneyPlain(product.Revenue)})"));
        }

        if (yesterday.Orders >= settings.MinPreviousOrdersForDrop && product.OrderChangePercent is not null)
        {
            var drop = -product.OrderChangePercent.Value;
            if (drop >= settings.OrderDropPercent)
            {
                product.Signals.Add(Check(
                    SignalKind.OrderDrop,
                    "ORDER_DROP",
                    $"падение заказов: {yesterday.Orders} \u2192 {product.Orders} ({DisplayFormat.Minus}{DisplayFormat.OneDecimal(drop)}%)"));
            }
        }
    }

    private static Signal Urgent(SignalKind kind, string code, string reason) => new()
    {
        Kind = kind,
        IsUrgent = true,
        Code = code,
        Reason = reason
    };

    private static Signal Check(SignalKind kind, string code, string reason) => new()
    {
        Kind = kind,
        IsUrgent = false,
        Code = code,
        Reason = reason
    };
}
