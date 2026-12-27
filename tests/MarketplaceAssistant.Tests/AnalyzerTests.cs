using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class AnalyzerTests
{
    [Fact]
    public void Mug12_MatchesManualControlExample()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-04,MUG-12,10,3400,250,58,Кружка,150,510,300
            2026-10-05,MUG-12,12,4080,300,46,Кружка,150,612,360
            2026-10-06,MUG-12,18,6120,1450,28,Кружка,150,918,540
            """;

        var analysis = TestData.AnalyzeCsv(csv);
        var mug = analysis.Products.Single();

        Assert.Equal(23.7m, Math.Round(mug.DrrPercent!.Value, 1, MidpointRounding.AwayFromZero));
        Assert.Equal(2.1m, Math.Round(mug.StockDays!.Value, 1, MidpointRounding.AwayFromZero));
        Assert.Equal(512m, mug.Result);
        Assert.Equal(2, mug.Signals.Count);
        Assert.Contains(mug.Signals, s => s.Kind == SignalKind.CriticalStock);
        Assert.Contains(mug.Signals, s => s.Kind == SignalKind.HighDrr);
        Assert.Single(analysis.RankedProblems);

        var brief = BriefFormatter.Format(analysis);
        Assert.Contains("MUG-12", brief);
        Assert.Contains("23,7%", brief);
        Assert.Contains("2,1", brief);
        Assert.Contains("\u20BD", brief);
        Assert.DoesNotContain("?", brief);
    }

    [Fact]
    public void SameDrr_DifferentUnitCost_OnlySecondIsUnprofitable()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,AAA-01,10,10000,2000,80,Товар А,300,1000,500
            2026-10-05,BBB-02,10,10000,2000,80,Товар Б,700,1000,500
            2026-10-06,AAA-01,10,10000,2000,80,Товар А,300,1000,500
            2026-10-06,BBB-02,10,10000,2000,80,Товар Б,700,1000,500
            """;

        var analysis = TestData.AnalyzeCsv(csv);
        var first = analysis.Products.Single(p => p.Sku == "AAA-01");
        var second = analysis.Products.Single(p => p.Sku == "BBB-02");

        Assert.Equal(20m, first.DrrPercent);
        Assert.Equal(20m, second.DrrPercent);
        Assert.Equal(3500m, first.Result);
        Assert.Equal(-500m, second.Result);
        Assert.DoesNotContain(first.Signals, s => s.Kind == SignalKind.NegativeResult);
        Assert.Contains(second.Signals, s => s.Kind == SignalKind.NegativeResult);
        Assert.Contains("до рекламы", second.Signals.Single(s => s.Kind == SignalKind.NegativeResult).Reason);
    }

    [Fact]
    public void ExactThresholds_DoNotFireOnBoundaryWhereSpecified()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,DRR-15,10,10000,1500,100,ДРР,400,1000,500
            2026-10-05,STK-03,10,5000,100,30,Запас3,200,500,200
            2026-10-05,STK-07,10,5000,100,70,Запас7,200,500,200
            2026-10-06,DRR-15,10,10000,1500,100,ДРР,400,1000,500
            2026-10-06,STK-03,10,5000,100,30,Запас3,200,500,200
            2026-10-06,STK-07,10,5000,100,70,Запас7,200,500,200
            """;

        var analysis = TestData.AnalyzeCsv(csv);
        var drr = analysis.Products.Single(p => p.Sku == "DRR-15");
        var stock3 = analysis.Products.Single(p => p.Sku == "STK-03");
        var stock7 = analysis.Products.Single(p => p.Sku == "STK-07");

        Assert.Equal(15m, drr.DrrPercent);
        Assert.DoesNotContain(drr.Signals, s => s.Kind == SignalKind.HighDrr);
        Assert.Equal(3m, stock3.StockDays);
        Assert.Contains(stock3.Signals, s => s.Kind == SignalKind.LowStock);
        Assert.DoesNotContain(stock3.Signals, s => s.Kind == SignalKind.CriticalStock);
        Assert.Equal(7m, stock7.StockDays);
        Assert.DoesNotContain(stock7.Signals, s => s.Kind is SignalKind.LowStock or SignalKind.CriticalStock);
    }

    [Fact]
    public void OrderDrop_RequiresThirtyPercentAndYesterdayAtLeastFive()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,BIG-10,10,5000,100,80,Большой,200,500,200
            2026-10-05,SML-02,2,1000,50,80,Малый,200,100,50
            2026-10-06,BIG-10,7,3500,100,73,Большой,200,350,140
            2026-10-06,SML-02,1,500,50,79,Малый,200,50,25
            """;

        var analysis = TestData.AnalyzeCsv(csv);
        var big = analysis.Products.Single(p => p.Sku == "BIG-10");
        var small = analysis.Products.Single(p => p.Sku == "SML-02");

        Assert.Contains(big.Signals, s => s.Kind == SignalKind.OrderDrop);
        Assert.DoesNotContain(small.Signals, s => s.Kind == SignalKind.OrderDrop);
    }

    [Fact]
    public void ZeroRevenuePaidAdsAndZeroStock_NoDivisionByZero()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,ZER-00,4,2000,100,4,Ноль,200,200,80
            2026-10-06,ZER-00,0,0,300,0,Ноль,,,
            """;

        var analysis = TestData.AnalyzeCsv(csv);
        var product = analysis.Products.Single();

        Assert.Null(product.DrrPercent);
        Assert.Null(product.Result);
        Assert.False(product.MarginKnown);
        Assert.Equal(2, product.Signals.Count);
        Assert.Contains(product.Signals, s => s.Kind == SignalKind.OutOfStock);
        Assert.Contains(product.Signals, s => s.Kind == SignalKind.AdsWithoutRevenue);
        Assert.DoesNotContain(product.Signals, s => s.Kind is SignalKind.CriticalStock or SignalKind.LowStock);
        Assert.Single(analysis.RankedProblems);

        var brief = BriefFormatter.Format(analysis);
        Assert.DoesNotContain("деление", brief, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ZER-00", brief);
    }

    [Fact]
    public void MissingCostPrice_LeavesResultUnknown_OtherSignalsStillWork()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,CST-01,10,10000,2000,20,Товар,,1000,500
            2026-10-06,CST-01,10,10000,2000,20,Товар,,1000,500
            """;

        var analysis = TestData.AnalyzeCsv(csv);
        var product = analysis.Products.Single();

        Assert.Null(product.Result);
        Assert.False(product.MarginKnown);
        Assert.Contains(product.Signals, s => s.Kind == SignalKind.HighDrr);
        Assert.DoesNotContain(product.Signals, s => s.Kind == SignalKind.NegativeResult);
    }

    [Fact]
    public void NoSignals_WritesSingleStatusLine()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,OK-001,10,5000,200,100,Товар,200,500,200
            2026-10-06,OK-001,10,5000,200,90,Товар,200,500,200
            """;

        var analysis = TestData.AnalyzeCsv(csv);
        Assert.Empty(analysis.RankedProblems);
        var brief = BriefFormatter.Format(analysis);
        Assert.Contains("Сигналов нет", brief);
    }

    [Fact]
    public void TopFive_LimitsBrief_AndCountsRemainingProblems()
    {
        var rows = new List<string> { TestData.Header };
        for (var i = 1; i <= 6; i++)
        {
            var sku = $"URG-0{i}";
            rows.Add($"2026-10-05,{sku},5,1000,50,10,Товар,80,100,50");
            rows.Add($"2026-10-06,{sku},5,1000,50,0,Товар,80,100,50");
        }

        var analysis = TestData.AnalyzeCsv(string.Join('\n', rows));
        Assert.Equal(6, analysis.RankedProblems.Count);
        var brief = BriefFormatter.Format(analysis);
        Assert.Contains("1. URG-01", brief);
        Assert.Contains("5. URG-05", brief);
        Assert.DoesNotContain("6. URG-06", brief);
        Assert.Contains("Оставшихся проблемных товаров: 1, из них срочных: 1", brief);
    }

    [Fact]
    public void ZeroStock_AllowsOnlyAvailabilityActions()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,OUT-01,8,4000,900,8,Товар,200,400,160
            2026-10-06,OUT-01,2,1000,800,0,Товар,200,100,40
            """;

        var product = TestData.AnalyzeCsv(csv).Products.Single();
        Assert.Equal(0, product.Stock);
        Assert.All(product.AllowedActionCodes, code =>
            Assert.Contains(code, new[]
            {
                ActionCatalog.CheckDeliveryAndAds,
                ActionCatalog.CheckNextDelivery,
                ActionCatalog.PlanRestock,
                ActionCatalog.CheckAvailability
            }));
        Assert.DoesNotContain(ActionCatalog.CheckCampaigns, product.AllowedActionCodes);
    }

    [Fact]
    public void DemoCsv_HasSevenProblems_AndMugInTopFive()
    {
        var analysis = Analyzer.Analyze(SalesCsvReader.Read(Path.Combine(TestData.FindRepoRoot(), "data", "sales.csv")));
        Assert.Equal(12, analysis.Totals.ProductCount);
        Assert.Equal(7, analysis.Totals.ProblemCount);
        Assert.Contains(analysis.RankedProblems.Take(5), p => p.Sku == "MUG-12");
        Assert.Contains(analysis.RankedProblems, p => p.Sku == "FRM-08" && p.Stock == 0);
        Assert.Contains(analysis.RankedProblems, p => p.Sku == "CND-09" && p.Signals.Any(s => s.Kind == SignalKind.OrderDrop));

        var first = analysis.Products.Single(p => p.Sku == "FIN-A1");
        var second = analysis.Products.Single(p => p.Sku == "FIN-B2");
        Assert.Equal(first.DrrPercent, second.DrrPercent);
        Assert.True(first.Result > 0);
        Assert.True(second.Result < 0);
        Assert.Equal(5, analysis.Products.Count(p => p.Signals.Count == 0));
    }

    [Fact]
    public void DisplayFormat_UsesRubleAndUnicodeMinus()
    {
        Assert.Equal("+512 \u20BD", DisplayFormat.Money(512));
        Assert.Equal("\u2212300 \u20BD", DisplayFormat.Money(-300));
        Assert.DoesNotContain("?", DisplayFormat.MoneyPlain(39620));
    }
}
