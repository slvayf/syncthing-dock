# 安装 / 更新 Syncthing Dock：把 dist\SyncthingDock.exe 复制到
#   %LOCALAPPDATA%\Programs\SyncthingDock\SyncthingDock.exe
# 并启动它。可用 -DestDir 指定其他安装目录：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\install.ps1 -DestDir "$env:USERPROFILE\Tools\SyncthingDock"
#
# 建议在普通（正常权限）PowerShell 中运行。若 dist 里的 exe 是从受限目录构建或复制而来，
# 它可能带有低完整性标签；脚本会在复制后重置 ACL 与完整性级别，避免程序无法保存设置或启动 Syncthing。
# 也可以不使用本脚本：把 dist\SyncthingDock.exe 复制到任意本地普通目录后直接运行。

param([string]$DestDir = '')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot   # tools 的上一级 = 项目根
$src = Join-Path $root 'dist\SyncthingDock.exe'
if (-not $DestDir) {
    $localAppData = [Environment]::GetFolderPath('LocalApplicationData')
    if (-not $localAppData) { $localAppData = $env:LOCALAPPDATA }
    if (-not $localAppData) {
        Write-Host '无法确定 LOCALAPPDATA，请用 -DestDir 指定安装目录。' -ForegroundColor Red
        exit 1
    }
    $DestDir = Join-Path (Join-Path $localAppData 'Programs') 'SyncthingDock'
}
$dest = Join-Path $DestDir 'SyncthingDock.exe'

if (-not (Test-Path -LiteralPath $src)) {
    Write-Host "找不到 $src；请先运行 tools\build.ps1 构建。" -ForegroundColor Red
    exit 1
}
if (-not (Test-Path -LiteralPath $DestDir)) {
    New-Item -ItemType Directory -Force -Path $DestDir | Out-Null
}

# 只结束正在运行“本安装目标 exe”或“本次待安装 dist exe”的实例。
# 其他目录的 SyncthingDock 不擅自结束，避免误关用户另行保留的副本。
function Get-ProcessExecutablePath($proc) {
    try { return [System.IO.Path]::GetFullPath($proc.MainModule.FileName) }
    catch { return $null }
}

$installPaths = @([System.IO.Path]::GetFullPath($src), [System.IO.Path]::GetFullPath($dest))
$running = @(Get-Process -Name SyncthingDock -ErrorAction SilentlyContinue)
$toStop = @()
$other = @()
foreach ($proc in $running) {
    $procPath = Get-ProcessExecutablePath $proc
    if ($procPath -and ($installPaths -contains $procPath)) { $toStop += $proc }
    else { $other += $proc }
}
if ($other.Count -gt 0) {
    Write-Host '检测到其他位置正在运行的 SyncthingDock，已中止安装（未结束该进程、未覆盖文件）：' -ForegroundColor Red
    foreach ($proc in $other) {
        $procPath = Get-ProcessExecutablePath $proc
        if (-not $procPath) { $procPath = 'PID ' + $proc.Id + '（无法读取路径）' }
        Write-Host ("  " + $procPath)
    }
    Write-Host '请先手动退出这些实例，再重新运行安装脚本。' -ForegroundColor Red
    exit 1
}
foreach ($proc in $toStop) {
    try { $proc.Kill() } catch { }
}
if ($toStop.Count -gt 0) {
    $deadline = (Get-Date).AddSeconds(5)
    while ($true) {
        $still = @(Get-Process -Name SyncthingDock -ErrorAction SilentlyContinue | Where-Object {
            $p = Get-ProcessExecutablePath $_
            $p -and ($installPaths -contains $p)
        })
        if ($still.Count -eq 0) { break }
        if ((Get-Date) -ge $deadline) {
            Write-Host '旧 SyncthingDock 实例未能及时退出，已中止安装（未覆盖文件）。请手动退出后重试。' -ForegroundColor Red
            exit 1
        }
        Start-Sleep -Milliseconds 200
    }
}

try {
    Copy-Item -LiteralPath $src -Destination $dest -Force -ErrorAction Stop
} catch {
    Write-Host ("复制 exe 失败：" + $_.Exception.Message) -ForegroundColor Red
    Write-Host '请确认目标文件未被占用，或手动退出 SyncthingDock 后重试。' -ForegroundColor Red
    exit 1
}

# 复制后的文件通常继承目标目录的权限；这里重置 ACL 并设为 Medium 完整性级别，
# 避免从受限目录复制时继承低完整性标签（低权限下无法保存设置或启动 Syncthing）。
& icacls.exe $dest /reset | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Host 'icacls /reset 失败，已中止安装（未启动新版本）。请检查当前用户对安装目录的权限。' -ForegroundColor Red
    exit 1
}
& icacls.exe $dest /setintegritylevel Medium | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Host 'icacls /setintegritylevel Medium 失败，已中止安装（未启动新版本）。请检查当前用户对安装目录的权限。' -ForegroundColor Red
    exit 1
}

$aclText = (& icacls.exe $dest | Out-String)
if ($LASTEXITCODE -ne 0 -or $aclText -match 'Low Mandatory Level') {
    Write-Host '安装后的 exe 未通过 ACL/完整性检查，已中止（未启动新版本）。请检查当前用户对安装目录的权限。' -ForegroundColor Red
    Write-Host $aclText
    exit 1
} else {
    Write-Host "已安装：$dest" -ForegroundColor Green
}

Write-Host '正在启动 Syncthing Dock...'
Start-Process -FilePath $dest
