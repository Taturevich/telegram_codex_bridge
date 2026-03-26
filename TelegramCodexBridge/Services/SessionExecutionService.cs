using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TelegramCodexBridge.Models;
using TelegramCodexBridge.Options;

namespace TelegramCodexBridge.Services;

public sealed class SessionExecutionService
{
    private readonly BridgeOptions _options;
    private readonly BridgeStateStore _stateStore;
    private readonly CodexProcessRunner _processRunner;
    private readonly CodexSessionCoordinator _sessionCoordinator;
    private readonly TelegramBotApiClient _botClient;
    private readonly CodexProgressParser _progressParser;
    private readonly TelegramSessionTextFormatter _formatter;
    private readonly ILogger<SessionExecutionService> _logger;

    public SessionExecutionService(
        IOptions<BridgeOptions> options,
        BridgeStateStore stateStore,
        CodexProcessRunner processRunner,
        CodexSessionCoordinator sessionCoordinator,
        TelegramBotApiClient botClient,
        CodexProgressParser progressParser,
        TelegramSessionTextFormatter formatter,
        ILogger<SessionExecutionService> logger)
    {
        _options = options.Value;
        _stateStore = stateStore;
        _processRunner = processRunner;
        _sessionCoordinator = sessionCoordinator;
        _botClient = botClient;
        _progressParser = progressParser;
        _formatter = formatter;
        _logger = logger;
    }

