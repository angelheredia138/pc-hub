<#
.SYNOPSIS
    Publishes the PC Hub agent and registers it to start at logon.

.DESCRIPTION
    0. Moves an install from the agent's old name (task DiscordAgent and
       %LOCALAPPDATA%\DiscordAgent) to the new one, keeping the Discord grant.
    1. Publishes a self-contained single-file build to %LOCALAPPDATA%\PcHubAgent\bin.
    2. Copies appsettings.Local.json (client secret, Pi URL, agent token) next to it.
    3. Puts the voice models in %LOCALAPPDATA%\PcHubAgent\voice (listening for "Bobo"):
       those in -VoiceModels, and GamingAutomation's Whisper model if none is there yet.
       Without them the agent runs, with listening off and the hub saying why.
    4. Runs --authorize if there is no stored Discord grant yet (approve the dialog in Discord).
    5. Registers a Scheduled Task that starts the agent at logon, as you, restarting on failure.

    Deliberately NOT a Windows Service: services run as LocalSystem in session 0, and
    Discord's IPC pipe belongs to your interactive session. A service cannot open it.

    Run from a normal (non-elevated) PowerShell, as the Windows user who runs Discord.

.PARAMETER Uninstall
    Stops the agent, removes the Scheduled Task and the published binaries. The stored
    grant and logs in %LOCALAPPDATA%\PcHubAgent are kept unless -Purge is also given.

.PARAMETER VoiceModels
    A folder holding the wake word's models (bobo.onnx, melspectrogram.onnx,
    embedding_model.onnx) and optionally ggml-base.en.bin: every .onnx and .bin in it is
    copied to %LOCALAPPDATA%\PcHubAgent\voice. Only needed when they change.

.PARAMETER Purge
    With -Uninstall, also deletes the stored grant, key ring and logs.

.EXAMPLE
    .\install-agent.ps1
.EXAMPLE
    .\install-agent.ps1 -VoiceModels C:\path\to\bobo-models
.EXAMPLE
    .\install-agent.ps1 -Uninstall -Purge
#>
[CmdletBinding()]
param(
    [switch]$Uninstall,
    [switch]$Purge,
    [string]$VoiceModels
)

$ErrorActionPreference = 'Stop'

$TaskName   = 'PcHubAgent'
$DataDir    = Join-Path $env:LOCALAPPDATA 'PcHubAgent'
$BinDir     = Join-Path $DataDir 'bin'
$Exe        = Join-Path $BinDir 'PcHubAgent.exe'
$ProjectDir = Join-Path $PSScriptRoot '..\src\PcHubAgent' | Resolve-Path

# The agent was called DiscordAgent until 2026-12-05.
$OldTaskName = 'DiscordAgent'
$OldDataDir  = Join-Path $env:LOCALAPPDATA 'DiscordAgent'
$LocalConfig = Join-Path $ProjectDir 'appsettings.Local.json'

function Stop-Agent {
    foreach ($name in $TaskName, $OldTaskName) {
        Stop-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue
        Get-Process -Name $name -ErrorAction SilentlyContinue | Stop-Process -Force
        # The exe stays locked until the process has fully exited; publishing over it
        # (or moving its folder) before then fails with "being used by another process".
        Get-Process -Name $name -ErrorAction SilentlyContinue | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue
    }
}

# Moves an install from the old name: drops the old task and old binaries, and moves
# the data folder (Discord grant, key ring, logs) so no new authorization is needed.
function Move-OldInstall {
    if (Get-ScheduledTask -TaskName $OldTaskName -ErrorAction SilentlyContinue) {
        Write-Host "==> Removing the old '$OldTaskName' task"
        Unregister-ScheduledTask -TaskName $OldTaskName -Confirm:$false
    }
    if ((Test-Path $OldDataDir) -and -not (Test-Path $DataDir)) {
        Write-Host "==> Moving $OldDataDir to $DataDir"
        $oldBin = Join-Path $OldDataDir 'bin'
        if (Test-Path $oldBin) { Remove-Item -Recurse -Force $oldBin }
        Move-Item $OldDataDir $DataDir
    }
}

if ($Uninstall) {
    Stop-Agent
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $OldTaskName -Confirm:$false -ErrorAction SilentlyContinue
    if (Test-Path $BinDir) { Remove-Item -Recurse -Force $BinDir }
    if ($Purge -and (Test-Path $DataDir)) { Remove-Item -Recurse -Force $DataDir }
    Write-Host "PC Hub agent uninstalled$(if ($Purge) { ' and purged' })."
    return
}

if (-not (Test-Path $LocalConfig)) {
    throw "Missing $LocalConfig. Create it with Discord:ClientId, Discord:ClientSecret, Pi:Url and Pi:AgentToken (see appsettings.json)."
}

Write-Host '==> Stopping any running agent'
Stop-Agent
Move-OldInstall

Write-Host "==> Publishing to $BinDir"
# Retried: right after the agent exits, its exe can stay locked for a few seconds
# (an antivirus scan, seen 2026-12-02), and the publish fails to overwrite it.
for ($attempt = 1; $attempt -le 3; $attempt++) {
    dotnet publish $ProjectDir -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $BinDir --nologo -v quiet
    if ($LASTEXITCODE -eq 0) { break }
    if ($attempt -lt 3) {
        Write-Host "==> Publish failed (the exe may still be locked); retrying in 5 s"
        Start-Sleep -Seconds 5
    }
}
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

