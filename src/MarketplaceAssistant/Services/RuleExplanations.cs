namespace MarketplaceAssistant;

public static class RuleExplanations
{
    public static string For(string actionCode) => actionCode switch
    {
        ActionCatalog.CheckDeliveryAndAds => "Товара нет в наличии, поэтому сначала нужно проверить поставку и активную рекламу.",
        ActionCatalog.CheckCostsAndBids => "Результат отрицательный, поэтому сначала нужно сверить расходы.",
        ActionCatalog.CheckAttributionAndCard => "Реклама идёт без выручки, поэтому сначала нужно проверить карточку.",
        ActionCatalog.CheckNextDelivery => "Запас критический, поэтому сначала нужно уточнить ближайшую поставку.",
        ActionCatalog.PlanRestock => "Запас низкий, поэтому нужно запланировать пополнение.",
        ActionCatalog.CheckCampaigns => "Доля рекламы высокая, поэтому сначала нужно проверить кампании.",
        ActionCatalog.CheckStockPriceVisibility => "Заказы снизились, поэтому нужно проверить наличие, цену и видимость карточки.",
        ActionCatalog.CheckAvailability => "Сначала нужно проверить наличие товара.",
        _ => "Действие выбрано по бизнес-правилу для текущего сигнала."
    };
}
