param([string] $SmokeTestSource)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework compiler was not found.' }

$outputPath = Join-Path $PSScriptRoot 'dist'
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
$resources = @("/resource:$($clientPath)\Panel.xaml,Panel.xaml", "/resource:$($clientPath)\Chat.xaml,Chat.xaml", "/resource:$iconPath,pawroom.ico")
$resources += Get-ChildItem -LiteralPath $assetsPath -Filter '*.png' | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" }
$sources = Get-ChildItem -LiteralPath $clientPath -Filter '*.cs' | ForEach-Object { $_.FullName }

if ($SmokeTestSource) {
    $testExe = Join-Path $outputPath 'Pawroom.Smoke.exe'
    & $compiler @common /target:exe /main:Pawroom.SmokeTest "/out:$testExe" @references @resources @sources $SmokeTestSource
    if ($LASTEXITCODE -ne 0) { throw "Smoke test build failed ($LASTEXITCODE)." }
    return
}

& $compiler @common /target:winexe "/out:$clientExe" "/win32manifest:$clientPath\app.manifest" @references @resources @sources
if ($LASTEXITCODE -ne 0) { throw "Client build failed ($LASTEXITCODE)." }

$installer = Join-Path $outputPath 'Pawroom-Setup.exe'
$installerSource = Join-Path $PSScriptRoot 'tools\Installer.cs'
& $compiler @common /target:winexe "/out:$installer" "/reference:$framework\System.Windows.Forms.dll" "/resource:$clientExe,Pawroom.exe" $installerSource
if ($LASTEXITCODE -ne 0) { throw "Installer build failed ($LASTEXITCODE)." }

Write-Host "Built $clientExe"
Write-Host "Built $installer"
