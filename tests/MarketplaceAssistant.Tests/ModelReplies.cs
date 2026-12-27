namespace MarketplaceAssistant.Tests;

internal static class ModelReplies
{
    public const string StockReason = "Ограниченный запас при растущем спросе создаёт риск остановки продаж.";
    public const string AvailabilityReason = "Товара нет в наличии, сначала нужно проверить доступность.";
    public const string CardReason = "Реклама идёт без выручки, сначала стоит проверить карточку.";
    public const string CampaignReason = "Доля рекламы высокая, а результат остаётся положительным, поэтому сначала стоит проверить кампании.";
    public const string CostsReason = "Минус появился после рекламы, поэтому сначала стоит сверить расходы и ставки.";
    public const string RestockReason = "Запас снижается, имеет смысл запланировать пополнение.";

    public static string Five(
        string frmAction = "CHECK_AVAILABILITY",
        string vasAction = "CHECK_ATTRIBUTION_AND_CARD",
        string finAction = "CHECK_CAMPAIGNS",
        string mugAction = "CHECK_NEXT_DELIVERY",
        string twlAction = "PLAN_RESTOCK") =>
        $$"""
        {"items":[
          {"sku":"FRM-08","action":"{{frmAction}}","reason":"{{AvailabilityReason}}"},
          {"sku":"VAS-03","action":"{{vasAction}}","reason":"{{CardReason}}"},
          {"sku":"FIN-B2","action":"{{finAction}}","reason":"{{CampaignReason}}"},
          {"sku":"MUG-12","action":"{{mugAction}}","reason":"{{StockReason}}"},
          {"sku":"TWL-22","action":"{{twlAction}}","reason":"{{RestockReason}}"}
        ]}
        """;

    public static string One(string sku, string action, string reason) =>
        $$"""{"items":[{"sku":"{{sku}}","action":"{{action}}","reason":"{{reason}}"}]}""";
}
