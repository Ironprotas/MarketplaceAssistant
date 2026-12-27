using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MarketplaceAssistant;

public sealed class DemoSnapshot
{
    public string Model { get; set; } = "";
    public string GeneratedAt { get; set; } = "";
    public string CsvSha256 { get; set; } = "";
    public string PromptVersion { get; set; } = "";
    public DemoSnapshotResponse Response { get; set; } = new();
}

public sealed class DemoSnapshotResponse
{
    public List<DemoSnapshotItem> Items { get; set; } = [];
}

public sealed class DemoSnapshotItem
{
    public string Sku { get; set; } = "";
    public string Action { get; set; } = "";
    public string Reason { get; set; } = "";
}

public static class DemoSnapshotStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string HashBytes(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string HashFile(string path) => HashBytes(File.ReadAllBytes(path));

    public static string ComputePromptVersion(string promptsDirectory)
    {
        var system = File.ReadAllBytes(Path.Combine(promptsDirectory, "system.txt"));
        var user = File.ReadAllBytes(Path.Combine(promptsDirectory, "user.txt"));
        var combined = new byte[system.Length + 1 + user.Length];
        Buffer.BlockCopy(system, 0, combined, 0, system.Length);
        combined[system.Length] = 0;
        Buffer.BlockCopy(user, 0, combined, system.Length + 1, user.Length);
        return HashBytes(combined);
    }

    public static DemoSnapshot? TryRead(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<DemoSnapshot>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static void Write(string path, DemoSnapshot snapshot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(snapshot, JsonOptions), new UTF8Encoding(false));
    }

    public static bool Matches(DemoSnapshot snapshot, string csvSha256, string promptVersion) =>
        !string.IsNullOrWhiteSpace(snapshot.Model) &&
        string.Equals(snapshot.CsvSha256, csvSha256, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(snapshot.PromptVersion, promptVersion, StringComparison.OrdinalIgnoreCase) &&
        snapshot.Response.Items.Count > 0;

    public static bool TryApply(AnalysisResult analysis, DemoSnapshot snapshot, int topCount)
    {
        var top = analysis.RankedProblems.Take(topCount).Where(LlmAdvisor.NeedsModelChoice).ToList();
        var expected = top.Select(product => product.Sku).ToHashSet(StringComparer.Ordinal);
        if (expected.Count == 0)
        {
            return false;
        }
        var items = snapshot.Response.Items;
        if (items.Count != expected.Count)
        {
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Sku) ||
                string.IsNullOrWhiteSpace(item.Action) ||
                !seen.Add(item.Sku) ||
                !expected.Contains(item.Sku))
            {
                return false;
            }

            var product = top.Single(candidate => candidate.Sku == item.Sku);
            if (!ActionCatalog.IsKnown(item.Action) ||
                !product.AllowedActionCodes.Contains(item.Action, StringComparer.Ordinal) ||
                !RecommendationReasonRules.TryNormalize(item.Reason, out _))
            {
                return false;
            }
        }

        foreach (var item in items)
        {
            var product = top.Single(candidate => candidate.Sku == item.Sku);
            RecommendationReasonRules.TryNormalize(item.Reason, out var reason);
            product.RecommendedActionCode = item.Action;
            product.RecommendedActionText = ActionCatalog.GetText(item.Action);
            product.RecommendationReason = reason;
            product.Source = RecommendationSource.DemoSnapshot;
        }

        return true;
    }
}
