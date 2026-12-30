param(
    [string] $SmokeTestSource,
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [string] $Version
)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework compiler was not found.' }

$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$releaseManifest = Join-Path $PSScriptRoot '.pawroom-tools\updates\latest.json'
if (!$Version) {
    $Version = if (Test-Path -LiteralPath $releaseManifest) {
        (Get-Content -Raw -LiteralPath $releaseManifest | ConvertFrom-Json).version
    } else { (Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'release-version.txt')).Trim() }
}
if ($Version -notmatch '^(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})$' -or
    ($Version.Split('.') | Where-Object { [int]$_ -ge 65535 })) { throw 'Invalid release version.' }
$assetsPath = Join-Path $PSScriptRoot 'assets'
$clientPath = Join-Path $PSScriptRoot 'client'
$iconPath = Join-Path $assetsPath 'pawroom.ico'
$clientExe = Join-Path $outputPath 'Pawroom.exe'
New-Item -ItemType Directory -Path $outputPath -Force | Out-Null

$common = @('/nologo', '/optimize+', '/codepage:65001', '/platform:anycpu', "/win32icon:$iconPath")
$references = @(
    'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Net.Http.dll',
    'System.Web.Extensions.dll', 'System.Xaml.dll', 'WPF\WindowsBase.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll'
) | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$resources = Get-ChildItem -LiteralPath $clientPath -Filter '*.xaml' | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" }
$resources = @($resources) + "/resource:$iconPath,pawroom.ico"
$resources += Get-ChildItem -LiteralPath $assetsPath -Filter '*.png' | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" }
$publicKey = Join-Path $PSScriptRoot 'tools\update-public-key.xml'
if (Test-Path -LiteralPath $publicKey) { $resources += "/resource:$publicKey,update-public-key.xml" }
$sources = Get-ChildItem -LiteralPath $clientPath -Filter '*.cs' | ForEach-Object { $_.FullName }

$versionSource = [IO.Path]::Combine([IO.Path]::GetTempPath(), "pawroom-version-$([guid]::NewGuid().ToString('N')).cs")
try {
    @"
[assembly: System.Reflection.AssemblyVersion("$Version.0")]
[assembly: System.Reflection.AssemblyFileVersion("$Version.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("$Version")]
"@ | Set-Content -LiteralPath $versionSource -Encoding ASCII
    if ($SmokeTestSource) {
        $testExe = Join-Path $outputPath 'Pawroom.Smoke.exe'
        & $compiler @common /target:exe /main:Pawroom.SmokeTest "/out:$testExe" @references @resources @sources $versionSource $SmokeTestSource
        if ($LASTEXITCODE -ne 0) { throw "Smoke test build failed ($LASTEXITCODE)." }
        return
    }

    & $compiler @common /target:winexe "/out:$clientExe" "/win32manifest:$clientPath\app.manifest" @references @resources @sources $versionSource
    if ($LASTEXITCODE -ne 0) { throw "Client build failed ($LASTEXITCODE)." }

    $installer = Join-Path $outputPath 'Pawroom-Setup.exe'
    $installerSource = Join-Path $PSScriptRoot 'tools\Installer.cs'
    & $compiler @common /target:winexe "/out:$installer" "/reference:$framework\System.Windows.Forms.dll" "/resource:$clientExe,Pawroom.exe" $installerSource $versionSource
    if ($LASTEXITCODE -ne 0) { throw "Installer build failed ($LASTEXITCODE)." }
    Write-Host "Built $clientExe ($Version)"
    Write-Host "Built $installer ($Version)"
} finally {
    if (Test-Path -LiteralPath $versionSource) { Remove-Item -LiteralPath $versionSource }
}
