using TelegramCodexBridge.Options;
using TelegramCodexBridge.Models;
using Microsoft.Extensions.Options;

namespace TelegramCodexBridge.Services;

public sealed class RepositoryPolicy
{
    private readonly BridgeOptions _options;

    public RepositoryPolicy(IOptions<BridgeOptions> options)
    {
        _options = options.Value;
    }

    public string GetDefaultRepository()
    {
        return NormalizePath(_options.Codex.WorkingDirectory);
    }

    public string ResolveRepository(string? candidate)
    {
        if (TryResolveRepository(candidate, out var repoPath))
        {
            return repoPath;
        }

        var requestedPath = string.IsNullOrWhiteSpace(candidate) ? _options.Codex.WorkingDirectory : candidate;
        throw new InvalidOperationException($"Repository '{Path.GetFullPath(requestedPath)}' is not on the allowlist.");
    }

    public bool TryResolveRepository(string? candidate, out string repoPath)
    {
        repoPath = NormalizePath(string.IsNullOrWhiteSpace(candidate) ? _options.Codex.WorkingDirectory : candidate);

        if (_options.Codex.AllowedRepositories.Length == 0)
        {
            return true;
        }

        foreach (var allowedRepository in _options.Codex.AllowedRepositories)
        {
            var normalizedAllowedRepository = NormalizePath(allowedRepository);
            if (string.Equals(normalizedAllowedRepository, repoPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizePath(string path) => Path.GetFullPath(path);
}
