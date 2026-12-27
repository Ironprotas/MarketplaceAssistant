namespace MarketplaceAssistant;

public static class PathResolver
{
    public static string FindDataFile(string contentRoot)
    {
        foreach (var candidate in Candidates(contentRoot, Path.Combine("data", "sales.csv")))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("Не найден data/sales.csv");
    }

    public static string DemoSnapshotPath(string contentRoot) =>
        Path.Combine(Path.GetDirectoryName(FindDataFile(contentRoot))!, "demo-ai-response.json");

    public static string FindPromptsDirectory(string contentRoot)
    {
        foreach (var candidate in Candidates(contentRoot, "prompts"))
        {
            if (File.Exists(Path.Combine(candidate, "system.txt")) &&
                File.Exists(Path.Combine(candidate, "user.txt")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Не найден каталог prompts.");
    }

    public static string ReportsDirectory(string contentRoot)
    {
        foreach (var candidate in Candidates(contentRoot, "reports"))
        {
            var parent = Directory.GetParent(candidate)?.FullName;
            if (parent is not null && (Directory.Exists(Path.Combine(parent, "data")) || Directory.Exists(Path.Combine(parent, "prompts"))))
            {
                return candidate;
            }
        }

        return Path.Combine(contentRoot, "reports");
    }

    private static IEnumerable<string> Candidates(string contentRoot, string relative)
    {
        yield return Path.GetFullPath(Path.Combine(contentRoot, relative));
        var current = new DirectoryInfo(contentRoot);
        while (current is not null)
        {
            yield return Path.GetFullPath(Path.Combine(current.FullName, relative));
            current = current.Parent;
        }
    }
}
