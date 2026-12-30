param([switch] $Tailscale, [switch] $LegacyRoom)

$ErrorActionPreference = 'Stop'

function Wait-Until($Seconds, $Check) {
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    do {
        $value = & $Check
        if ($value) { return $value }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
}

$nodeCommand = Get-Command node.exe -ErrorAction SilentlyContinue
$nodeExe = if ($nodeCommand) { $nodeCommand.Source } else {
    Join-Path $env:USERPROFILE '.cache\codex-runtimes\codex-primary-runtime\dependencies\node\bin\node.exe'
}
if (!(Test-Path -LiteralPath $nodeExe)) {
    throw '这台开房电脑需要先安装 Node.js 18.13 或更高版本。朋友只需要安装桌宠。'
}
$client = Join-Path $PSScriptRoot 'dist\Pawroom.exe'
if (!(Test-Path -LiteralPath $client)) { & (Join-Path $PSScriptRoot 'build.ps1') }
$tools = Join-Path $PSScriptRoot '.pawroom-tools'
$null = New-Item -ItemType Directory -Path $tools -Force
$friends = $Tailscale -and !$LegacyRoom
$tunnel = Join-Path $PSScriptRoot 'cloudflared.exe'

function Get-TailscalePort($serveConfig) {
    $usedPorts = @($serveConfig.TCP.PSObject.Properties.Name)
    foreach ($foreground in $serveConfig.Foreground.PSObject.Properties) {
        $usedPorts += @($foreground.Value.TCP.PSObject.Properties.Name)
    }
    foreach ($candidate in 443, 8443, 10000) {
        if ("$candidate" -notin $usedPorts) { return $candidate }
    }
    throw 'Tailscale 的三个公网端口已被其他服务占用，请先腾出一个端口。'
}

if ($Tailscale) {
    $tailscaleCommand = Get-Command tailscale.exe -ErrorAction SilentlyContinue
    $tunnel = if ($tailscaleCommand) { $tailscaleCommand.Source } else {
        Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe'
    }
    if (!(Test-Path -LiteralPath $tunnel)) {
        Write-Host '请先在这台电脑安装 Tailscale Windows 版并登录，再双击这个开房脚本。' -ForegroundColor Red
        exit 1
    }
    $statusJson = & $tunnel status --json
    if ($LASTEXITCODE -ne 0) {
        Write-Host '无法读取 Tailscale 状态。请从开始菜单打开 Tailscale 并登录。' -ForegroundColor Red
        exit 1
    }
    $status = $statusJson | Out-String | ConvertFrom-Json
    if ($status.BackendState -ne 'Running' -or $status.Self.DNSName -notmatch '^[a-z0-9.-]+\.ts\.net\.?$') {
        Write-Host '请先在 Tailscale 登录并连接。需要开启 MagicDNS 和 HTTPS。' -ForegroundColor Red
        exit 1
    }
    $serveJson = & $tunnel serve status --json
    if ($LASTEXITCODE -ne 0) { throw '无法读取 Tailscale 已用端口。' }
    $serveConfig = $serveJson | Out-String | ConvertFrom-Json
    $funnelPort = Get-TailscalePort $serveConfig
    $friendsPortFile = Join-Path $tools 'friends-port.txt'
    if ($friends -and (Test-Path -LiteralPath $friendsPortFile)) {
        $savedPort = (Get-Content -Raw -LiteralPath $friendsPortFile).Trim()
        if ($savedPort -notin '443', '8443', '10000') { throw '好友服务保存的端口无效。' }
        $used = @($serveConfig.TCP.PSObject.Properties.Name)
        foreach ($foreground in $serveConfig.Foreground.PSObject.Properties) {
            $used += @($foreground.Value.TCP.PSObject.Properties.Name)
        }
        if ($savedPort -in $used) { throw "好友服务端口 $savedPort 已被占用，请先关闭旧开房窗口或腾出该端口。" }
        $funnelPort = [int]$savedPort
    }
    $publicHost = $status.Self.DNSName.TrimEnd('.')
    $portSuffix = if ($funnelPort -eq 443) { '' } else { ":$funnelPort" }
} elseif (!(Test-Path -LiteralPath $tunnel)) {
    $installed = Get-Command cloudflared.exe -ErrorAction SilentlyContinue
    if ($installed) { $tunnel = $installed.Source }
    else {
        $arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
        $asset = switch ($arch) {
            'AMD64' { 'cloudflared-windows-amd64.exe' }
            'ARM64' { 'cloudflared-windows-arm64.exe' }
            'x86' { 'cloudflared-windows-386.exe' }
            default { throw '无法判断这台电脑的架构。请手动下载 Windows 版 cloudflared.exe，放到开房脚本旁边。' }
        }
        $tunnel = Join-Path $tools $asset
        if (!(Test-Path -LiteralPath $tunnel)) {
            Write-Host '第一次开房，正在从 Cloudflare 官方发布页下载联机组件…'
            $download = "$tunnel.$PID.part"
            try {
                & curl.exe --fail --silent --show-error --location --connect-timeout 10 --max-time 120 `
                    --output $download "https://github.com/cloudflare/cloudflared/releases/latest/download/$asset"
                if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $download)) {
                    throw '联机组件下载失败。请检查网络，或把下载好的 cloudflared.exe 放到开房脚本旁边。'
                }
                Move-Item -LiteralPath $download -Destination $tunnel -Force
            } finally {
                if (Test-Path -LiteralPath $download) { Remove-Item -LiteralPath $download }
            }
        }
    }
}

$session = Join-Path $tools "host-$PID"
$null = New-Item -ItemType Directory -Path $session -Force
$relayLog = Join-Path $session 'relay.log'
$tunnelLog = Join-Path $session 'tunnel.log'
$tunnelOutput = Join-Path $session 'tunnel-out.log'
$relay = $gateway = $app = $null

$exitCode = 0
try {
    if ($friends) { Write-Host '正在连接，成功后会自动打开桌宠的好友页…' }
    else { Write-Host '正在连接，成功后会自动打开桌宠并创建房间…' }
    $env:PAWROOM_HOST = '127.0.0.1'
    $env:PORT = '0'
    $env:PAWROOM_SOCIAL_FILE = Join-Path $tools 'friends.json'
    $env:PAWROOM_UPDATE_DIR = Join-Path $tools 'updates'
    $source = Join-Path $PSScriptRoot 'relay\server.mjs'
    $relay = Start-Process -FilePath $nodeExe -ArgumentList ('"{0}"' -f $source) -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput $relayLog -RedirectStandardError (Join-Path $session 'relay-error.log')
    $local = Wait-Until 8 {
        if ($relay.HasExited) { throw "联机服务启动失败。日志在 $session" }
        $line = Get-Content -LiteralPath $relayLog -Raw
        if ($line -match 'listening on 127\.0\.0\.1:(\d+)') { "http://127.0.0.1:$($Matches[1])" }
    }
    if (!$local) { throw "联机服务启动超时。日志在 $session" }
    $localHealth = Invoke-RestMethod -Uri "$local/health" -TimeoutSec 2
    Write-Host '本机服务已启动，正在申请公网地址…'
    $tunnelArgs = if ($Tailscale) {
        @('funnel', "--https=$funnelPort", $local)
    } else {
        @('tunnel', '--url', $local, '--protocol', 'auto', '--no-autoupdate')
    }
    $gateway = Start-Process -FilePath $tunnel -ArgumentList $tunnelArgs `
        -WindowStyle Hidden -PassThru -RedirectStandardError $tunnelLog `
        -RedirectStandardOutput $tunnelOutput
    $authorizationLink = $null
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    $publicUrl = $null
    do {
        $text = (Get-Content -LiteralPath $tunnelLog -Raw) + "`n" + (Get-Content -LiteralPath $tunnelOutput -Raw)
        if ($Tailscale) {
            if (!$authorizationLink -and $text -match '(https://login\.tailscale\.com/[^\s<>"'']+)') {
                $authorizationLink = $Matches[1]
                Write-Host '首次开房，请用浏览器打开下面的 Tailscale 链接，按页面提示启用 Funnel。'
                Write-Host $authorizationLink
                $deadline = [DateTime]::UtcNow.AddMinutes(3)
            }
            if ($text -match 'Available on the internet:') {
                $publicUrl = "https://${publicHost}${portSuffix}"
                break
            }
        } else {
            if ($text -match 'quick tunnel provisioning failed with status 429') {
                throw 'Cloudflare 暂时限制了新开房请求（429）。可以稍后重试，或使用 Host-Pawroom-Tailscale.cmd。'
            }
            if ($text -match '(https://[a-z0-9-]+\.trycloudflare\.com)\b') {
                $publicUrl = $Matches[1]
                break
            }
        }
        if ($gateway.HasExited) { throw "公网连接启动失败。日志在 $session" }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    if (!$publicUrl) { throw "未拿到公网地址。请检查网络。日志在 $session" }
    Write-Host '已获取公网地址，正在验证朋友能否访问…'
    $healthLog = Join-Path $session 'health.log'
    $healthTimeout = if ($Tailscale) { 120 } else { 40 }
    $ready = Wait-Until $healthTimeout {
        if ($gateway.HasExited) { throw "公网连接已中断。日志在 $session" }
        try {
            $health = Invoke-RestMethod -Uri "$publicUrl/health" -TimeoutSec 3
            if ($health.app -eq 'pawroom' -and $health.instance -eq $localHealth.instance) { return $true }
            Add-Content -LiteralPath $healthLog -Value 'The public endpoint did not return this relay instance.' -Encoding UTF8
        } catch {
            Add-Content -LiteralPath $healthLog -Value $_.Exception.Message -Encoding UTF8
        }
        return $false
    }
    if (!$ready) { throw "公网地址暂时无法访问。日志在 $session" }
    if ($friends) {
        Set-Content -LiteralPath $friendsPortFile -Value $funnelPort -Encoding ASCII
        $app = Start-Process -FilePath $client -ArgumentList @('--friend-host', $local, $publicUrl) -PassThru
        Write-Host '好友服务已启动。第一次请在好友页点「复制我的名片」。以后从好友页敲门，联机时请保留此窗口。'
    } else {
        $app = Start-Process -FilePath $client -ArgumentList @('--host', $local, $publicUrl) -PassThru
        Write-Host '已开通联机。请在桌宠面板点「复制邀请」，把整条发给朋友。联机时请保留此窗口。'
    }
    do {
        if ($app.WaitForExit(500)) { break }
        if ($relay.HasExited -or $gateway.HasExited) { throw "联机连接已关闭。请重新开房并发送新邀请。日志在 $session" }
    } while ($true)
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    $exitCode = 1
} finally {
    foreach ($process in @($gateway, $relay)) {
        if ($null -ne $process -and !$process.HasExited) { Stop-Process -InputObject $process -ErrorAction SilentlyContinue }
    }
}
exit $exitCode
