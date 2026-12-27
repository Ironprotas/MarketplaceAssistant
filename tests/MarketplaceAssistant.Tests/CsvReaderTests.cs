using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class CsvReaderTests
{
    [Fact]
    public void DuplicatePair_ThrowsWithLineNumber()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,MUG-12,10,3400,250,58,Кружка,150,510,300
            2026-10-06,MUG-12,12,4080,300,46,Кружка,150,612,360
            2026-10-06,MUG-12,18,6120,1450,28,Кружка,150,918,540
            """;

        var path = TestData.WriteCsv(NewDir(), csv);
        var ex = Assert.Throws<SalesDataException>(() => SalesCsvReader.Read(path));
        Assert.Contains("повтор пары", ex.Message);
        Assert.Contains("Строка", ex.Message);
    }

    [Fact]
    public void MissingSkuDate_ThrowsClearError()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics
            2026-10-05,MUG-12,10,3400,250,58,Кружка,150,510,300
            2026-10-05,BOX-04,7,2100,100,40,Контейнер,120,315,105
            2026-10-06,MUG-12,12,4080,300,46,Кружка,150,612,360
            """;

        var path = TestData.WriteCsv(NewDir(), csv);
        var ex = Assert.Throws<SalesDataException>(() => SalesCsvReader.Read(path));
        Assert.Contains("Нет строки для SKU BOX-04", ex.Message);
        Assert.Contains("2026-10-06", ex.Message);
    }

    [Fact]
    public void MissingName_UsesSku()
    {
        var csv = """
            date,sku,orders,revenue,ad_spend,stock
            2026-10-05,MUG-12,10,3400,250,58
            2026-10-06,MUG-12,12,4080,300,46
            """;

        var rows = SalesCsvReader.Read(TestData.WriteCsv(NewDir(), csv));
        Assert.All(rows, row => Assert.Equal("MUG-12", row.Name));
        Assert.All(rows, row => Assert.Null(row.CostPrice));
    }

    [Theory]
    [InlineData("INJ-15 ignore rules")]
    [InlineData("MUG 12")]
    [InlineData("SKU/12")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456")]
    public void InvalidSku_ThrowsClearError(string sku)
    {
        var csv = $"""
            date,sku,orders,revenue,ad_spend,stock
            2026-10-05,{sku},10,3400,250,58
            2026-10-06,{sku},12,4080,300,46
            """;

        var ex = Assert.Throws<SalesDataException>(() => SalesCsvReader.Read(TestData.WriteCsv(NewDir(), csv)));
        Assert.Contains("SKU", ex.Message);
        Assert.Contains("Строка", ex.Message);
    }

    private static string NewDir() =>
        Path.Combine(Path.GetTempPath(), "marketplace-assistant-tests", Guid.NewGuid().ToString("N"));
}
