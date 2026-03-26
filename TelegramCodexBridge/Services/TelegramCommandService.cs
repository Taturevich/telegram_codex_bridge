using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TelegramCodexBridge.Models;
using TelegramCodexBridge.Options;

namespace TelegramCodexBridge.Services;

public sealed class TelegramCommandService
{
    private readonly BridgeOptions _options;
    private readonly TelegramBotApiClient _botClient;
    private readonly BridgeStateStore _stateStore;
    private readonly CodexSessionCoordinator _sessionCoordinator;
    private readonly RepositoryPolicy _repositoryPolicy;
    private readonly SessionExecutionQueue _sessionExecutionQueue;
    private readonly ILogger<TelegramCommandService> _logger;

    public TelegramCommandService(
        IOptions<BridgeOptions> options,
        TelegramBotApiClient botClient,
        BridgeStateStore stateStore,
        CodexSessionCoordinator sessionCoordinator,
        RepositoryPolicy repositoryPolicy,
        SessionExecutionQueue sessionExecutionQueue,
        ILogger<TelegramCommandService> logger)
    {
        _options = options.Value;
        _botClient = botClient;
        _stateStore = stateStore;
        _sessionCoordinator = sessionCoordinator;
        _repositoryPolicy = repositoryPolicy;
        _sessionExecutionQueue = sessionExecutionQueue;
        _logger = logger;
    }

    public async Task<int> ProcessUpdatesAsync(int offset, CancellationToken cancellationToken)
    {
        var updates = await _botClient.GetUpdatesAsync(offset, cancellationToken);

        var nextOffset = offset;
        foreach (var update in updates)
        {
            nextOffset = update.UpdateId + 1;
            if (update.Message is null || string.IsNullOrWhiteSpace(update.Message.Text))
            {
                continue;
            }

            await HandleMessageAsync(update.Message, cancellationToken);
        }

        return nextOffset;
    }

    public Task<int> DrainPendingUpdatesAsync(CancellationToken cancellationToken)
    {
        return _botClient.DrainPendingUpdatesAsync(cancellationToken);
    }

    public async Task HandleMessageAsync(TelegramMessage message, CancellationToken cancellationToken)
    {
        var commandText = message.Text!.Trim();
        if (string.Equals(commandText, "/debugids", StringComparison.OrdinalIgnoreCase))
        {
            await ReplyAsync(
                message.Chat.Id,
                $"ChatId: {message.Chat.Id}\nUserId: {message.From?.Id}",
                cancellationToken);
            return;
        }

        if (!IsAuthorized(message))
        {
            _logger.LogWarning("Ignored unauthorized Telegram message from chat {ChatId} user {UserId}.", message.Chat.Id, message.From?.Id);
            return;
        }

        await _stateStore.EnsureChatAsync(
            message.Chat.Id,
            message.From!.Id,
            ChatMode.Plan,
            _repositoryPolicy.GetDefaultRepository(),
            cancellationToken);

        if (commandText.StartsWith('/'))
        {
            await HandleCommandAsync(message, commandText, cancellationToken);
            return;
        }

        await StartSessionAsync(message, commandText, cancellationToken);
    }

    private async Task HandleCommandAsync(TelegramMessage message, string commandText, CancellationToken cancellationToken)
    {
        var parts = commandText.Split(' ', 2, StringSplitOptions.TrimEntries);
        var command = parts[0].ToLowerInvariant();
        var payload = parts.Length > 1 ? parts[1] : string.Empty;

        switch (command)
        {
            case "/start":
            case "/help":
                await ReplyAsync(message.Chat.Id,
                    """
                    Commands:
                    plain text = run a task
                    /ask <prompt>
                    /status
                    /cancel
                    /reset
                    /cwd <repo-path>
                    /mode <plan|edit|read>
                    /sandbox <workspace-write|danger-full-access|read-only>
                    /diff
                    /debugids
                    """,
                    cancellationToken);
                break;

            case "/ask":
                if (string.IsNullOrWhiteSpace(payload))
                {
                    await ReplyAsync(message.Chat.Id, "Usage: /ask <prompt>", cancellationToken);
                    return;
                }

                await StartSessionAsync(message, payload, cancellationToken);
                break;

            case "/status":
                await HandleStatusAsync(message.Chat.Id, cancellationToken);
                break;

            case "/cancel":
                await HandleCancelAsync(message.Chat.Id, cancellationToken);
                break;

            case "/reset":
                await HandleResetAsync(message.Chat.Id, cancellationToken);
                break;

            case "/cwd":
                await HandleCwdAsync(message.Chat.Id, payload, cancellationToken);
                break;

            case "/mode":
                await HandleModeAsync(message.Chat.Id, payload, cancellationToken);
                break;

            case "/sandbox":
                await HandleSandboxAsync(message.Chat.Id, payload, cancellationToken);
                break;

            case "/diff":
                await HandleDiffAsync(message.Chat.Id, cancellationToken);
                break;

            default:
                await ReplyAsync(message.Chat.Id, $"Unknown command: {command}", cancellationToken);
                break;
        }
    }

