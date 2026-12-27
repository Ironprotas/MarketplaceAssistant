using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class AnalyzerBoundaryTests
{
    [Fact]
    public void DrrJustAboveFifteenPercent_FiresHighDrr()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,DRR-16,10,10000,1510,100,ДРР,400,1000,500
            2026-10-06,DRR-16,10,10000,1510,100,ДРР,400,1000,500
            """;

        var product = TestData.AnalyzeCsv(csv).Products.Single();
        Assert.Equal(15.1m, product.DrrPercent);
        Assert.Contains(product.Signals, signal => signal.Kind == SignalKind.HighDrr);
    }

    [Fact]
    public void StockDaysJustBelowThree_FiresCriticalStock()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,STK-29,10,5000,100,40,Запас,200,500,200
            2026-10-06,STK-29,10,5000,100,29,Запас,200,500,200
            """;

        var product = TestData.AnalyzeCsv(csv).Products.Single();
        Assert.Equal(2.9m, product.StockDays);
        Assert.Contains(product.Signals, signal => signal.Kind == SignalKind.CriticalStock);
        Assert.DoesNotContain(product.Signals, signal => signal.Kind == SignalKind.LowStock);
    }

    [Fact]
    public void StockDaysJustBelowSeven_FiresLowStock()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,STK-69,10,5000,100,80,Запас,200,500,200
            2026-10-06,STK-69,10,5000,100,69,Запас,200,500,200
            """;

        var product = TestData.AnalyzeCsv(csv).Products.Single();
        Assert.Equal(6.9m, product.StockDays);
        Assert.Contains(product.Signals, signal => signal.Kind == SignalKind.LowStock);
        Assert.DoesNotContain(product.Signals, signal => signal.Kind == SignalKind.CriticalStock);
    }

    [Fact]
    public void OrderDropJustBelowThirtyPercent_DoesNotFire()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,DRP-29,100,5000,100,200,Товар,20,100,50
            2026-10-06,DRP-29,71,3550,100,180,Товар,20,100,50
            """;

        var product = TestData.AnalyzeCsv(csv).Products.Single();
        Assert.Equal(-29m, product.OrderChangePercent);
        Assert.DoesNotContain(product.Signals, signal => signal.Kind == SignalKind.OrderDrop);
    }

    [Fact]
    public void OrderDrop_FiresWhenYesterdayHasExactlyFiveOrders()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,DRP-05,5,2500,50,80,Товар,200,250,100
            2026-10-06,DRP-05,3,1500,50,77,Товар,200,150,60
            """;

        var product = TestData.AnalyzeCsv(csv).Products.Single();
        Assert.Equal(5, product.PreviousOrders);
        Assert.Equal(-40m, product.OrderChangePercent);
        Assert.Contains(product.Signals, signal => signal.Kind == SignalKind.OrderDrop);
    }

    [Fact]
    public void ZeroStockAndSalesDecline_RemovesPlanRestock()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,OUT-DR,10,4000,200,8,Товар,150,400,160
            2026-10-06,OUT-DR,4,1600,200,0,Товар,150,160,64
            """;

        var product = TestData.AnalyzeCsv(csv).Products.Single();
        Assert.Equal(0, product.Stock);
        Assert.True(product.OrderChangePercent < 0);
        Assert.Contains(product.Signals, signal => signal.Kind == SignalKind.OutOfStock);
        Assert.DoesNotContain(ActionCatalog.PlanRestock, product.AllowedActionCodes);
        Assert.Contains(ActionCatalog.CheckAvailability, product.AllowedActionCodes);
    }

    [Fact]
    public void LossBeforeAdsAndHighDrr_RemovesCampaignCheck()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,LOS-DR,10,2000,500,80,Товар,400,300,100
            2026-10-06,LOS-DR,10,2000,500,80,Товар,400,300,100
            """;

        var product = TestData.AnalyzeCsv(csv).Products.Single();
        Assert.True(product.ResultBeforeAds < 0);
        Assert.Contains(product.Signals, signal => signal.Kind == SignalKind.NegativeResult);
        Assert.Contains(product.Signals, signal => signal.Kind == SignalKind.HighDrr);
        Assert.Contains("до рекламы", product.Signals.Single(signal => signal.Kind == SignalKind.NegativeResult).Reason);
        Assert.DoesNotContain(ActionCatalog.CheckCampaigns, product.AllowedActionCodes);
        Assert.Contains(ActionCatalog.CheckCostsAndBids, product.AllowedActionCodes);
    }

    [Fact]
    public void OneProductWithoutCosts_MakesStoreResultUnknown()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,OK-001,10,5000,200,100,Товар,200,500,200
            2026-10-05,CST-01,10,10000,2000,80,Товар,,1000,500
            2026-10-06,OK-001,10,5000,200,90,Товар,200,500,200
            2026-10-06,CST-01,10,10000,2000,80,Товар,,1000,500
            """;

        var analysis = TestData.AnalyzeCsv(csv);
        Assert.False(analysis.Totals.ResultKnown);
        Assert.Null(analysis.Totals.Result);
        Assert.Contains("нет оценки", BriefFormatter.Format(analysis));
        Assert.NotNull(analysis.Products.Single(product => product.Sku == "OK-001").Result);
        Assert.Null(analysis.Products.Single(product => product.Sku == "CST-01").Result);
    }

    [Fact]
    public void DemoCsv_MatchesKnownStoreTotals()
    {
        var analysis = Analyzer.Analyze(SalesCsvReader.Read(Path.Combine(TestData.FindRepoRoot(), "data", "sales.csv")));
        Assert.Equal(52820m, analysis.Totals.Revenue);
        Assert.Equal(97, analysis.Totals.Orders);
        Assert.Equal(7600m, analysis.Totals.AdSpend);
        Assert.Equal(11542m, analysis.Totals.Result);
        Assert.True(analysis.Totals.ResultKnown);
        Assert.Equal(
            ["FRM-08", "VAS-03", "FIN-B2", "MUG-12", "TWL-22", "FIN-A1", "CND-09"],
            analysis.RankedProblems.Select(product => product.Sku).ToArray());
    }
}
