namespace TelegramCodexBridge.Models;

public sealed record ChatState(
    ChatMode Mode,
    string RepoPath,
    string? CodexSessionId,
    SandboxMode? SandboxMode);
