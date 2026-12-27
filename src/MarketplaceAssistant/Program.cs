using MarketplaceAssistant;
using MarketplaceAssistant.Components;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;

var builder = WebApplication.CreateBuilder(args);
StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);

builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.Configure<TelegramOptions>(builder.Configuration.GetSection("Telegram"));
builder.Services.Configure<LlmOptions>(builder.Configuration.GetSection("LLM"));
builder.Services.AddSingleton<RuntimeSecrets>();
builder.Services.AddScoped<BriefSession>();
builder.Services.AddHttpClient<BriefService>(client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan;
});

var app = builder.Build();
var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
var secrets = app.Services.GetRequiredService<RuntimeSecrets>();
lifetime.ApplicationStopping.Register(secrets.Clear);

var prompts = PathResolver.FindPromptsDirectory(app.Environment.ContentRootPath);
_ = File.ReadAllText(Path.Combine(prompts, "system.txt"));
_ = File.ReadAllText(Path.Combine(prompts, "user.txt"));
_ = PathResolver.FindDataFile(app.Environment.ContentRootPath);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
