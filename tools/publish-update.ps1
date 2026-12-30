param([switch] $InitializeSigning, [string] $ReleaseDirectory, [switch] $KeepDist)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$localTools = Join-Path $project '.pawroom-tools'
$keyPath = Join-Path $localTools 'update-signing.dpapi'
$publicPath = Join-Path $PSScriptRoot 'update-public-key.xml'
$destination = if ($ReleaseDirectory) {
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReleaseDirectory)
} else { Join-Path $localTools 'updates' }
$manifestPath = Join-Path $destination 'latest.json'
Add-Type -AssemblyName System.Security

function Write-Replace([string] $target, [byte[]] $bytes) {
    $temp = "$target.$([guid]::NewGuid().ToString('N')).temp"
    [IO.File]::WriteAllBytes($temp, $bytes)
    try {
        if ([IO.File]::Exists($target)) {
            $backup = "$temp.bak"
            [IO.File]::Replace($temp, $target, $backup)
            [IO.File]::Delete($backup)
        } else { [IO.File]::Move($temp, $target) }
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
    }
}

$none = [byte[]]$null
$scope = [Security.Cryptography.DataProtectionScope]::CurrentUser
$rsa = New-Object Security.Cryptography.RSACryptoServiceProvider -ArgumentList 3072
$rsa.PersistKeyInCsp = $false
try {
    if ($InitializeSigning) {
        if ((Test-Path -LiteralPath $keyPath) -or (Test-Path -LiteralPath $publicPath)) {
            throw 'The update signing identity already exists. Do not overwrite it.'
        }
        $null = New-Item -ItemType Directory -Path $localTools -Force
        $secret = [Text.Encoding]::UTF8.GetBytes($rsa.ToXmlString($true))
        try { Write-Replace $keyPath ([Security.Cryptography.ProtectedData]::Protect($secret, $none, $scope)) }
        finally { [Array]::Clear($secret, 0, $secret.Length) }
        Write-Replace $publicPath ([Text.Encoding]::UTF8.GetBytes($rsa.ToXmlString($false)))
        Write-Host 'Created the local signing key and the client verification key.'
        return
    }
    if (!(Test-Path -LiteralPath $keyPath) -or !(Test-Path -LiteralPath $publicPath)) {
        throw 'The release signing key is missing. Publish from the original Windows account and workspace.'
    }
    $secret = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyPath), $none, $scope)
    try { $rsa.FromXmlString([Text.Encoding]::UTF8.GetString($secret)) }
    finally { [Array]::Clear($secret, 0, $secret.Length) }
    if ($rsa.ToXmlString($false) -cne [IO.File]::ReadAllText($publicPath).Trim()) {
        throw 'The signing key does not match the public key embedded in clients.'
    }

    $base = [version](Get-Content -Raw -LiteralPath (Join-Path $project 'release-version.txt')).Trim()
    $version = $base
    if (Test-Path -LiteralPath $manifestPath) {
        $last = [version](Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json).version
        if ($last -ge $base) {
            if ($last.Build -ge 65534) { throw 'Increase the base release version before publishing again.' }
            $version = New-Object version -ArgumentList $last.Major, $last.Minor, ($last.Build + 1)
        }
    }
    $version = $version.ToString(3)
    $stage = Join-Path $localTools 'update-build'
    $null = New-Item -ItemType Directory -Path $destination -Force
    $assetPath = Join-Path $destination "Pawroom-Setup-$version.exe"
    if (Test-Path -LiteralPath $assetPath) { throw "Release $version already exists. The published installer must be immutable." }
    & (Join-Path $project 'build.ps1') -Version $version -OutputDirectory $stage
    $installer = Join-Path $stage 'Pawroom-Setup.exe'
    $bytes = [IO.File]::ReadAllBytes($installer)
    if ($bytes.Length -lt 1024 -or $bytes.Length -gt 20971520) { throw 'Installer size is out of bounds.' }
    $hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
    $canonical = [Text.Encoding]::ASCII.GetBytes("Pawroom/Update/1`n$version`n$($bytes.Length)`n$hash`n")
    $signature = [Convert]::ToBase64String($rsa.SignData($canonical, 'SHA256'))
    $manifest = @{ version = $version; size = $bytes.Length; sha256 = $hash; signature = $signature } | ConvertTo-Json -Compress
    try {
        if (!$KeepDist) {
            $distribution = Join-Path $project 'dist'
            $null = New-Item -ItemType Directory -Path $distribution -Force
            Write-Replace (Join-Path $distribution 'Pawroom.exe') ([IO.File]::ReadAllBytes((Join-Path $stage 'Pawroom.exe')))
            Write-Replace (Join-Path $distribution 'Pawroom-Setup.exe') $bytes
        }
        Write-Replace $assetPath $bytes
        try { Write-Replace $manifestPath ([Text.Encoding]::UTF8.GetBytes($manifest)) }
        catch { [IO.File]::Delete($assetPath); throw }
    } finally {
        foreach ($artifact in 'Pawroom.exe', 'Pawroom-Setup.exe') {
            [IO.File]::Delete((Join-Path $stage $artifact))
        }
    }
    Write-Host "Published $version for in-app updates."
} finally { $rsa.Dispose() }
