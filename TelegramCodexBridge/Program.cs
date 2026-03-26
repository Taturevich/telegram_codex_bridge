using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TelegramCodexBridge.Options;
using TelegramCodexBridge.Services;

var serviceName = "TelegramCodexBridge";
var programDataDirectory = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
    serviceName);
var externalConfigPath = Path.Combine(programDataDirectory, "appsettings.json");

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

builder.Configuration.AddJsonFile(externalConfigPath, optional: true, reloadOnChange: true);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole();
builder.Services.AddWindowsService(options => options.ServiceName = serviceName);
builder.Services
    .AddOptions<BridgeOptions>()
    .Bind(builder.Configuration.GetSection(BridgeOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<BridgeOptions>, BridgeOptionsValidator>();
builder.Services.AddHttpClient<TelegramBotApiClient>();
builder.Services.AddSingleton<BridgeStateStore>();
builder.Services.AddSingleton<CodexSessionCoordinator>();
builder.Services.AddSingleton<RepositoryPolicy>();
builder.Services.AddSingleton<CodexProgressParser>();
builder.Services.AddSingleton<TelegramSessionTextFormatter>();
builder.Services.AddSingleton<SessionExecutionQueue>();
builder.Services.AddSingleton<SessionExecutionService>();
builder.Services.AddSingleton<TelegramCommandService>();
builder.Services.AddSingleton<CodexProcessRunner>();
builder.Services.AddHostedService<SessionExecutionWorker>();
builder.Services.AddHostedService<BridgeWorker>();

var host = builder.Build();
await host.RunAsync();
