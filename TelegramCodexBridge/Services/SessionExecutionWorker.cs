using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TelegramCodexBridge.Models;

namespace TelegramCodexBridge.Services;

public sealed class SessionExecutionWorker : BackgroundService
{
    private readonly SessionExecutionQueue _queue;
    private readonly SessionExecutionService _executionService;
    private readonly ILogger<SessionExecutionWorker> _logger;

    public SessionExecutionWorker(
        SessionExecutionQueue queue,
        SessionExecutionService executionService,
        ILogger<SessionExecutionWorker> logger)
    {
        _queue = queue;
        _executionService = executionService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var request in _queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await _executionService.ExecuteAsync(request, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Queued session {SessionId} crashed before completion.", request.SessionId);
            }
        }
    }
}
