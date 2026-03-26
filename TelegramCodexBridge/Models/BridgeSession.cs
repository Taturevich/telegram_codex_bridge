namespace TelegramCodexBridge.Models;

public sealed record BridgeSession(
    long SessionId,
    long TelegramChatId,
    long TelegramMessageId,
    long TelegramUserId,
    string Prompt,
    string RepoPath,
    ChatMode Mode,
    SessionStatus Status,
    string? Summary,
    string? WorkingDirectory,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt);
