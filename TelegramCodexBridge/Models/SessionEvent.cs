namespace TelegramCodexBridge.Models;

public sealed record SessionEvent(
    long EventId,
    long SessionId,
    string Source,
    string Text,
    string? ArtifactPath,
    DateTimeOffset CreatedAt);