Copy-Item $LocalConfig (Join-Path $BinDir 'appsettings.Local.json') -Force

# The voice models: kept out of git (the trained wake word) and out of bin (an
# uninstall keeps them, like the grant).
$VoiceDir = Join-Path $DataDir 'voice'
New-Item -ItemType Directory -Force $VoiceDir | Out-Null
if ($VoiceModels) {
    Write-Host "==> Copying voice models from $VoiceModels"
    Get-ChildItem $VoiceModels -File | Where-Object { $_.Extension -in '.onnx', '.bin' } |
        Copy-Item -Destination $VoiceDir -Force
}
$Whisper = Join-Path $VoiceDir 'ggml-base.en.bin'
$GamingWhisper = Join-Path $env:USERPROFILE 'GamingAutomation\tools\whisper\models\ggml-base.en.bin'
if (-not (Test-Path $Whisper) -and (Test-Path $GamingWhisper)) {
    Write-Host '==> Copying the Whisper model from GamingAutomation'
    Copy-Item $GamingWhisper $Whisper
}
$missing = 'bobo.onnx', 'melspectrogram.onnx', 'embedding_model.onnx', 'ggml-base.en.bin' |
    Where-Object { -not (Test-Path (Join-Path $VoiceDir $_)) }
if ($missing) {
    Write-Warning "Listening for 'Bobo' stays off until $VoiceDir has: $($missing -join ', '). Rerun with -VoiceModels <folder>."
}

# Bobo's spoken voice: Piper and the Ryan voice, downloaded once and checked against pinned hashes.
$PiperDir = Join-Path $DataDir 'piper'
$PiperDownloads = @(
    @{ Name = 'piper_windows_amd64.zip'; Url = 'https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip'; Sha = 'f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea' },
    @{ Name = 'en_US-ryan-medium.onnx'; Url = 'https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/en/en_US/ryan/medium/en_US-ryan-medium.onnx'; Sha = 'abf4c274862564ed647ba0d2c47f8ee7c9b717d27bdad9219100eb310db4047a' },
    @{ Name = 'en_US-ryan-medium.onnx.json'; Url = 'https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/en/en_US/ryan/medium/en_US-ryan-medium.onnx.json'; Sha = '44034c056cb15681b2ad494307c7f3f2e4499d1253c700c711fa0a4607ffe78d' }
)
if (-not (Test-Path (Join-Path $PiperDir 'piper.exe')) -or -not (Test-Path (Join-Path $PiperDir 'en_US-ryan-medium.onnx.json'))) {
    Write-Host "==> Downloading Bobo's voice (Piper + Ryan, ~85 MB)"
    New-Item -ItemType Directory -Force $PiperDir | Out-Null
    try {
        foreach ($d in $PiperDownloads) {
            $file = Join-Path $PiperDir $d.Name
            if (-not (Test-Path $file) -or (Get-FileHash $file -Algorithm SHA256).Hash.ToLower() -ne $d.Sha) {
                Invoke-WebRequest -Uri $d.Url -OutFile $file -UseBasicParsing
            }
            if ((Get-FileHash $file -Algorithm SHA256).Hash.ToLower() -ne $d.Sha) {
                Remove-Item $file -Force
                throw "$($d.Name) didn't match its pinned SHA-256."
            }
        }
        $zip = Join-Path $PiperDir 'piper_windows_amd64.zip'
        $unzipped = Join-Path $PiperDir 'unzipped'
        Expand-Archive $zip -DestinationPath $unzipped -Force
        Copy-Item (Join-Path $unzipped 'piper\*') $PiperDir -Recurse -Force
        Remove-Item $unzipped -Recurse -Force
    }
    catch {
        Write-Warning "Bobo stays silent (captions only): $($_.Exception.Message)"
    }
}

if (-not (Test-Path (Join-Path $DataDir 'token.dat'))) {
    Write-Host '==> No stored Discord grant: authorizing. Approve the dialog in Discord.'
    # Piping forces PowerShell to wait for the windowless exe and shows its output.
    & $Exe --authorize | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Authorization failed (exit code $LASTEXITCODE)." }
}

Write-Host "==> Registering Scheduled Task '$TaskName'"
$action    = New-ScheduledTaskAction -Execute $Exe -WorkingDirectory $BinDir
$trigger   = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
$principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
$settings  = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) `
    -MultipleInstances IgnoreNew -StartWhenAvailable

Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal `
    -Settings $settings -Description 'Connects this PC to the PC Hub (Discord, audio, media, display, power).' -Force | Out-Null

Start-ScheduledTask -TaskName $TaskName
Start-Sleep -Seconds 3

$running = Get-Process -Name PcHubAgent -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "==> Agent running (pid $($running.Id)). Logs: $(Join-Path $DataDir 'logs')"
} else {
    Write-Warning "The task was registered but the agent is not running. Check $(Join-Path $DataDir 'logs')."
}
