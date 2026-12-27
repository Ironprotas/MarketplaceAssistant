namespace MarketplaceAssistant;

public static class ActionCatalog
{
    public const string CheckDeliveryAndAds = "CHECK_DELIVERY_AND_ADS";
    public const string CheckCostsAndBids = "CHECK_COSTS_AND_BIDS";
    public const string CheckAttributionAndCard = "CHECK_ATTRIBUTION_AND_CARD";
    public const string CheckNextDelivery = "CHECK_NEXT_DELIVERY";
    public const string PlanRestock = "PLAN_RESTOCK";
    public const string CheckCampaigns = "CHECK_CAMPAIGNS";
    public const string CheckStockPriceVisibility = "CHECK_STOCK_PRICE_VISIBILITY";
    public const string CheckAvailability = "CHECK_AVAILABILITY";

    private static readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal)
    {
        [CheckDeliveryAndAds] = "Проверить дату поставки и активную рекламу",
        [CheckCostsAndBids] = "Сверить расходы и ставки",
        [CheckAttributionAndCard] = "Проверить атрибуцию и доступность карточки",
        [CheckNextDelivery] = "Уточнить ближайшую поставку",
        [PlanRestock] = "Запланировать пополнение",
        [CheckCampaigns] = "Проверить эффективность кампаний",
        [CheckStockPriceVisibility] = "Проверить наличие, цену и видимость карточки",
        [CheckAvailability] = "Проверить наличие товара"
    };

    private static readonly HashSet<string> AvailabilityActions = new(StringComparer.Ordinal)
    {
        CheckDeliveryAndAds,
        CheckNextDelivery,
        PlanRestock,
        CheckAvailability
    };

    public static string GetText(string code)
    {
        return Texts.TryGetValue(code, out var text)
            ? text
            : throw new InvalidOperationException($"Неизвестное действие: {code}");
    }

    public static bool IsKnown(string code) => Texts.ContainsKey(code);

    public static string DefaultFor(SignalKind kind) => kind switch
    {
        SignalKind.OutOfStock => CheckDeliveryAndAds,
        SignalKind.NegativeResult => CheckCostsAndBids,
        SignalKind.AdsWithoutRevenue => CheckAttributionAndCard,
        SignalKind.CriticalStock => CheckNextDelivery,
        SignalKind.LowStock => PlanRestock,
        SignalKind.HighDrr => CheckCampaigns,
        SignalKind.OrderDrop => CheckStockPriceVisibility,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static List<string> AllowedFor(ProductAnalysis product)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var signal in product.Signals)
        {
            allowed.Add(DefaultFor(signal.Kind));
        }

        if (product.Stock == 0)
        {
            allowed.UnionWith(AvailabilityActions);
            allowed.RemoveWhere(code => !AvailabilityActions.Contains(code));
        }

        return allowed.OrderBy(code => code, StringComparer.Ordinal).ToList();
    }
}
