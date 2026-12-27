namespace MarketplaceAssistant;

public static class ActionConstraints
{
    public static void Apply(ProductAnalysis product)
    {
        if (product.AllowedActionCodes.Count == 0)
        {
            return;
        }

        var allowed = product.AllowedActionCodes.ToHashSet(StringComparer.Ordinal);
        var salesDeclined = product.OrderChangePercent is < 0;
        var lossBeforeAds = product.ResultBeforeAds is < 0;
        var criticalStock = product.Signals.Any(signal => signal.Kind == SignalKind.CriticalStock);
        var highDrr = product.Signals.Any(signal => signal.Kind == SignalKind.HighDrr);

        if (product.Stock == 0 && salesDeclined)
        {
            allowed.Remove(ActionCatalog.PlanRestock);
        }

        if (criticalStock && highDrr)
        {
            allowed.Remove(ActionCatalog.CheckCampaigns);
        }

        if (criticalStock && lossBeforeAds)
        {
            allowed.Remove(ActionCatalog.CheckNextDelivery);
            allowed.Remove(ActionCatalog.PlanRestock);
        }

        if (lossBeforeAds)
        {
            allowed.Remove(ActionCatalog.CheckCampaigns);
        }

        if (allowed.Count == 0)
        {
            return;
        }

        product.AllowedActionCodes = allowed.OrderBy(code => code, StringComparer.Ordinal).ToList();
        if (!product.AllowedActionCodes.Contains(product.DefaultActionCode, StringComparer.Ordinal))
        {
            product.DefaultActionCode = product.AllowedActionCodes[0];
        }
    }
}
