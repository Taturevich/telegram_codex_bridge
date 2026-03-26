using Microsoft.Extensions.Options;

namespace TelegramCodexBridge.Options;

public sealed class BridgeOptionsValidator : IValidateOptions<BridgeOptions>
{
    public ValidateOptionsResult Validate(string? name, BridgeOptions options)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Telegram.BotToken))
        {
            errors.Add("Bridge:Telegram:BotToken must be configured via environment or appsettings.");
        }

        if (options.Telegram.AllowedChatId == 0)
        {
            errors.Add("Bridge:Telegram:AllowedChatId must be a non-zero Telegram chat id.");
        }

        if (options.Telegram.AllowedUserId == 0)
        {
            errors.Add("Bridge:Telegram:AllowedUserId must be a non-zero Telegram user id.");
        }

        if (options.Telegram.PollingTimeoutSeconds <= 0)
        {
            errors.Add("Bridge:Telegram:PollingTimeoutSeconds must be greater than zero.");
        }

        if (options.Telegram.MessageChunkSize <= 0)
        {
            errors.Add("Bridge:Telegram:MessageChunkSize must be greater than zero.");
        }

        if (options.Telegram.ProgressUpdateIntervalSeconds <= 0)
        {
            errors.Add("Bridge:Telegram:ProgressUpdateIntervalSeconds must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(options.Codex.ExecutablePath))
        {
            errors.Add("Bridge:Codex:ExecutablePath must be configured.");
        }

        if (string.IsNullOrWhiteSpace(options.Codex.WorkingDirectory))
        {
            errors.Add("Bridge:Codex:WorkingDirectory must be configured.");
        }
        else if (!Directory.Exists(Path.GetFullPath(options.Codex.WorkingDirectory)))
        {
            errors.Add($"Bridge:Codex:WorkingDirectory does not exist: {Path.GetFullPath(options.Codex.WorkingDirectory)}");
        }

        if (options.Codex.MaxRuntimeMinutes <= 0)
        {
            errors.Add("Bridge:Codex:MaxRuntimeMinutes must be greater than zero.");
        }

        foreach (var repository in options.Codex.AllowedRepositories)
        {
            if (string.IsNullOrWhiteSpace(repository))
            {
                errors.Add("Bridge:Codex:AllowedRepositories cannot contain empty entries.");
                continue;
            }

            var fullPath = Path.GetFullPath(repository);
            if (!Directory.Exists(fullPath))
            {
                errors.Add($"Bridge:Codex:AllowedRepositories contains a missing directory: {fullPath}");
            }
        }

        if (string.IsNullOrWhiteSpace(options.Storage.DatabasePath))
        {
            errors.Add("Bridge:Storage:DatabasePath must be configured.");
        }

        return errors.Count > 0 ? ValidateOptionsResult.Fail(errors) : ValidateOptionsResult.Success;
    }
}
