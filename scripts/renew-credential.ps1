<#
.SYNOPSIS
    从虚拟机里的 TapTap 客户端抓取观战认证，生成 account.json。

.DESCRIPTION
    前置条件：
      · 虚拟机里的游戏已安装 CesiumLoader + 获取账号凭据（AccountCredentialMod，装一次即可）；
      · 已通过 TapTap 客户端启动《吉星派对》并用 TapTap 账号登录，停在主界面。

    脚本会临时启动一个本地 SpectatorWeb.Api（默认 18843/18844），向游戏内的 mod 发一次性
    handoff 请求，拿到 ConnectC2S 后写成明文 JSON 凭据，然后关掉本地 API。

    不要用 18743/18744：那对端口容易被 `ssh -L 18744:...` 之类的隧道或常驻实例占用，
    请求会打到别处，表现为登录 302、/auth/import 401。

    成功后会打印抓取时间、服务器、客户端版本，以及生成的 JSON 文件路径。

.PARAMETER HandoffDir
    游戏侧交接目录（mod 每 500ms 轮询它）。默认指向虚拟机共享盘上的 TapTap 包。

.PARAMETER OutDir
    凭据输出目录，默认 <仓库>\runtime\renew，实际文件在 accounts\default\ 下。

.PARAMETER Port / AdminPort
    临时 API 的公开端口 / 管理端口，默认 18843 / 18844。

.PARAMETER WaitSeconds
    等待"游戏已登录 + mod 就绪"的总时长，默认 300 秒。期间会不断重试导入。

.PARAMETER WatchCode
    可选。导入成功后立刻用该观战码跑一次 /query 验证（注意：会真实登录并可能顶掉游戏会话）。

.PARAMETER NoBuild
    跳过 dotnet build，直接用现有的 bin\Release 产物。

.PARAMETER KeepRunning
    成功后不关闭临时 API（调试用）。

.EXAMPLE
    pwsh -File scripts\renew-credential.ps1

.EXAMPLE
    pwsh -File scripts\renew-credential.ps1 -WatchCode C022B7E -WaitSeconds 120
#>
#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $HandoffDir = 'X:\TapTap\PC Games\524022\CN_TAPTAP_V3.3.0\AstralParty_ModLoader\auth-handoff',
    [string] $OutDir,
    [int]    $Port = 18843,
    [int]    $AdminPort = 18844,
    [int]    $WaitSeconds = 300,
    [string] $WatchCode,
    [switch] $NoBuild,
    [switch] $KeepRunning
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# ---------------------------------------------------------------- 路径
$repo = Split-Path -Parent $PSScriptRoot
if (-not $repo -or -not (Test-Path (Join-Path $repo 'src\api\SpectatorWeb.Api.csproj'))) {
    throw "无法定位 AstralPartySpectator 仓库（脚本应位于 <repo>\scripts\ 下）。"
}
$workspace = Split-Path -Parent $repo
if (-not $OutDir) { $OutDir = Join-Path $repo 'runtime\renew' }

$protocol = Join-Path $workspace 'extracted_dlls'
$data     = Join-Path $workspace 'config_extract'
$project  = Join-Path $repo 'src\api\SpectatorWeb.Api.csproj'
$exe      = Join-Path $repo 'src\api\bin\Release\net8.0\SpectatorWeb.Api.exe'
$cachePath = Join-Path $OutDir 'account.auth'
$keyPath   = Join-Path $OutDir 'account.key'
$accountsDir = Join-Path $OutDir 'accounts'
$apiBase   = "http://127.0.0.1:$AdminPort"
$publicBase = "http://127.0.0.1:$Port"

Write-Host ''
Write-Host '=== 观战认证抓取 ===' -ForegroundColor Cyan
Write-Host "游戏交接目录 : $HandoffDir"
Write-Host "输出目录     : $OutDir"
Write-Host "临时 API     : $publicBase / $apiBase"
Write-Host ''

# ---------------------------------------------------------------- 预检
foreach ($p in @($Port, $AdminPort)) {
    if (Get-NetTCPConnection -LocalPort $p -State Listen -ErrorAction SilentlyContinue) {
        throw "端口 $p 已被占用（可能是 SSH 隧道或残留实例）。换 -Port/-AdminPort，或先结束占用进程。"
    }
}
foreach ($d in @($protocol, $data)) {
    if (-not (Test-Path $d)) { throw "缺少运行时输入目录: $d" }
}
$handoffParent = Split-Path -Parent $HandoffDir
if (-not (Test-Path $handoffParent)) {
    throw "游戏目录不可用: $handoffParent（确认虚拟机已启动、共享盘 X: 已挂载）"
}

