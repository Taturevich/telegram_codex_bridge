using System.Text;
using TelegramCodexBridge.Models;

namespace TelegramCodexBridge.Services;

public sealed class TelegramSessionTextFormatter
{
    private readonly CodexProgressParser _progressParser;

    public TelegramSessionTextFormatter(CodexProgressParser progressParser)
    {
        _progressParser = progressParser;
    }

    public string BuildSummary(CodexRunResult result)
    {
        if (result.ExitCode == 0)
        {
            var cleanedFinalMessage = _progressParser.CleanTelegramText(result.FinalMessage);
            return string.IsNullOrWhiteSpace(cleanedFinalMessage)
                ? "Codex finished without a final message."
                : cleanedFinalMessage;
        }

        var builder = new StringBuilder();
        var cleanedFailureMessage = _progressParser.CleanTelegramText(result.FinalMessage);
        if (!string.IsNullOrWhiteSpace(cleanedFailureMessage))
        {
            builder.AppendLine(cleanedFailureMessage);
        }

        var errorDetails = ExtractRelevantError(result.StandardError, result.StandardOutput);
        if (!string.IsNullOrWhiteSpace(errorDetails))
        {
            if (builder.Length > 0)
            {
                builder.AppendLine();
            }

            builder.AppendLine("Error summary:");
            builder.AppendLine(errorDetails);
        }

        if (builder.Length == 0)
        {
            builder.Append("Codex failed without a usable final message.");
        }

        return builder.ToString().Trim();
    }

    public string FormatSessionResult(long sessionId, SessionStatus status, string summary)
    {
        var title = status == SessionStatus.Done
            ? $"Session #{sessionId} Done"
            : $"Session #{sessionId} Failed";

        return $"{title}\n\n{summary}".Trim();
    }

    public string FormatRunningStatus(long sessionId, DateTimeOffset startedAt, IReadOnlyList<string>? progressLines, string? lastMeaningfulProgress)
    {
        var distinctLines = progressLines is null
            ? []
            : progressLines
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.Ordinal)
                .TakeLast(3)
                .ToArray();

        var header = $"Session #{sessionId} running - {FormatElapsed(DateTimeOffset.UtcNow - startedAt)}";

        if (distinctLines.Length == 0)
        {
            return string.IsNullOrWhiteSpace(lastMeaningfulProgress)
                ? $"{header}\n\nWorking..."
                : $"{header}\n\n{lastMeaningfulProgress}";
        }

        return $"{header}\n\n{string.Join(Environment.NewLine, distinctLines)}";
    }

    public string FormatTerminalStatus(long sessionId, SessionStatus status, DateTimeOffset startedAt)
    {
        var statusText = status == SessionStatus.Done ? "done" : "failed";
        return $"Session #{sessionId} {statusText} - {FormatElapsed(DateTimeOffset.UtcNow - startedAt)}";
    }

    public string? ExtractDiffSummary(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var lines = output
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Contains("diff", StringComparison.OrdinalIgnoreCase)
                        || x.Contains("changed", StringComparison.OrdinalIgnoreCase)
                        || x.Contains("updated", StringComparison.OrdinalIgnoreCase))
            .Take(20)
            .ToArray();

        return lines.Length == 0 ? null : string.Join(Environment.NewLine, lines);
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed.TotalHours >= 1)
        {
            return $"{(int)elapsed.TotalHours}h {elapsed.Minutes}m";
        }

        if (elapsed.TotalMinutes >= 1)
        {
            return $"{elapsed.Minutes}m {elapsed.Seconds}s";
        }

        return $"{Math.Max(0, elapsed.Seconds)}s";
    }

    private static string? ExtractRelevantError(string stderr, string stdout)
    {
        var combined = string.Join(
            Environment.NewLine,
            new[] { stderr, stdout }.Where(x => !string.IsNullOrWhiteSpace(x)));

        if (string.IsNullOrWhiteSpace(combined))
        {
            return null;
        }

        var lines = combined
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line =>
                line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("cannot", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("usage:", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("tip:", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .Take(12)
            .ToArray();

        return lines.Length == 0 ? null : string.Join(Environment.NewLine, lines);
    }
}
