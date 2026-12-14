param(
    [string]$Tag = "dev",
    [string]$OutputDir = "dist",
    [switch]$SkipFrontendBuild
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$OutRoot = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $RepoRoot $OutputDir }
New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null

# 1. Build static exports for apps/web and apps/admin (no Node.js runtime needed in Win-x64 zips)
if (-not $SkipFrontendBuild) {
    Write-Host "==> Building Next.js static exports (apps/web & apps/admin)..."
    $prevExport = $env:NEXT_STATIC_EXPORT
    try {
        $env:NEXT_STATIC_EXPORT = "1"
        & pnpm --dir $RepoRoot build
        if ($LASTEXITCODE -ne 0) { throw "pnpm static export build failed with exit code $LASTEXITCODE" }
    }
    finally {
        if ($null -eq $prevExport) { Remove-Item Env:\NEXT_STATIC_EXPORT -ErrorAction SilentlyContinue }
        else { $env:NEXT_STATIC_EXPORT = $prevExport }
    }
}

$WebOut = Join-Path $RepoRoot "apps\web\out"
$AdminOut = Join-Path $RepoRoot "apps\admin\out"
if (-not (Test-Path (Join-Path $WebOut "index.html"))) { throw "Missing static export: $WebOut\index.html" }
if (-not (Test-Path (Join-Path $AdminOut "index.html"))) { throw "Missing static export: $AdminOut\index.html" }

$StartPs1 = @'
$ErrorActionPreference = "Stop"
$Root = $PSScriptRoot

# Load optional .env overrides from the package root
$envFile = Join-Path $Root ".env"
if (Test-Path $envFile) {
    foreach ($line in Get-Content -Path $envFile -Encoding UTF8) {
        $trimmed = $line.Trim()
        if ($trimmed.Length -eq 0 -or $trimmed.StartsWith("#")) { continue }
        $idx = $trimmed.IndexOf("=")
        if ($idx -le 0) { continue }
        $k = $trimmed.Substring(0, $idx).Trim()
        $v = $trimmed.Substring($idx + 1).Trim().Trim('"').Trim("'")
        if (-not [Environment]::GetEnvironmentVariable($k)) {
            [Environment]::SetEnvironmentVariable($k, $v, "Process")
        }
    }
}

$appBind = if ($env:APP_BIND_HOST) { $env:APP_BIND_HOST } else { "0.0.0.0" }
$appPort = if ($env:APP_PORT) { $env:APP_PORT } else { "18743" }
$adminBind = if ($env:ADMIN_BIND_HOST) { $env:ADMIN_BIND_HOST } else { "127.0.0.1" }
$adminPort = if ($env:ADMIN_PORT) { $env:ADMIN_PORT } else { "18744" }
$dataDir = if ($env:SPECTATOR_DATA_DIR) { $env:SPECTATOR_DATA_DIR } else { Join-Path $Root "data" }
$keepAlive = if ($env:SPECTATOR_KEEP_ALIVE_ENABLED) { $env:SPECTATOR_KEEP_ALIVE_ENABLED } else { "false" }
$keepAliveIdle = if ($env:SPECTATOR_KEEP_ALIVE_IDLE_SECONDS) { $env:SPECTATOR_KEEP_ALIVE_IDLE_SECONDS } else { "45" }
$retentionDays = if ($env:ANALYTICS_RETENTION_DAYS) { $env:ANALYTICS_RETENTION_DAYS } else { "30" }
$trustedProxies = if ($env:SPECTATOR_TRUSTED_PROXIES) { $env:SPECTATOR_TRUSTED_PROXIES } else { "" }

New-Item -ItemType Directory -Force -Path $dataDir | Out-Null

$publicDir = Join-Path $Root "public"
$adminDir = Join-Path $Root "admin"
$publicExe = Join-Path $publicDir "Spectator.Api.exe"
$adminExe = Join-Path $adminDir "Spectator.Admin.Api.exe"

if (-not (Test-Path $publicExe)) { throw "Missing $publicExe" }
if (-not (Test-Path $adminExe)) { throw "Missing $adminExe" }

