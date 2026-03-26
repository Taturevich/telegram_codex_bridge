using System.Collections.Concurrent;
using System.Diagnostics;

namespace TelegramCodexBridge.Services;

public sealed class CodexSessionCoordinator
{
    private readonly ConcurrentDictionary<long, SessionRuntime> _runningSessions = new();

    public CancellationToken Register(long sessionId, CancellationToken stoppingToken)
    {
        var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        if (!_runningSessions.TryAdd(sessionId, new SessionRuntime(linkedSource)))
        {
            linkedSource.Dispose();
            throw new InvalidOperationException($"Session {sessionId} is already registered.");
        }

        return linkedSource.Token;
    }

    public bool Cancel(long sessionId)
    {
        if (!_runningSessions.TryGetValue(sessionId, out var runtime))
        {
            return false;
        }

        runtime.CancellationSource.Cancel();
        TryKillProcessTree(runtime.ProcessId);
        return true;
    }

    public void AttachProcess(long sessionId, long processId)
    {
        if (_runningSessions.TryGetValue(sessionId, out var runtime))
        {
            runtime.ProcessId = processId;
        }
    }

    public void Complete(long sessionId)
    {
        if (_runningSessions.TryRemove(sessionId, out var runtime))
        {
            runtime.CancellationSource.Dispose();
        }
    }

    private static void TryKillProcessTree(long? processId)
    {
        if (processId is null or <= 0)
        {
            return;
        }

        try
        {
            using var process = Process.GetProcessById((int)processId.Value);
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }
    }

    private sealed record SessionRuntime(CancellationTokenSource CancellationSource)
    {
        public long? ProcessId { get; set; }
    }
}
