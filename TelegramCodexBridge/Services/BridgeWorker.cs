using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TelegramCodexBridge.Options;

namespace TelegramCodexBridge.Services;

public sealed class BridgeWorker : BackgroundService
{
    private readonly BridgeStateStore _stateStore;
    private readonly TelegramCommandService _commandService;
    private readonly BridgeOptions _options;
    private readonly ILogger<BridgeWorker> _logger;

    public BridgeWorker(
        BridgeStateStore stateStore,
        TelegramCommandService commandService,
        IOptions<BridgeOptions> options,
        ILogger<BridgeWorker> logger)
    {
        _stateStore = stateStore;
        _commandService = commandService;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _stateStore.InitializeAsync(stoppingToken);

        _logger.LogInformation(
            "Bridge config loaded. AllowedChatId={AllowedChatId}, AllowedUserId={AllowedUserId}, WorkingDirectory={WorkingDirectory}",
            _options.Telegram.AllowedChatId,
            _options.Telegram.AllowedUserId,
            _options.Codex.WorkingDirectory);

        var offset = await _commandService.DrainPendingUpdatesAsync(stoppingToken);
        _logger.LogInformation("Skipped pending Telegram backlog. Starting at update offset {Offset}", offset);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                offset = await _commandService.ProcessUpdatesAsync(offset, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Telegram polling iteration failed.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