# 游戏是否在跑：loader 每次启动写一个日志
$logsDir = Join-Path $handoffParent 'logs'
if (Test-Path $logsDir) {
    $newest = Get-ChildItem $logsDir -File -Filter 'cesium-loader-*.log' -ErrorAction SilentlyContinue |
              Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($newest) {
        $age = [int]((Get-Date) - $newest.LastWriteTime).TotalMinutes
        if ($age -gt 10) {
            Write-Warning "最近一次加载器启动是 $age 分钟前（$($newest.Name)），游戏可能没开或已退出。"
        } else {
            Write-Host "检测到游戏加载器日志: $($newest.Name)（$age 分钟前）" -ForegroundColor DarkGray
        }
    }
} else {
    Write-Warning "找不到 $logsDir —— 游戏的 mod 加载器可能没装好。"
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
New-Item -ItemType Directory -Force -Path $accountsDir | Out-Null

# ---------------------------------------------------------------- 构建
if (-not $NoBuild) {
    Write-Host '构建 API …' -ForegroundColor DarkGray
    $build = & dotnet build $project -c Release --nologo -v:q 2>&1
    if ($LASTEXITCODE -ne 0) {
        $build | Select-Object -Last 25 | ForEach-Object { Write-Host $_ -ForegroundColor DarkGray }
        throw 'dotnet build 失败'
    }
}
if (-not (Test-Path $exe)) { throw "找不到 $exe，先执行不带 -NoBuild 的构建。" }

# ---------------------------------------------------------------- 启动临时 API
$password = [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
$stamp  = Get-Date -Format 'yyyyMMdd-HHmmss'
$logOut = Join-Path $OutDir "import-$stamp.log"
$logErr = "$logOut.err"

$env:SPECTATOR_ADMIN_PASSWORD = $password
$apiArgs = @(
    '--protocol',          "`"$protocol`"",
    '--data',              "`"$data`"",
    '--handoff',           "`"$HandoffDir`"",
    '--credential-cache',  "`"$cachePath`"",
    '--credential-key-file', "`"$keyPath`"",
    '--port',              "$Port",
    '--admin-port',        "$AdminPort"
) -join ' '

$api = $null
$imported = $false
$result = $null

try {
    $api = Start-Process -FilePath $exe -ArgumentList $apiArgs -PassThru -WindowStyle Hidden `
                         -RedirectStandardOutput $logOut -RedirectStandardError $logErr

    # 等进程监听（health 被策略关掉也照样算就绪：拿到任意 HTTP 响应即可）
    $ready = $false
    $deadline = (Get-Date).AddSeconds(45)
    while ((Get-Date) -lt $deadline) {
        if ($api.HasExited) { break }
        try {
            $null = Invoke-WebRequest "$publicBase/health" -TimeoutSec 3 -SkipHttpErrorCheck
            $ready = $true; break
        } catch { Start-Sleep -Milliseconds 400 }
    }
    if (-not $ready) {
        $tail = if (Test-Path $logOut) { Get-Content $logOut -Tail 20 } else { @() }
        $tail | ForEach-Object { Write-Host "  $_" -ForegroundColor DarkGray }
        throw '临时 API 没有起来（端口冲突或启动失败），见上面的日志。'
    }
    Write-Host '临时 API 已就绪。' -ForegroundColor DarkGray

    # 管理员登录：成功会 302 到首页并下发 Cookie，所以跟随跳转、再用受保护接口确认
    $session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
    $null = Invoke-WebRequest "$apiBase/login" -Method Post -Body @{ password = $password } `
                               -WebSession $session -SkipHttpErrorCheck -TimeoutSec 15
    $probe = Invoke-WebRequest "$apiBase/api/stats" -WebSession $session -SkipHttpErrorCheck -TimeoutSec 15
    if ($probe.StatusCode -ne 200) {
        throw "临时 API 管理员登录失败（HTTP $($probe.StatusCode)）。"
    }
    Write-Host '管理员会话已建立。' -ForegroundColor DarkGray

    # ------------------------------------------------------------ 等游戏登录并导入
    Write-Host ''
    Write-Host '等待游戏内 mod 交接（请确认游戏已用 TapTap 账号登录，必要时手动登录一次）…' -ForegroundColor Yellow

    $deadline = (Get-Date).AddSeconds($WaitSeconds)
    $attempt = 0
    $lastError = ''
    while ((Get-Date) -lt $deadline) {
        $attempt++
        # 每次尝试前清掉残留，避免 "Existing handoff must be inspected before use"
        foreach ($f in @('request.json', 'response.json', 'response.json.tmp')) {
            $p = Join-Path $HandoffDir $f
            if (Test-Path $p) { Remove-Item $p -Force -ErrorAction SilentlyContinue }
        }

        $resp = Invoke-WebRequest "$apiBase/auth/import" -Method Post -WebSession $session `
                                  -SkipHttpErrorCheck -TimeoutSec 45
        if ($resp.StatusCode -eq 200) {
            $result = $resp.Content | ConvertFrom-Json
            $imported = $true
            break
        }

        $detail = $resp.Content
        try { $detail = ($resp.Content | ConvertFrom-Json).message } catch { }
        if (-not $detail) { $detail = "HTTP $($resp.StatusCode)" }
        $lastError = $detail
        Write-Host ("  [{0}] 第 {1} 次未成功：{2}" -f (Get-Date -Format 'HH:mm:ss'), $attempt, $detail) -ForegroundColor DarkYellow
        Start-Sleep -Seconds 8
    }

    if (-not $imported) {
        throw "等待 $WaitSeconds 秒仍未抓到认证（最后一次：$lastError）。检查：游戏是否已登录？mod 是否加载（看 $logsDir）？"
    }

    Write-Host ''
    Write-Host "导入成功：$($result.status)" -ForegroundColor Green
    if ($result.next) { Write-Host "  $($result.next)" -ForegroundColor DarkGray }

    # ------------------------------------------------------------ 校验产物
    $authFile = Join-Path $accountsDir "default\account.json"
    if (-not (Test-Path $authFile)) {
        # 兼容旧布局 / 其它账号目录
        $found = Get-ChildItem $accountsDir -Recurse -File -Filter 'account.json' -ErrorAction SilentlyContinue |
                 Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($found) { $authFile = $found.FullName }
    }
    if (-not (Test-Path $authFile)) {
        throw "导入返回成功，但没找到凭据文件（$authFile）。"
    }

    $summary = "明文凭据文件（请勿分享）:`n  $authFile"
    try {
        $meta = [IO.File]::ReadAllText($authFile) | ConvertFrom-Json
        $summary += "`n抓取时间: $($meta.CapturedUtc)  服务器: $($meta.Host):$($meta.Port)  客户端: $($meta.ClientVersion)"
    } catch {
        $summary += "`n（无法读取凭据元数据）"
    }
    Write-Host $summary -ForegroundColor Cyan

    # ------------------------------------------------------------ 可选验证
    if ($WatchCode) {
        Write-Host ''
        Write-Host "用观战码 $WatchCode 验证…" -ForegroundColor Yellow
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $q = Invoke-WebRequest "$publicBase/query?id=$([uri]::EscapeDataString($WatchCode))" `
                               -UserAgent 'SpectatorRenew/1.0' -SkipHttpErrorCheck -TimeoutSec 90
        $sw.Stop()
        try {
            $j = $q.Content | ConvertFrom-Json
            if ($q.StatusCode -eq 200) {
                Write-Host "  通过：roomId=$($j.roomId)，玩家 $($j.players.Count) 名，耗时 $([int]$sw.Elapsed.TotalSeconds)s" -ForegroundColor Green
            } else {
                Write-Host "  失败：HTTP $($q.StatusCode) $($j.serverMessage)（serverError=$($j.serverError)）" -ForegroundColor Red
                if ($j.serverError -eq 10000) { Write-Host '  10000 = AuthErr，说明这张票没被服务器接受。' -ForegroundColor Red }
            }
        } catch {
            Write-Host "  返回无法解析：$($q.Content)" -ForegroundColor Red
        }
    }

    Write-Host ''
    Write-Host '完成。下一步：在管理后台选择对应账号，上传上面的 account.json 文件。' -ForegroundColor Cyan
    Write-Host '（API 上传字段为 credential；上传后立即热更新，无需重启）' -ForegroundColor DarkGray
}
finally {
    Remove-Item Env:SPECTATOR_ADMIN_PASSWORD -ErrorAction SilentlyContinue
    if ($api -and -not $KeepRunning -and -not $api.HasExited) {
        Stop-Process -Id $api.Id -Force -ErrorAction SilentlyContinue
        Write-Host '临时 API 已停止。' -ForegroundColor DarkGray
    }
    if ($imported) { Write-Host "API 日志: $logOut" -ForegroundColor DarkGray }
}
