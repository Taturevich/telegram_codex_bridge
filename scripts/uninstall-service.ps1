#Requires -RunAsAdministrator
[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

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

$defaultServiceName = "TelegramCodexBridge"
$serviceName = Read-Value -Prompt "Service name to remove" -Default $defaultServiceName

$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if (-not $service) {
    Write-Host "Service '$serviceName' was not found." -ForegroundColor Yellow
}
else {
    if ($service.Status -ne [System.ServiceProcess.ServiceControllerStatus]::Stopped) {
        Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
    }

    & sc.exe delete $serviceName | Out-Null
    Wait-ForServiceDeletion -ServiceName $serviceName
    Write-Host "Service '$serviceName' removed." -ForegroundColor Green
}

$removeSecret = Read-Value -Prompt "Remove machine secret Bridge__Telegram__BotToken? (y/n)" -Default "n"
if ($removeSecret -eq "y") {
    [Environment]::SetEnvironmentVariable("Bridge__Telegram__BotToken", $null, [EnvironmentVariableTarget]::Machine)
    Write-Host "Machine secret removed." -ForegroundColor Green
}
