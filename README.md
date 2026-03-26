# Telegram Codex Bridge

Telegram is the single control surface. This .NET 10 worker polls a Telegram bot, stores state in SQLite, launches local Codex CLI runs, and sends compact status updates back to the same chat.

## Commands

- Plain text starts a session immediately in the current mode and repo.
- `/ask <prompt>` is an explicit alias for the same behavior.
- `/status` shows the latest session status.
- `/cancel` requests cancellation for the latest running session.
- `/cwd <path>` changes the active repo, limited to the configured allowlist.
- `/mode <plan|edit|read>` changes the default Codex mode.
- `/diff` shows the latest captured diff-style summary.

## Configuration

Set these values in `appsettings.json` or environment variables:

- `Bridge:Telegram:BotToken`
- `Bridge:Telegram:AllowedChatId`
- `Bridge:Telegram:AllowedUserId`
- `Bridge:Codex:ExecutablePath`
- `Bridge:Codex:WorkingDirectory`
- `Bridge:Codex:AllowedRepositories`
- `Bridge:Codex:SandboxMode`

For a Windows service deployment:

- checked-in defaults stay in [TelegramCodexBridge/appsettings.json](/C:/Users/Ivan_Taturevich/RiderProjects/telegram_codex_bridge/TelegramCodexBridge/appsettings.json)
- machine-specific config is loaded from `%ProgramData%\TelegramCodexBridge\appsettings.json`
- the Telegram bot token should be provided through the machine environment variable `Bridge__Telegram__BotToken`

Machine environment variables persist while the service is stopped, across reboots, and while the machine is powered off. The service must be restarted after changing them.

## Run

```powershell
$env:DOTNET_CLI_HOME="$PWD\\.dotnet"
dotnet restore .\telegram_codex_bridge.slnx
dotnet run --project .\TelegramCodexBridge\TelegramCodexBridge.csproj
```

## Windows Service Install

Run:

```cmd
install-service.cmd
```

The installer:

- prompts for all required service settings
- publishes the app into `%ProgramFiles%\TelegramCodexBridge` by default
- writes machine config to `%ProgramData%\TelegramCodexBridge\appsettings.json`
- stores the bot token in the machine environment variable `Bridge__Telegram__BotToken`
- registers the app as a Windows service and starts it

The default recommended service account is the current Windows user, because `codex.cmd` and repository paths are often under the user profile.

To remove the service:

```cmd
uninstall-service.cmd
```
