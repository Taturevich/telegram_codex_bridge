namespace TelegramCodexBridge.Options;

public sealed class BridgeOptions
{
    public const string SectionName = "Bridge";

    public TelegramOptions Telegram { get; init; } = new();

    public CodexOptions Codex { get; init; } = new();

    public StorageOptions Storage { get; init; } = new();

    public sealed class TelegramOptions
    {
        public string BotToken { get; init; } = string.Empty;

        public long AllowedChatId { get; init; }

        public long AllowedUserId { get; init; }

        public int PollingTimeoutSeconds { get; init; } = 30;

        public int MessageChunkSize { get; init; } = 3500;

        public int ProgressUpdateIntervalSeconds { get; init; } = 15;
    }

    public sealed class CodexOptions
    {
        public string ExecutablePath { get; init; } = "codex";

        public string WorkingDirectory { get; init; } = string.Empty;

        public string[] AllowedRepositories { get; init; } = [];

        public string[] BaseArguments { get; init; } = [];

        public string SandboxMode { get; init; } = "workspace-write";

        public int MaxRuntimeMinutes { get; init; } = 30;
    }

    public sealed class StorageOptions
    {
        public string DatabasePath { get; init; } = "data/bridge.db";
    }
}