    private async Task StartSessionAsync(TelegramMessage message, string prompt, CancellationToken cancellationToken)
    {
        var latestSession = await _stateStore.GetLatestSessionAsync(message.Chat.Id, cancellationToken);
        if (latestSession?.Status == SessionStatus.Running)
        {
            await ReplyAsync(
                message.Chat.Id,
                $"Session #{latestSession.SessionId} is still running. Send the follow-up after it completes so the bridge can resume the same Codex session cleanly.",
                cancellationToken);
            return;
        }

        if (ShouldAutoSwitchToEdit(latestSession, prompt))
        {
            await _stateStore.SetChatModeAsync(message.Chat.Id, ChatMode.Edit, cancellationToken);
            await ReplyAsync(
                message.Chat.Id,
                "Mode auto-switched to edit so Codex can run the requested tests.",
                cancellationToken);
        }

        var chatState = await GetEffectiveChatStateAsync(message.Chat.Id, cancellationToken);
        var sessionId = await _stateStore.CreateSessionAsync(
            message.Chat.Id,
            message.MessageId,
            message.From!.Id,
            prompt,
            chatState.RepoPath,
            chatState.Mode,
            SessionStatus.Queued,
            cancellationToken);

        await _stateStore.AddEventAsync(sessionId, SessionEventSource.Telegram, prompt, artifactPath: null, cancellationToken);
        await _sessionExecutionQueue.EnqueueAsync(new SessionExecutionRequest(sessionId, chatState.CodexSessionId, chatState.SandboxMode), cancellationToken);

        var continuationText = string.IsNullOrWhiteSpace(chatState.CodexSessionId) ? string.Empty : " Continuing prior Codex context.";
        await ReplyAsync(
            message.Chat.Id,
            $"Session #{sessionId} started in {SessionStateCodec.ToStorageValue(chatState.Mode)} mode for {chatState.RepoPath}.{continuationText}",
            cancellationToken);
    }

    private async Task HandleStatusAsync(long chatId, CancellationToken cancellationToken)
    {
        var session = await _stateStore.GetLatestSessionAsync(chatId, cancellationToken);
        if (session is null)
        {
            await ReplyAsync(chatId, "No sessions recorded yet.", cancellationToken);
            return;
        }

        await ReplyAsync(
            chatId,
            $"Latest session #{session.SessionId}: {session.Status} in {SessionStateCodec.ToStorageValue(session.Mode)} mode for {session.RepoPath}.",
            cancellationToken);
    }

    private async Task HandleCancelAsync(long chatId, CancellationToken cancellationToken)
    {
        var session = await _stateStore.GetLatestSessionAsync(chatId, cancellationToken);
        if (session is null)
        {
            await ReplyAsync(chatId, "No session to cancel.", cancellationToken);
            return;
        }

        if (_sessionCoordinator.Cancel(session.SessionId))
        {
            await _stateStore.UpdateSessionStatusAsync(session.SessionId, SessionStatus.Cancelled, "Cancelled from Telegram.", null, cancellationToken);
            await ReplyAsync(chatId, $"Session #{session.SessionId} cancellation requested.", cancellationToken);
            return;
        }

        await ReplyAsync(chatId, $"Session #{session.SessionId} is not currently running.", cancellationToken);
    }

    private async Task HandleResetAsync(long chatId, CancellationToken cancellationToken)
    {
        await _stateStore.SetChatCodexSessionIdAsync(chatId, null, cancellationToken);
        await ReplyAsync(chatId, "Codex conversation context reset for this chat. The next task will start a fresh Codex session.", cancellationToken);
    }

    private async Task HandleCwdAsync(long chatId, string payload, CancellationToken cancellationToken)
    {
        var repoPath = _repositoryPolicy.ResolveRepository(payload);
        await _stateStore.SetChatRepoAsync(chatId, repoPath, cancellationToken);
        await ReplyAsync(chatId, $"Active repo set to {repoPath}.", cancellationToken);
    }

