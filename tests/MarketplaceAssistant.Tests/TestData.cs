using System.Text;
using MarketplaceAssistant;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MarketplaceAssistant.Tests;

internal static class TestData
{
    public const string Header = "date,sku,orders,revenue,ad_spend,stock,name,cost_price,commission,logistics";

    public static string WriteCsv(string directory, string content)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "sales.csv");
        File.WriteAllText(path, content.Replace("\r\n", "\n"), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    public static AnalysisResult AnalyzeCsv(string csv)
    {
        var dir = Path.Combine(Path.GetTempPath(), "marketplace-assistant-tests", Guid.NewGuid().ToString("N"));
        var path = WriteCsv(dir, csv);
        return Analyzer.Analyze(SalesCsvReader.Read(path));
    }

    public static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "data", "sales.csv")) &&
                File.Exists(Path.Combine(current.FullName, "prompts", "system.txt")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Не найден корень репозитория с data/sales.csv.");
    }

    public static void CopyPrompts(string targetRoot)
    {
        var source = Path.Combine(FindRepoRoot(), "prompts");
        var dest = Path.Combine(targetRoot, "prompts");
        Directory.CreateDirectory(dest);
        File.Copy(Path.Combine(source, "system.txt"), Path.Combine(dest, "system.txt"), overwrite: true);
        File.Copy(Path.Combine(source, "user.txt"), Path.Combine(dest, "user.txt"), overwrite: true);
    }

    public static string PrepareWorkDir(string? csv = null)
    {
        var work = Path.Combine(Path.GetTempPath(), "marketplace-assistant-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(work, "data"));
        Directory.CreateDirectory(Path.Combine(work, "reports"));
        CopyPrompts(work);
        var sample = csv ?? File.ReadAllText(Path.Combine(FindRepoRoot(), "data", "sales.csv"));
        File.WriteAllText(Path.Combine(work, "data", "sales.csv"), sample.Replace("\r\n", "\n"), new UTF8Encoding(false));
        return work;
    }

    public static BriefService CreateService(
        string contentRoot,
        FakeHttpMessageHandler handler,
        bool withLlm = false,
        bool telegram = false,
        int timeoutSeconds = 15,
        string? baseUrl = null,
        string? reasoningEffort = null,
        int maxRetries = 1,
        int retryDelaySeconds = 0,
        string? model = null)
    {
        var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var env = new TestHostEnvironment { ContentRootPath = contentRoot };
        var telegramOptions = Options.Create(new TelegramOptions
        {
            BotToken = telegram ? "token" : "",
            ChatId = telegram ? "123" : "",
            TimeoutSeconds = 15
        });
        var llmOptions = Options.Create(new LlmOptions
        {
            BaseUrl = withLlm ? baseUrl ?? "https://llm.example/v1" : "",
            Model = withLlm ? model ?? "test-model" : model ?? "",
            ApiKey = withLlm ? "test-key" : "",
            ReasoningEffort = reasoningEffort ?? "",
            TimeoutSeconds = timeoutSeconds,
            MaxRetries = maxRetries,
            RetryDelaySeconds = retryDelaySeconds
        });

        return new BriefService(http, env, telegramOptions, llmOptions, new RuntimeSecrets(), NullLogger<BriefService>.Instance);
    }
}
