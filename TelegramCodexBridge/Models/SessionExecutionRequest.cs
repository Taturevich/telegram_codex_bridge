namespace TelegramCodexBridge.Models;

public sealed record SessionExecutionRequest(
    long SessionId,
    string? ResumeCodexSessionId,
    SandboxMode? SandboxMode);
