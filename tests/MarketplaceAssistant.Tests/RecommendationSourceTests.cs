using System.Text;
using System.Text.Json;
using MarketplaceAssistant;

namespace MarketplaceAssistant.Tests;

public class RecommendationSourceTests
{
    [Fact]
    public async Task LiveLlm_MarksOnlyTopFive_AndLeavesOtherProblemsOnRules()
    {
        var work = TestData.PrepareWorkDir();
        var handler = ModelHandler(ModelReplies.Five());
        var service = TestData.CreateService(work, handler, withLlm: true);
        var run = await service.AnalyzeDemoAsync();

        Assert.Equal("llm", run.Recommendations.Source);
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "FRM-08"));
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "VAS-03"));
        Assert.Equal(RecommendationSource.LiveLlm, SourceOf(run, "FIN-B2"));
        Assert.Equal(RecommendationSource.Rules, SourceOf(run, "MUG-12"));
        Assert.Equal(RecommendationSource.Rules, SourceOf(run, "TWL-22"));
        Assert.Equal(RecommendationSource.Rules, SourceOf(run, "FIN-A1"));
        Assert.Equal(RecommendationSource.Rules, SourceOf(run, "CND-09"));
        Assert.Equal("CHECK_CAMPAIGNS", run.Analysis.Products.Single(p => p.Sku == "FIN-A1").RecommendedActionCode);
        Assert.Equal("CHECK_STOCK_PRICE_VISIBILITY", run.Analysis.Products.Single(p => p.Sku == "CND-09").RecommendedActionCode);
    }

    [Fact]
    public async Task MissingSnapshot_UsesRulesForEveryProblemSku()
    {
        var work = TestData.PrepareWorkDir();
        var service = TestData.CreateService(work, new FakeHttpMessageHandler { ThrowIfCalled = true });
        var run = await service.AnalyzePreparedDemoAsync();

        Assert.Equal("rules", run.Recommendations.Source);
        Assert.All(ProblemProducts(run), product => Assert.Equal(RecommendationSource.Rules, product.Source));
        Assert.DoesNotContain(run.Analysis.Products, product => product.Source == RecommendationSource.DemoSnapshot);
    }

    [Fact]
    public async Task MatchingSnapshot_AppliesDemoSourceOnlyToSavedTopFive()
    {
        var work = TestData.PrepareWorkDir();
        WriteSnapshot(work, csvHash: HashDemoCsv(work), promptVersion: PromptVersion(work), actionForMug: "CHECK_CAMPAIGNS");
        var service = TestData.CreateService(work, new FakeHttpMessageHandler { ThrowIfCalled = true });
        var run = await service.AnalyzePreparedDemoAsync();

        Assert.Equal("demo", run.Recommendations.Source);
        Assert.Equal("test-saved-model", run.Recommendations.Model);
        Assert.Equal(RecommendationSource.DemoSnapshot, SourceOf(run, "FRM-08"));
        Assert.Equal(RecommendationSource.DemoSnapshot, SourceOf(run, "VAS-03"));
        Assert.Equal(RecommendationSource.Rules, SourceOf(run, "MUG-12"));
        Assert.Equal("CHECK_NEXT_DELIVERY", run.Analysis.Products.Single(p => p.Sku == "MUG-12").RecommendedActionCode);
        Assert.Equal(RecommendationSource.Rules, SourceOf(run, "FIN-A1"));
        Assert.Equal(RecommendationSource.Rules, SourceOf(run, "CND-09"));
        Assert.Equal("CHECK_CAMPAIGNS", run.Analysis.Products.Single(p => p.Sku == "FIN-A1").RecommendedActionCode);
    }

    [Fact]
    public async Task SnapshotWithWrongCsvHash_UsesRules()
    {
        var work = TestData.PrepareWorkDir();
        WriteSnapshot(work, csvHash: "00", promptVersion: PromptVersion(work), actionForMug: "CHECK_CAMPAIGNS");
        var service = TestData.CreateService(work, new FakeHttpMessageHandler { ThrowIfCalled = true });
        var run = await service.AnalyzePreparedDemoAsync();

        Assert.Equal("rules", run.Recommendations.Source);
        Assert.All(ProblemProducts(run), product => Assert.Equal(RecommendationSource.Rules, product.Source));
        Assert.Equal("CHECK_NEXT_DELIVERY", run.Analysis.Products.Single(p => p.Sku == "MUG-12").RecommendedActionCode);
    }

    [Fact]
    public async Task SnapshotWithWrongPromptVersion_UsesRules()
    {
        var work = TestData.PrepareWorkDir();
        WriteSnapshot(work, csvHash: HashDemoCsv(work), promptVersion: "stale", actionForMug: "CHECK_CAMPAIGNS");
        var service = TestData.CreateService(work, new FakeHttpMessageHandler { ThrowIfCalled = true });
        var run = await service.AnalyzePreparedDemoAsync();

        Assert.Equal("rules", run.Recommendations.Source);
        Assert.All(ProblemProducts(run), product => Assert.Equal(RecommendationSource.Rules, product.Source));
    }

    [Fact]
    public async Task UserCsv_DoesNotUseDemoSnapshot()
    {
        var work = TestData.PrepareWorkDir();
        WriteSnapshot(work, csvHash: HashDemoCsv(work), promptVersion: PromptVersion(work), actionForMug: "CHECK_CAMPAIGNS");
        var service = TestData.CreateService(work, new FakeHttpMessageHandler { ThrowIfCalled = true });
        await using var stream = File.OpenRead(Path.Combine(work, "data", "sales.csv"));
        var run = await service.AnalyzeUploadAsync(stream);

        Assert.Equal("rules", run.Recommendations.Source);
        Assert.All(ProblemProducts(run), product => Assert.Equal(RecommendationSource.Rules, product.Source));
        Assert.DoesNotContain(run.Analysis.Products, product => product.Source == RecommendationSource.DemoSnapshot);
        Assert.Equal("CHECK_NEXT_DELIVERY", run.Analysis.Products.Single(p => p.Sku == "MUG-12").RecommendedActionCode);
    }

    [Fact]
    public async Task SaveLiveResponse_ThenDemoUsesSavedSnapshot()
    {
        var work = TestData.PrepareWorkDir();
        var handler = ModelHandler(ModelReplies.Five(vasAction: "CHECK_COSTS_AND_BIDS", mugAction: "CHECK_CAMPAIGNS"));
        var service = TestData.CreateService(work, handler, withLlm: true);
        var live = await service.AnalyzeDemoAsync();
        var message = service.SaveDemoSnapshot(live);

        Assert.Contains("demo-ai-response.json", message);
        var saved = DemoSnapshotStore.TryRead(Path.Combine(work, "data", "demo-ai-response.json"));
        Assert.NotNull(saved);
        Assert.Equal("test-model", saved.Model);
        Assert.False(string.IsNullOrWhiteSpace(saved.GeneratedAt));
        Assert.Equal(HashDemoCsv(work), saved.CsvSha256);
        Assert.Equal(PromptVersion(work), saved.PromptVersion);
        Assert.Equal(3, saved.Response.Items.Count);
        Assert.DoesNotContain(saved.Response.Items, item => item.Sku is "MUG-12" or "TWL-22");
        Assert.Equal(RecommendationSource.Rules, SourceOf(live, "MUG-12"));
        Assert.Equal("CHECK_NEXT_DELIVERY", live.Analysis.Products.Single(product => product.Sku == "MUG-12").RecommendedActionCode);

        var demoService = TestData.CreateService(work, new FakeHttpMessageHandler { ThrowIfCalled = true });
        var demo = await demoService.AnalyzePreparedDemoAsync();
        Assert.Equal("demo", demo.Recommendations.Source);
        Assert.Equal(RecommendationSource.DemoSnapshot, SourceOf(demo, "VAS-03"));
        Assert.Equal("CHECK_COSTS_AND_BIDS", demo.Analysis.Products.Single(p => p.Sku == "VAS-03").RecommendedActionCode);
        Assert.Equal(RecommendationSource.Rules, SourceOf(demo, "MUG-12"));
        Assert.Equal(RecommendationSource.Rules, SourceOf(demo, "FIN-A1"));
    }

    [Fact]
    public async Task ChangedCsv_DoesNotKeepPreviousDemoRecommendations()
    {
        var work = TestData.PrepareWorkDir();
        WriteSnapshot(work, csvHash: HashDemoCsv(work), promptVersion: PromptVersion(work), actionForMug: "CHECK_CAMPAIGNS");
        var service = TestData.CreateService(work, new FakeHttpMessageHandler { ThrowIfCalled = true });
        var first = await service.AnalyzePreparedDemoAsync();
        Assert.Equal(RecommendationSource.DemoSnapshot, SourceOf(first, "VAS-03"));

        var csvPath = Path.Combine(work, "data", "sales.csv");
        var text = await File.ReadAllTextAsync(csvPath);
        await File.WriteAllTextAsync(csvPath, text.Replace("MUG-12,18,6120,1450,28", "MUG-12,18,6120,1450,29"), new UTF8Encoding(false));

        var second = await service.AnalyzePreparedDemoAsync();
        Assert.Equal("rules", second.Recommendations.Source);
        Assert.All(ProblemProducts(second), product => Assert.Equal(RecommendationSource.Rules, product.Source));
        Assert.Equal("CHECK_NEXT_DELIVERY", second.Analysis.Products.Single(p => p.Sku == "MUG-12").RecommendedActionCode);
    }

    private static FakeHttpMessageHandler ModelHandler(string content) => new()
    {
        Responder = (_, _) =>
        {
            var body = JsonSerializer.Serialize(new
            {
                choices = new[] { new { message = new { content } } }
            });
            return Task.FromResult(FakeHttpMessageHandler.Json(body));
        }
    };

    private static void WriteSnapshot(string work, string csvHash, string promptVersion, string actionForMug)
    {
        var snapshot = new DemoSnapshot
        {
            Model = "test-saved-model",
            GeneratedAt = "2026-10-06T08:00:00Z",
            CsvSha256 = csvHash,
            PromptVersion = promptVersion,
            Response = new DemoSnapshotResponse
            {
                Items =
                [
                    new DemoSnapshotItem { Sku = "FRM-08", Action = "CHECK_AVAILABILITY", Reason = ModelReplies.AvailabilityReason },
                    new DemoSnapshotItem { Sku = "VAS-03", Action = "CHECK_ATTRIBUTION_AND_CARD", Reason = ModelReplies.CardReason },
                    new DemoSnapshotItem { Sku = "FIN-B2", Action = "CHECK_CAMPAIGNS", Reason = ModelReplies.CampaignReason }
                ]
            }
        };
        DemoSnapshotStore.Write(Path.Combine(work, "data", "demo-ai-response.json"), snapshot);
    }

    private static string HashDemoCsv(string work) =>
        DemoSnapshotStore.HashFile(Path.Combine(work, "data", "sales.csv"));

    private static string PromptVersion(string work) =>
        DemoSnapshotStore.ComputePromptVersion(Path.Combine(work, "prompts"));

    private static RecommendationSource SourceOf(BriefRun run, string sku) =>
        run.Analysis.Products.Single(product => product.Sku == sku).Source;

    private static IEnumerable<ProductAnalysis> ProblemProducts(BriefRun run) =>
        run.Analysis.Products.Where(product => product.Signals.Count > 0);
}
