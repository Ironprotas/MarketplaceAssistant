namespace MarketplaceAssistant;

public sealed class BriefSession
{
    public BriefRun? Current { get; set; }
    public string? Error { get; set; }
    public string? SelectedFileName { get; set; }
    public bool Busy { get; set; }

    public void Reset()
    {
        Current = null;
        Error = null;
        SelectedFileName = null;
    }
}
