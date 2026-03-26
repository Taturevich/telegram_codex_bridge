using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using TelegramCodexBridge.Models;
using TelegramCodexBridge.Options;

namespace TelegramCodexBridge.Services;

public sealed class BridgeStateStore
{
    private readonly string _connectionString;

    public BridgeStateStore(IOptions<BridgeOptions> options)
    {
        var databasePath = options.Value.Storage.DatabasePath;
        var fullPath = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = fullPath }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var version = await GetSchemaVersionAsync(connection, cancellationToken);
        if (version < 1)
        {
            await ApplyInitialSchemaAsync(connection, cancellationToken);
            await SetSchemaVersionAsync(connection, 1, cancellationToken);
            version = 1;
        }

        if (version < 2)
        {
            await EnsureChatsColumnAsync(connection, "codex_session_id", "TEXT NULL", cancellationToken);
            await EnsureChatsColumnAsync(connection, "sandbox_mode", "TEXT NULL", cancellationToken);
            await SetSchemaVersionAsync(connection, 2, cancellationToken);
        }
    }

    public async Task EnsureChatAsync(long chatId, long userId, ChatMode mode, string repoPath, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO chats (telegram_chat_id, allowed_user_id, mode, active_repo, created_at)
            VALUES ($chatId, $userId, $mode, $repoPath, $createdAt)
            ON CONFLICT(telegram_chat_id) DO UPDATE SET
                allowed_user_id = excluded.allowed_user_id;
            """;
        command.Parameters.AddWithValue("$chatId", chatId);
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$mode", SessionStateCodec.ToStorageValue(mode));
        command.Parameters.AddWithValue("$repoPath", repoPath);
        command.Parameters.AddWithValue("$createdAt", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<ChatState> GetChatStateAsync(long chatId, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = "SELECT mode, active_repo, codex_session_id, sandbox_mode FROM chats WHERE telegram_chat_id = $chatId;";
        command.Parameters.AddWithValue("$chatId", chatId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (await reader.ReadAsync(cancellationToken))
        {
            return new ChatState(
                SessionStateCodec.ParseChatMode(reader.GetString(0)),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : SessionStateCodec.ParseOptionalSandboxMode(reader.GetString(3)));
        }

        return new ChatState(ChatMode.Plan, string.Empty, null, null);
    }

    public async Task SetChatModeAsync(long chatId, ChatMode mode, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = "UPDATE chats SET mode = $mode WHERE telegram_chat_id = $chatId;";
        command.Parameters.AddWithValue("$chatId", chatId);
        command.Parameters.AddWithValue("$mode", SessionStateCodec.ToStorageValue(mode));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SetChatRepoAsync(long chatId, string repoPath, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = "UPDATE chats SET active_repo = $repoPath, codex_session_id = NULL WHERE telegram_chat_id = $chatId;";
        command.Parameters.AddWithValue("$chatId", chatId);
        command.Parameters.AddWithValue("$repoPath", repoPath);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SetChatCodexSessionIdAsync(long chatId, string? codexSessionId, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = "UPDATE chats SET codex_session_id = $codexSessionId WHERE telegram_chat_id = $chatId;";
        command.Parameters.AddWithValue("$chatId", chatId);
        command.Parameters.AddWithValue("$codexSessionId", (object?)codexSessionId ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SetChatSandboxModeAsync(long chatId, SandboxMode? sandboxMode, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = "UPDATE chats SET sandbox_mode = $sandboxMode WHERE telegram_chat_id = $chatId;";
        command.Parameters.AddWithValue("$chatId", chatId);
        command.Parameters.AddWithValue("$sandboxMode", sandboxMode is null ? DBNull.Value : SessionStateCodec.ToStorageValue(sandboxMode.Value));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<long> CreateSessionAsync(long chatId, long messageId, long userId, string prompt, string repoPath, ChatMode mode, SessionStatus status, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO sessions (
                telegram_chat_id,
                telegram_message_id,
                telegram_user_id,
                prompt,
                repo_path,
                mode,
                status,
                created_at
            )
            VALUES (
                $chatId,
                $messageId,
                $userId,
                $prompt,
                $repoPath,
                $mode,
                $status,
                $createdAt
            );

            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$chatId", chatId);
        command.Parameters.AddWithValue("$messageId", messageId);
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$prompt", prompt);
        command.Parameters.AddWithValue("$repoPath", repoPath);
        command.Parameters.AddWithValue("$mode", SessionStateCodec.ToStorageValue(mode));
        command.Parameters.AddWithValue("$status", (int)status);
        command.Parameters.AddWithValue("$createdAt", DateTimeOffset.UtcNow.ToString("O"));

        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<BridgeSession?> GetSessionAsync(long sessionId, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT session_id, telegram_chat_id, telegram_message_id, telegram_user_id, prompt, repo_path, mode, status,
                   summary, working_directory, created_at, started_at, ended_at
            FROM sessions
            WHERE session_id = $sessionId;
            """;
        command.Parameters.AddWithValue("$sessionId", sessionId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapSession(reader) : null;
    }

    public async Task<BridgeSession?> GetLatestSessionAsync(long chatId, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT session_id, telegram_chat_id, telegram_message_id, telegram_user_id, prompt, repo_path, mode, status,
                   summary, working_directory, created_at, started_at, ended_at
            FROM sessions
            WHERE telegram_chat_id = $chatId
            ORDER BY session_id DESC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$chatId", chatId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapSession(reader) : null;
    }

    public async Task UpdateSessionStatusAsync(long sessionId, SessionStatus status, string? summary, string? workingDirectory, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE sessions
            SET status = $status,
                summary = COALESCE($summary, summary),
                working_directory = COALESCE($workingDirectory, working_directory),
                started_at = CASE WHEN $status = $runningStatus AND started_at IS NULL THEN $now ELSE started_at END,
                ended_at = CASE WHEN $status IN ($doneStatus, $failedStatus, $cancelledStatus) THEN $now ELSE ended_at END
            WHERE session_id = $sessionId;
            """;
        command.Parameters.AddWithValue("$sessionId", sessionId);
        command.Parameters.AddWithValue("$status", (int)status);
        command.Parameters.AddWithValue("$summary", (object?)summary ?? DBNull.Value);
        command.Parameters.AddWithValue("$workingDirectory", (object?)workingDirectory ?? DBNull.Value);
        command.Parameters.AddWithValue("$runningStatus", (int)SessionStatus.Running);
        command.Parameters.AddWithValue("$doneStatus", (int)SessionStatus.Done);
        command.Parameters.AddWithValue("$failedStatus", (int)SessionStatus.Failed);
        command.Parameters.AddWithValue("$cancelledStatus", (int)SessionStatus.Cancelled);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task AddEventAsync(long sessionId, SessionEventSource source, string text, string? artifactPath, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO events (session_id, source, text, artifact_path, created_at)
            VALUES ($sessionId, $source, $text, $artifactPath, $createdAt);
            """;
        command.Parameters.AddWithValue("$sessionId", sessionId);
        command.Parameters.AddWithValue("$source", SessionStateCodec.ToStorageValue(source));
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$artifactPath", (object?)artifactPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SessionEvent>> GetEventsAsync(long sessionId, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT event_id, session_id, source, text, artifact_path, created_at
            FROM events
            WHERE session_id = $sessionId
            ORDER BY event_id ASC;
            """;
        command.Parameters.AddWithValue("$sessionId", sessionId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var events = new List<SessionEvent>();
        while (await reader.ReadAsync(cancellationToken))
        {
            events.Add(new SessionEvent(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                DateTimeOffset.Parse(reader.GetString(5))));
        }

        return events;
    }

    public async Task<bool> TryAcquireRepoLockAsync(string repoPath, long sessionId, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO locks (repo_path, session_id, lock_acquired_at)
            VALUES ($repoPath, $sessionId, $lockAcquiredAt)
            ON CONFLICT(repo_path) DO NOTHING;
            SELECT changes();
            """;
        command.Parameters.AddWithValue("$repoPath", repoPath);
        command.Parameters.AddWithValue("$sessionId", sessionId);
        command.Parameters.AddWithValue("$lockAcquiredAt", DateTimeOffset.UtcNow.ToString("O"));
        var changes = (long)(await command.ExecuteScalarAsync(cancellationToken))!;
        return changes > 0;
    }

    public async Task ReleaseRepoLockAsync(string repoPath, long sessionId, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM locks WHERE repo_path = $repoPath AND session_id = $sessionId;";
        command.Parameters.AddWithValue("$repoPath", repoPath);
        command.Parameters.AddWithValue("$sessionId", sessionId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static BridgeSession MapSession(SqliteDataReader reader)
    {
        return new BridgeSession(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetString(4),
            reader.GetString(5),
            SessionStateCodec.ParseChatMode(reader.GetString(6)),
            (SessionStatus)reader.GetInt32(7),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetString(9),
            DateTimeOffset.Parse(reader.GetString(10)),
            reader.IsDBNull(11) ? null : DateTimeOffset.Parse(reader.GetString(11)),
            reader.IsDBNull(12) ? null : DateTimeOffset.Parse(reader.GetString(12)));
    }

    private static async Task<int> GetSchemaVersionAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32((long)(await command.ExecuteScalarAsync(cancellationToken))!);
    }

    private static async Task SetSchemaVersionAsync(SqliteConnection connection, int version, CancellationToken cancellationToken)
    {
        var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA user_version = {version};";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ApplyInitialSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var command = connection.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE IF NOT EXISTS chats (
                telegram_chat_id INTEGER PRIMARY KEY,
                allowed_user_id INTEGER NOT NULL,
                mode TEXT NOT NULL,
                active_repo TEXT NOT NULL,
                codex_session_id TEXT NULL,
                sandbox_mode TEXT NULL,
                created_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS sessions (
                session_id INTEGER PRIMARY KEY AUTOINCREMENT,
                telegram_chat_id INTEGER NOT NULL,
                telegram_message_id INTEGER NOT NULL,
                telegram_user_id INTEGER NOT NULL,
                prompt TEXT NOT NULL,
                repo_path TEXT NOT NULL,
                mode TEXT NOT NULL,
                status INTEGER NOT NULL,
                summary TEXT NULL,
                working_directory TEXT NULL,
                created_at TEXT NOT NULL,
                started_at TEXT NULL,
                ended_at TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS events (
                event_id INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id INTEGER NOT NULL,
                source TEXT NOT NULL,
                text TEXT NOT NULL,
                artifact_path TEXT NULL,
                created_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS locks (
                repo_path TEXT PRIMARY KEY,
                session_id INTEGER NOT NULL,
                lock_acquired_at TEXT NOT NULL
            );
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureChatsColumnAsync(SqliteConnection connection, string columnName, string columnDefinition, CancellationToken cancellationToken)
    {
        var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA table_info(chats);";

        await using var reader = await pragma.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        await reader.CloseAsync();

        var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE chats ADD COLUMN {columnName} {columnDefinition};";
        await alter.ExecuteNonQueryAsync(cancellationToken);
    }
}
