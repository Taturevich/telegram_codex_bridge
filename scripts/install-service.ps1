#Requires -RunAsAdministrator
[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptRoot
$projectPath = Join-Path $repoRoot "TelegramCodexBridge\TelegramCodexBridge.csproj"
$defaultServiceName = "TelegramCodexBridge"
$defaultInstallDir = Join-Path $env:ProgramFiles $defaultServiceName
$defaultConfigDir = Join-Path $env:ProgramData $defaultServiceName
$defaultConfigPath = Join-Path $defaultConfigDir "appsettings.json"

function Read-Value {
    param(
        [string]$Prompt,
        [string]$Default = ""
    )

    $suffix = if ([string]::IsNullOrWhiteSpace($Default)) { "" } else { " [$Default]" }
    $value = Read-Host "$Prompt$suffix"
    if ([string]::IsNullOrWhiteSpace($value)) {
        return $Default
    }

    return $value.Trim()
}

function Read-RequiredValue {
    param([string]$Prompt, [string]$Default = "")

    while ($true) {
        $value = Read-Value -Prompt $Prompt -Default $Default
        if (-not [string]::IsNullOrWhiteSpace($value)) {
            return $value
        }

        Write-Host "A value is required." -ForegroundColor Yellow
    }
}

function Read-Choice {
    param(
        [string]$Prompt,
        [string[]]$Choices,
        [string]$Default
    )

    while ($true) {
        $value = Read-Value -Prompt "$Prompt ($($Choices -join '/'))" -Default $Default
        if ($Choices -contains $value) {
            return $value
        }

        Write-Host "Choose one of: $($Choices -join ', ')." -ForegroundColor Yellow
    }
}

function Read-SecretText {
    param([string]$Prompt)

    $secure = Read-Host $Prompt -AsSecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try {
        return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
    }
    finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    }
}

function Wait-ForServiceDeletion {
    param([string]$ServiceName)

    for ($i = 0; $i -lt 30; $i++) {
        if (-not (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue)) {
            return
        }

        Start-Sleep -Seconds 1
    }

    throw "Timed out waiting for service '$ServiceName' to be removed."
}

Write-Host "Installing Telegram Codex Bridge as a Windows service." -ForegroundColor Cyan

$serviceName = Read-RequiredValue -Prompt "Service name" -Default $defaultServiceName
$installDir = Read-RequiredValue -Prompt "Install directory" -Default $defaultInstallDir
$configDir = Read-RequiredValue -Prompt "Config directory" -Default $defaultConfigDir
$configPath = Join-Path $configDir "appsettings.json"

$botToken = Read-SecretText -Prompt "Telegram bot token"
if ([string]::IsNullOrWhiteSpace($botToken)) {
    throw "Telegram bot token is required."
}

$allowedChatId = Read-RequiredValue -Prompt "Allowed Telegram chat id"
$allowedUserId = Read-RequiredValue -Prompt "Allowed Telegram user id"
$codexExecutablePath = Read-RequiredValue -Prompt "Codex executable path"
$workingDirectory = Read-RequiredValue -Prompt "Working directory"
$allowedRepositoriesRaw = Read-RequiredValue -Prompt "Allowed repositories (comma-separated)" -Default $workingDirectory
$databasePathInput = Read-Value -Prompt "SQLite database path" -Default (Join-Path $configDir "bridge.db")
$pollingTimeout = Read-RequiredValue -Prompt "Polling timeout seconds" -Default "30"
$messageChunkSize = Read-RequiredValue -Prompt "Telegram message chunk size" -Default "3500"
$progressInterval = Read-RequiredValue -Prompt "Progress update interval seconds" -Default "15"
$maxRuntimeMinutes = Read-RequiredValue -Prompt "Codex max runtime minutes" -Default "30"
$sandboxMode = Read-Choice -Prompt "Default edit sandbox mode" -Choices @("workspace-write", "danger-full-access", "read-only") -Default "workspace-write"

