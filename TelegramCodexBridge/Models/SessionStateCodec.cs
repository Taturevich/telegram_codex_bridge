namespace TelegramCodexBridge.Models;

public static class SessionStateCodec
{
    public static string ToStorageValue(ChatMode mode) => mode switch
    {
        ChatMode.Plan => "plan",
        ChatMode.Edit => "edit",
        ChatMode.Read => "read",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
    };

    public static ChatMode ParseChatMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "plan" => ChatMode.Plan,
        "edit" => ChatMode.Edit,
        "read" => ChatMode.Read,
        _ => ChatMode.Plan
    };

    public static bool TryParseChatMode(string? value, out ChatMode mode)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "plan":
                mode = ChatMode.Plan;
                return true;
            case "edit":
                mode = ChatMode.Edit;
                return true;
            case "read":
                mode = ChatMode.Read;
                return true;
            default:
                mode = default;
                return false;
        }
    }

    public static string ToStorageValue(SandboxMode mode) => mode switch
    {
        SandboxMode.ReadOnly => "read-only",
        SandboxMode.WorkspaceWrite => "workspace-write",
        SandboxMode.DangerFullAccess => "danger-full-access",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
    };

    public static bool TryParseSandboxMode(string? value, out SandboxMode sandboxMode)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "read-only":
                sandboxMode = SandboxMode.ReadOnly;
                return true;
            case "workspace-write":
                sandboxMode = SandboxMode.WorkspaceWrite;
                return true;
            case "danger-full-access":
                sandboxMode = SandboxMode.DangerFullAccess;
                return true;
            default:
                sandboxMode = default;
                return false;
        }
    }

    public static SandboxMode? ParseOptionalSandboxMode(string? value)
    {
        return TryParseSandboxMode(value, out var sandboxMode) ? sandboxMode : null;
    }

    public static string ToStorageValue(SessionEventSource source) => source switch
    {
        SessionEventSource.Telegram => "telegram",
        SessionEventSource.Codex => "codex",
        SessionEventSource.CodexDiff => "codex-diff",
        SessionEventSource.CodexSession => "codex-session",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null)
    };
}