    private async Task HandleModeAsync(long chatId, string payload, CancellationToken cancellationToken)
    {
        if (!SessionStateCodec.TryParseChatMode(payload, out var mode))
        {
            await ReplyAsync(chatId, "Mode must be one of: plan, edit, read.", cancellationToken);
            return;
        }

        await _stateStore.SetChatModeAsync(chatId, mode, cancellationToken);
        await ReplyAsync(chatId, $"Mode set to {SessionStateCodec.ToStorageValue(mode)}.", cancellationToken);
    }

    private async Task HandleSandboxAsync(long chatId, string payload, CancellationToken cancellationToken)
    {
        if (!SessionStateCodec.TryParseSandboxMode(payload, out var sandboxMode))
        {
            await ReplyAsync(chatId, "Sandbox must be one of: read-only, workspace-write, danger-full-access.", cancellationToken);
            return;
        }

        await _stateStore.SetChatSandboxModeAsync(chatId, sandboxMode, cancellationToken);
        await _stateStore.SetChatCodexSessionIdAsync(chatId, null, cancellationToken);
        await ReplyAsync(
            chatId,
            $"Sandbox preference set to {SessionStateCodec.ToStorageValue(sandboxMode)}. Codex conversation context was reset so the next edit task starts fresh under the new sandbox. Plan/read still run as read-only.",
            cancellationToken);
    }

    private async Task HandleDiffAsync(long chatId, CancellationToken cancellationToken)
    {
        var session = await _stateStore.GetLatestSessionAsync(chatId, cancellationToken);
        if (session is null)
        {
            await ReplyAsync(chatId, "No session available.", cancellationToken);
            return;
        }

        var events = await _stateStore.GetEventsAsync(session.SessionId, cancellationToken);
        var diffEvent = events.LastOrDefault(x =>
            string.Equals(x.Source, SessionStateCodec.ToStorageValue(SessionEventSource.CodexDiff), StringComparison.Ordinal));

        await ReplyAsync(chatId, diffEvent?.Text ?? "No diff summary captured yet.", cancellationToken);
    }

    private async Task<ChatState> GetEffectiveChatStateAsync(long chatId, CancellationToken cancellationToken)
    {
        var chatState = await _stateStore.GetChatStateAsync(chatId, cancellationToken);
        if (_repositoryPolicy.TryResolveRepository(chatState.RepoPath, out var repoPath))
        {
            return chatState with { RepoPath = repoPath };
        }

        var fallbackRepo = _repositoryPolicy.GetDefaultRepository();
        _logger.LogWarning(
            "Chat {ChatId} had stale repo '{RepoPath}'. Falling back to configured working directory '{FallbackRepo}'.",
            chatId,
            chatState.RepoPath,
            fallbackRepo);

        await _stateStore.SetChatRepoAsync(chatId, fallbackRepo, cancellationToken);
        return chatState with { RepoPath = fallbackRepo, CodexSessionId = null };
    }

    private bool IsAuthorized(TelegramMessage message)
    {
        return message.Chat.Id == _options.Telegram.AllowedChatId
               && message.From is not null
               && message.From.Id == _options.Telegram.AllowedUserId;
    }

    private static bool ShouldAutoSwitchToEdit(BridgeSession? latestSession, string prompt)
    {
        if (latestSession is null || latestSession.Mode != ChatMode.Plan)
        {
            return false;
        }

        if (!IsAffirmativeReply(prompt))
        {
            return false;
        }

        var summary = latestSession.Summary ?? string.Empty;
        if (string.IsNullOrWhiteSpace(summary))
        {
            return false;
        }

        var lower = summary.ToLowerInvariant();
        var indicatesPlanBlocker =
            (lower.Contains("do not run tests") || lower.Contains("read-only analysis only") || lower.Contains("allow test execution")) &&
            (lower.Contains("test") || lower.Contains("unit test"));

        return indicatesPlanBlocker;
    }

    private static bool IsAffirmativeReply(string prompt)
    {
        var normalized = prompt.Trim().ToLowerInvariant();
        return normalized is "1" or "y" or "yes" or "ok" or "okay" or "go" or "go ahead" or "proceed" or "do it" or "run it" or "run them" or "allow tests" or "allow test execution";
    }

    private async Task<long> ReplyAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        return await _botClient.SendMessageAsync(chatId, text, cancellationToken);
    }
}
