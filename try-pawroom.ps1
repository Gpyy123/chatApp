param([switch] $TwoClients, [switch] $PassThru, [switch] $Friends)

$ErrorActionPreference = 'Stop'
$client = Join-Path $PSScriptRoot 'dist\Pawroom.exe'
if (!(Test-Path -LiteralPath $client)) { & (Join-Path $PSScriptRoot 'build.ps1') }
$testPort = 8765
$serverUrl = "http://127.0.0.1:$testPort"

function Test-Relay {
    try {
        $health = Invoke-RestMethod -Uri "$serverUrl/health" -TimeoutSec 1
    } catch {
        return $false
    }
    if ($health.ok -ne $true -or $health.app -ne 'pawroom') { return $false }
    if ($health.profiles -ne $true) {
        throw 'An older Pawroom relay is running on port 8765. Close it, then run Try-Pawroom again.'
    }
    if ($Friends -and $health.friends -ne $true) {
        throw 'This Pawroom relay does not support friends. Close it, then run Try-Pawroom again.'
    }
    return $true
}

if (!(Test-Relay)) {
    $nodeCommand = Get-Command node.exe -ErrorAction SilentlyContinue
    $nodeExe = if ($nodeCommand) { $nodeCommand.Source } else {
        Join-Path $env:USERPROFILE '.cache\codex-runtimes\codex-primary-runtime\dependencies\node\bin\node.exe'
    }
    if (!(Test-Path -LiteralPath $nodeExe)) {
        throw 'Install Node.js 18.13+ or start the relay on port 8765 before trying multiplayer.'
    }
    $env:PAWROOM_HOST = '127.0.0.1'
    $env:PORT = "$testPort"
    $env:PAWROOM_SOCIAL_FILE = ':memory:'
    $serverSource = Join-Path $PSScriptRoot 'relay\server.mjs'
    $relayProcess = Start-Process -FilePath $nodeExe -ArgumentList ('"{0}"' -f $serverSource) -WindowStyle Hidden -PassThru
    $deadline = [DateTime]::UtcNow.AddSeconds(6)
    while (!(Test-Relay)) {
        if ($relayProcess.HasExited -or [DateTime]::UtcNow -ge $deadline) {
            throw 'The relay did not start. Check whether port 8765 is already in use.'
        }
        Start-Sleep -Milliseconds 150
    }
    if ($PassThru) { $relayProcess }
}

$mode = if ($Friends) { '--friend-test' } else { '--server' }
Start-Process -FilePath $client -ArgumentList @($mode, $serverUrl) -PassThru:$PassThru
if ($TwoClients -or $Friends) { Start-Process -FilePath $client -ArgumentList @($mode, $serverUrl) -PassThru:$PassThru }