$serviceAccountMode = Read-Choice -Prompt "Service account" -Choices @("current-user", "LocalSystem") -Default "current-user"
$credential = $null
if ($serviceAccountMode -eq "current-user") {
    $currentUser = "$env:USERDOMAIN\$env:USERNAME"
    $serviceUser = Read-RequiredValue -Prompt "Service logon account" -Default $currentUser
    $servicePassword = Read-Host "Password for $serviceUser" -AsSecureString
    $credential = New-Object System.Management.Automation.PSCredential($serviceUser, $servicePassword)
}

$allowedRepositories = $allowedRepositoriesRaw.Split(",", [System.StringSplitOptions]::RemoveEmptyEntries) |
    ForEach-Object { $_.Trim() } |
    Where-Object { $_ }

if ($allowedRepositories.Count -eq 0) {
    throw "At least one allowed repository is required."
}

New-Item -ItemType Directory -Path $installDir -Force | Out-Null
New-Item -ItemType Directory -Path $configDir -Force | Out-Null

Write-Host "Publishing application..." -ForegroundColor Cyan
$publishArgs = @(
    "publish",
    $projectPath,
    "-c", "Release",
    "-o", $installDir
)
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed."
}

$databasePath = if ([System.IO.Path]::IsPathRooted($databasePathInput)) {
    $databasePathInput
} else {
    Join-Path $configDir $databasePathInput
}

$config = [ordered]@{
    Bridge = [ordered]@{
        Telegram = [ordered]@{
            BotToken = ""
            AllowedChatId = [int64]$allowedChatId
            AllowedUserId = [int64]$allowedUserId
            PollingTimeoutSeconds = [int]$pollingTimeout
            MessageChunkSize = [int]$messageChunkSize
            ProgressUpdateIntervalSeconds = [int]$progressInterval
        }
        Codex = [ordered]@{
            ExecutablePath = $codexExecutablePath
            WorkingDirectory = $workingDirectory
            AllowedRepositories = @($allowedRepositories)
            BaseArguments = @()
            SandboxMode = $sandboxMode
            MaxRuntimeMinutes = [int]$maxRuntimeMinutes
        }
        Storage = [ordered]@{
            DatabasePath = $databasePath
        }
    }
}

$config | ConvertTo-Json -Depth 10 | Set-Content -Path $configPath -Encoding UTF8
[Environment]::SetEnvironmentVariable("Bridge__Telegram__BotToken", $botToken, [EnvironmentVariableTarget]::Machine)

$serviceExePath = Join-Path $installDir "TelegramCodexBridge.exe"
if (-not (Test-Path $serviceExePath)) {
    throw "Published service executable not found at $serviceExePath"
}

$existingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($existingService) {
    Write-Host "Replacing existing service '$serviceName'..." -ForegroundColor Yellow
    if ($existingService.Status -ne [System.ServiceProcess.ServiceControllerStatus]::Stopped) {
        Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
    }

    & sc.exe delete $serviceName | Out-Null
    Wait-ForServiceDeletion -ServiceName $serviceName
}

Write-Host "Registering service..." -ForegroundColor Cyan
if ($credential) {
    New-Service -Name $serviceName -BinaryPathName "`"$serviceExePath`"" -DisplayName $serviceName -StartupType Automatic -Credential $credential | Out-Null
}
else {
    New-Service -Name $serviceName -BinaryPathName "`"$serviceExePath`"" -DisplayName $serviceName -StartupType Automatic | Out-Null
}

& sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/5000/restart/5000 | Out-Null
& sc.exe description $serviceName "Telegram Codex Bridge Windows service" | Out-Null

Start-Service -Name $serviceName

Write-Host ""
Write-Host "Service installed successfully." -ForegroundColor Green
Write-Host "Service name: $serviceName"
Write-Host "Install dir : $installDir"
Write-Host "Config file  : $configPath"
Write-Host "Secret var   : Bridge__Telegram__BotToken (Machine scope)"
