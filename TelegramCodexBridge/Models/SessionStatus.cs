namespace TelegramCodexBridge.Models;

public enum SessionStatus
{
    Queued = 1,
    AwaitingApproval = 2,
    Running = 3,
    Done = 4,
    Failed = 5,
    Cancelled = 6
}
