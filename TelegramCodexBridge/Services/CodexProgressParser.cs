using TelegramCodexBridge.Models;

namespace TelegramCodexBridge.Services;

public sealed class CodexProgressParser
{
    private static readonly char[] ProgressPrefixes = ['•', '-', '→', ' '];

    public bool TryMapProgressLine(CodexRunUpdate update, out string progressLine)
    {
        progressLine = string.Empty;
        if (string.IsNullOrWhiteSpace(update.Text))
        {
            return false;
        }

        var text = Normalize(update.Text);
        if (text.StartsWith("exec", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("OpenAI Codex", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("WARNING:", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("tokens used", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("mcp startup", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("provider:", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("approval:", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("sandbox:", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("session id:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (text.StartsWith("Plan update", StringComparison.OrdinalIgnoreCase))
        {
            progressLine = "Updating plan";
            return true;
        }

        if (text.StartsWith('•') || text.StartsWith('-') || text.StartsWith('→'))
        {
            progressLine = SummarizeProgress(text.TrimStart(ProgressPrefixes));
            return !string.IsNullOrWhiteSpace(progressLine);
        }

        if (text.StartsWith("I'm ", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("I am ", StringComparison.OrdinalIgnoreCase))
        {
            progressLine = SummarizeProgress(text);
            return !string.IsNullOrWhiteSpace(progressLine);
        }

        if (update.Kind == "error" || !LooksLikeProgress(text))
        {
            return false;
        }

        progressLine = SummarizeProgress(text);
        return !string.IsNullOrWhiteSpace(progressLine);
    }

    public string CleanTelegramText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var cleaned = Normalize(text).Trim();
        var cutMarkers = new[]
        {
            "OpenAI Codex",
            "tokens used",
            "Plan update",
            "exec\n",
            "exec\r\n",
            "mcp startup:",
            "codex\nI",
            "codex\r\nI",
            "user\n",
            "user\r\n"
        };

        var cutIndex = cutMarkers
            .Select(marker => cleaned.IndexOf(marker, StringComparison.OrdinalIgnoreCase))
            .Where(index => index >= 0)
            .DefaultIfEmpty(-1)
            .Min();

        if (cutIndex > 0)
        {
            cleaned = cleaned[..cutIndex].Trim();
        }

        return cleaned;
    }

    private static string Normalize(string text)
    {
        return text
            .Replace("â€¢", "•", StringComparison.Ordinal)
            .Replace("â†’", "→", StringComparison.Ordinal)
            .Replace("Iâ€™m", "I'm", StringComparison.Ordinal)
            .Trim();
    }

    private static bool LooksLikeProgress(string text)
    {
        var lower = text.ToLowerInvariant();
        return lower.Contains("checking") ||
               lower.Contains("inspect") ||
               lower.Contains("reading") ||
               lower.Contains("looking") ||
               lower.Contains("searching") ||
               lower.Contains("running") ||
               lower.Contains("analy") ||
               lower.Contains("review") ||
               lower.Contains("found") ||
               lower.Contains("summar") ||
               lower.Contains("workflow") ||
               lower.Contains("repo") ||
               lower.Contains("folder");
    }

    private static string SummarizeProgress(string text)
    {
        var cleaned = text.Trim();

        if (cleaned.StartsWith("I'm ", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[4..];
        }
        else if (cleaned.StartsWith("I am ", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[5..];
        }

        cleaned = cleaned.Trim().TrimEnd('.', ':');

        if (cleaned.Length > 90)
        {
            cleaned = cleaned[..90].TrimEnd();
        }

        return cleaned;
    }
}