$commonEnv = @{
    "ASPNETCORE_ENVIRONMENT"            = "Production"
    "WebIngress__SsrUpstream"           = ""
    "Spectator__DataDirectory"          = $dataDir
    "Spectator__KeepAliveEnabled"       = $keepAlive
    "Spectator__KeepAliveIdleSeconds"   = $keepAliveIdle
    "Spectator__TrustedProxies"         = $trustedProxies
    "Analytics__RetentionDays"          = $retentionDays
}

function Start-ServiceProcess([string]$ExePath, [string]$WorkDir, [hashtable]$ExtraEnv) {
    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $ExePath
    $psi.WorkingDirectory = $WorkDir
    $psi.UseShellExecute = $false
    foreach ($kv in $commonEnv.GetEnumerator()) { $psi.Environment[$kv.Key] = [string]$kv.Value }
    foreach ($kv in $ExtraEnv.GetEnumerator()) { $psi.Environment[$kv.Key] = [string]$kv.Value }
    return [System.Diagnostics.Process]::Start($psi)
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host " AstralPartySpectator (Windows Standalone)" -ForegroundColor Cyan
Write-Host " Public UI & API : http://localhost:$appPort  (bind $appBind)" -ForegroundColor Green
Write-Host " Public API Docs : http://localhost:$appPort/docs" -ForegroundColor Green
Write-Host " Admin Console   : http://${adminBind}:$adminPort" -ForegroundColor Yellow
Write-Host " Data Directory  : $dataDir" -ForegroundColor DarkGray
Write-Host " Press Ctrl+C to stop both services." -ForegroundColor DarkGray
Write-Host "============================================================" -ForegroundColor Cyan

$pubProc = $null
$admProc = $null
try {
    $pubProc = Start-ServiceProcess -ExePath $publicExe -WorkDir $publicDir -ExtraEnv @{
        "ASPNETCORE_URLS"              = "http://${appBind}:$appPort"
        "Spectator__ProtocolDirectory" = (Join-Path $publicDir "data\protocol")
        "Spectator__ConfigDirectory"   = (Join-Path $publicDir "data\config")
    }
    $admProc = Start-ServiceProcess -ExePath $adminExe -WorkDir $adminDir -ExtraEnv @{
        "ASPNETCORE_URLS"           = "http://${adminBind}:$adminPort"
        "Spectator__InternalApiUrl" = "http://127.0.0.1:$appPort"
    }

    while (-not $pubProc.HasExited -and -not $admProc.HasExited) {
        Start-Sleep -Milliseconds 500
    }
    if ($pubProc.HasExited) { Write-Warning "Spectator.Api exited with code $($pubProc.ExitCode)." }
    if ($admProc.HasExited) { Write-Warning "Spectator.Admin.Api exited with code $($admProc.ExitCode)." }
}
finally {
    Write-Host "`nStopping Spectator services..." -ForegroundColor Yellow
    foreach ($p in @($admProc, $pubProc)) {
        if ($p -and -not $p.HasExited) {
            try { $p.Kill($true) } catch {}
        }
    }
}
'@

$StartCmd = @'
@echo off
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0start.ps1"
pause
'@

$EnvExample = @'
# 公共端监听地址与端口
APP_BIND_HOST=0.0.0.0
APP_PORT=18743

# 管理端监听地址与端口（默认仅监听本机回环，切勿直接暴露公网）
ADMIN_BIND_HOST=127.0.0.1
ADMIN_PORT=18744

# 持久化数据目录（留空默认同目录 .\data）
# SPECTATOR_DATA_DIR=

# 可选：为个人自部署开启短时保活长连接降低延迟
SPECTATOR_KEEP_ALIVE_ENABLED=false
SPECTATOR_KEEP_ALIVE_IDLE_SECONDS=45

# 访问日志保留天数（0 表示永久保留）
ANALYTICS_RETENTION_DAYS=30

# 可选：反向代理可信 IP（逗号分隔）
SPECTATOR_TRUSTED_PROXIES=
'@

$ReadmeTxt = @'
AstralPartySpectator Windows x64 便携自部署包
================================================

无需 Docker 与 Node.js，解压后直接运行：

1. 双击 start.cmd（或在终端执行 .\start.ps1）。
   - 自包含版（self-contained）：已内置 .NET 10 运行时，开箱即用。
   - 运行时版（runtime）：需先安装 ASP.NET Core 10.0 Runtime (x64)。
2. 打开浏览器：
   - 公共查手牌页：http://localhost:18743
   - 在线 API 文档：http://localhost:18743/docs
   - 管理控制台：  http://127.0.0.1:18744
3. 在管理控制台「官方账号池」上传由 AccountCredentialMod 导出的 account.json 凭据即可开始使用。
4. 如需自定义端口或开启长连接，复制 .env.example 为 .env 并修改对应变量。
'@

$StandaloneAppSettings = @'
{
  "WebIngress": {
    "SsrUpstream": ""
  }
}
'@

$variants = @(
    @{ Name = "self-contained"; SelfContained = "true" },
    @{ Name = "runtime";        SelfContained = "false" }
)

$zips = @()

foreach ($v in $variants) {
    $pkgName = "AstralPartySpectator-$Tag-win-x64-$($v.Name)"
    $stage = Join-Path $OutRoot $pkgName
    $pubStage = Join-Path $stage "public"
    $admStage = Join-Path $stage "admin"

    if (Test-Path $stage) { Remove-Item -Path $stage -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $pubStage, $admStage | Out-Null

    Write-Host "==> Publishing $pkgName (SelfContained=$($v.SelfContained))..."

    $publishArgs = @(
        "--configuration", "Release",
        "--runtime", "win-x64",
        "--self-contained", $v.SelfContained,
        "-p:DebugSymbols=false",
        "-p:DebugType=none"
    )

    & dotnet publish (Join-Path $RepoRoot "server\Spectator.Api\Spectator.Api.csproj") @publishArgs --output $pubStage
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish Spectator.Api failed for $($v.Name)" }

    & dotnet publish (Join-Path $RepoRoot "server\Spectator.Admin.Api\Spectator.Admin.Api.csproj") @publishArgs --output $admStage
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish Spectator.Admin.Api failed for $($v.Name)" }

    # Copy static exported web & admin frontends into wwwroot
    Copy-Item -Path $WebOut -Destination (Join-Path $pubStage "wwwroot") -Recurse -Force
    Copy-Item -Path $AdminOut -Destination (Join-Path $admStage "wwwroot") -Recurse -Force

    # Copy game protocol & config into public/data
    New-Item -ItemType Directory -Force -Path (Join-Path $pubStage "data") | Out-Null
    Copy-Item -Path (Join-Path $RepoRoot "data\protocol") -Destination (Join-Path $pubStage "data\protocol") -Recurse -Force
    Copy-Item -Path (Join-Path $RepoRoot "data\config") -Destination (Join-Path $pubStage "data\config") -Recurse -Force

    # Disable SSR upstream in standalone Production config
    Set-Content -Path (Join-Path $pubStage "appsettings.Production.json") -Value $StandaloneAppSettings -Encoding UTF8
    Set-Content -Path (Join-Path $admStage "appsettings.Production.json") -Value $StandaloneAppSettings -Encoding UTF8

    # Write launcher & helper files
    Set-Content -Path (Join-Path $stage "start.ps1") -Value $StartPs1 -Encoding UTF8
    Set-Content -Path (Join-Path $stage "start.cmd") -Value $StartCmd -Encoding Ascii
    Set-Content -Path (Join-Path $stage ".env.example") -Value $EnvExample -Encoding UTF8
    Set-Content -Path (Join-Path $stage "README.txt") -Value $ReadmeTxt -Encoding UTF8

    $zipPath = Join-Path $OutRoot "$pkgName.zip"
    if (Test-Path $zipPath) { Remove-Item -Path $zipPath -Force }
    Compress-Archive -Path $stage -DestinationPath $zipPath -CompressionLevel Optimal
    Remove-Item -Path $stage -Recurse -Force

    $zips += $zipPath
    $sizeMb = [math]::Round((Get-Item $zipPath).Length / 1MB, 2)
    Write-Host "    Created $zipPath ($sizeMb MB)" -ForegroundColor Green
}

# Generate SHA256SUMS.txt
$hashLines = foreach ($z in $zips) {
    $h = (Get-FileHash -Path $z -Algorithm SHA256).Hash.ToLowerInvariant()
    "$h  $(Split-Path $z -Leaf)"
}
$sumsPath = Join-Path $OutRoot "SHA256SUMS.txt"
Set-Content -Path $sumsPath -Value $hashLines -Encoding Ascii
Write-Host "==> Wrote $sumsPath"