    public async Task ExecuteAsync(SessionExecutionRequest request, CancellationToken stoppingToken)
    {
        var session = await _stateStore.GetSessionAsync(request.SessionId, stoppingToken);
        if (session is null)
        {
            return;
        }

        if (!await _stateStore.TryAcquireRepoLockAsync(session.RepoPath, session.SessionId, stoppingToken))
        {
            await _stateStore.UpdateSessionStatusAsync(session.SessionId, SessionStatus.Failed, "Another session is already using this repo.", null, stoppingToken);
            await ReplyAsync(session.TelegramChatId, $"Session #{session.SessionId} failed: repo is locked by another run.", stoppingToken);
            return;
        }

        var sessionToken = _sessionCoordinator.Register(session.SessionId, stoppingToken);

        try
        {
            var startedAt = DateTimeOffset.UtcNow;
            await _stateStore.UpdateSessionStatusAsync(session.SessionId, SessionStatus.Running, "Codex execution started.", session.RepoPath, stoppingToken);
            var statusMessageId = await ReplyAsync(session.TelegramChatId, _formatter.FormatRunningStatus(session.SessionId, startedAt, null, null), stoppingToken);

            var progressBuffer = new List<string>();
            string? lastMeaningfulProgress = null;
            var lastProgressAt = startedAt;
            CodexRunResult? result = null;
            string? codexSessionId = request.ResumeCodexSessionId;

            await foreach (var update in _processRunner.StreamAsync(session.RepoPath, session.Mode, session.Prompt, request.SandboxMode, request.ResumeCodexSessionId, sessionToken))
            {
                if (update.ProcessId is { } processId)
                {
                    _sessionCoordinator.AttachProcess(session.SessionId, processId);
                    _logger.LogInformation("Session {SessionId} attached to Codex PID {ProcessId}.", session.SessionId, processId);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(update.SessionId) &&
                    !string.Equals(codexSessionId, update.SessionId, StringComparison.OrdinalIgnoreCase))
                {
                    codexSessionId = update.SessionId;
                    await _stateStore.SetChatCodexSessionIdAsync(session.TelegramChatId, codexSessionId, sessionToken);
                    await _stateStore.AddEventAsync(session.SessionId, SessionEventSource.CodexSession, codexSessionId, artifactPath: null, sessionToken);
                    continue;
                }

                if (update.Result is not null)
                {
                    result = update.Result;
                    continue;
                }

                if (_progressParser.TryMapProgressLine(update, out var progressLine))
                {
                    progressBuffer.Add(progressLine);
                    lastMeaningfulProgress = progressLine;
                }

                var now = DateTimeOffset.UtcNow;
                if (now - lastProgressAt >= TimeSpan.FromSeconds(_options.Telegram.ProgressUpdateIntervalSeconds))
                {
                    await EditStatusAsync(
                        session.TelegramChatId,
                        statusMessageId,
                        _formatter.FormatRunningStatus(session.SessionId, startedAt, progressBuffer, lastMeaningfulProgress),
                        stoppingToken);
                    progressBuffer.Clear();
                    lastProgressAt = now;
                }
            }

            if (progressBuffer.Count > 0 || !string.IsNullOrWhiteSpace(lastMeaningfulProgress))
            {
                await EditStatusAsync(
                    session.TelegramChatId,
                    statusMessageId,
                    _formatter.FormatRunningStatus(session.SessionId, startedAt, progressBuffer, lastMeaningfulProgress),
                    stoppingToken);
            }

            if (result is null)
            {
                throw new InvalidOperationException("Codex process completed without a result event.");
            }

            var summary = _formatter.BuildSummary(result);
            var diffSummary = _formatter.ExtractDiffSummary(result.FinalMessage);

            await _stateStore.AddEventAsync(session.SessionId, SessionEventSource.Codex, summary, artifactPath: null, stoppingToken);
            if (!string.IsNullOrWhiteSpace(codexSessionId))
            {
                await _stateStore.SetChatCodexSessionIdAsync(session.TelegramChatId, codexSessionId, stoppingToken);
            }

            if (!string.IsNullOrWhiteSpace(diffSummary))
            {
                await _stateStore.AddEventAsync(session.SessionId, SessionEventSource.CodexDiff, diffSummary, artifactPath: null, stoppingToken);
            }

            var finalStatus = result.ExitCode == 0 ? SessionStatus.Done : SessionStatus.Failed;
            await _stateStore.UpdateSessionStatusAsync(session.SessionId, finalStatus, summary, result.WorkingDirectory, stoppingToken);
            await EditStatusAsync(session.TelegramChatId, statusMessageId, _formatter.FormatTerminalStatus(session.SessionId, finalStatus, startedAt), stoppingToken);
            await SendChunkedReplyAsync(session.TelegramChatId, _formatter.FormatSessionResult(session.SessionId, finalStatus, summary), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            await _stateStore.UpdateSessionStatusAsync(session.SessionId, SessionStatus.Cancelled, "Cancelled during Codex execution.", null, CancellationToken.None);
            await ReplyAsync(session.TelegramChatId, $"Session #{session.SessionId} cancelled.", CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Session {SessionId} failed.", session.SessionId);
            await _stateStore.UpdateSessionStatusAsync(session.SessionId, SessionStatus.Failed, exception.Message, null, CancellationToken.None);
            await ReplyAsync(session.TelegramChatId, $"Session #{session.SessionId} failed: {exception.Message}", CancellationToken.None);
        }
        finally
        {
            _sessionCoordinator.Complete(session.SessionId);
            await _stateStore.ReleaseRepoLockAsync(session.RepoPath, session.SessionId, CancellationToken.None);
        }
    }

    private async Task<long> ReplyAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        return await _botClient.SendMessageAsync(chatId, text, cancellationToken);
    }

    private async Task EditStatusAsync(long chatId, long messageId, string text, CancellationToken cancellationToken)
    {
        try
        {
            await _botClient.EditMessageAsync(chatId, messageId, text, cancellationToken);
        }
        catch (HttpRequestException exception) when (exception.Message.Contains("message is not modified", StringComparison.OrdinalIgnoreCase))
        {
        }
    }

    private async Task SendChunkedReplyAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        foreach (var chunk in Chunk(text, _options.Telegram.MessageChunkSize))
        {
            await ReplyAsync(chatId, chunk, cancellationToken);
        }
    }

    private static IEnumerable<string> Chunk(string text, int chunkSize)
    {
        if (string.IsNullOrEmpty(text))
        {
            yield return "(empty)";
            yield break;
        }

        for (var index = 0; index < text.Length; index += chunkSize)
        {
            var length = Math.Min(chunkSize, text.Length - index);
            yield return text.Substring(index, length);
        }
    }
}
