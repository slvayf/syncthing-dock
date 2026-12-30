# 生成带许可文件与 README 的发布包：
#   dist\release\SyncthingDock-v<版本>-win-x64.zip
# 压缩包内包含：
#   SyncthingDock.exe
#   README.md
#   README.en.md
#   LICENSE
#   THIRD-PARTY-NOTICES.md
#   RELEASE-NOTES.md（版本、系统要求、签名状态、关键行为提醒与 exe 校验值）
# 同时在压缩包旁生成 <zip>.sha256。此脚本不会启动或安装程序。
#
# 用法（在项目根目录）：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-release.ps1
# 可用 -OutputDir 指定输出目录（相对路径按项目根目录解析）：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-release.ps1 -OutputDir dist\release

param([string]$OutputDir = '')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$exePath = Join-Path $dist 'SyncthingDock.exe'
$readmePath = Join-Path $root 'README.md'
$readmeEnPath = Join-Path $root 'README.en.md'
$licensePath = Join-Path $root 'LICENSE'
$noticesPath = Join-Path $root 'THIRD-PARTY-NOTICES.md'
$supportPath = Join-Path $root 'src\SyncthingDock\Services\SyncthingSupport.cs'

function Fail([string]$message) {
    Write-Host $message -ForegroundColor Red
    exit 1
}

foreach ($file in @($exePath, $readmePath, $readmeEnPath, $licensePath, $noticesPath)) {
    if (-not (Test-Path -LiteralPath $file)) { Fail "找不到 $file；请先构建并确认许可/说明文件存在。" }
}
foreach ($file in @($readmePath, $readmeEnPath, $licensePath, $noticesPath)) {
    if ((Get-Item -LiteralPath $file).Length -le 0) { Fail "说明或许可文件为空：$file" }
}
if (-not (Test-Path -LiteralPath $supportPath)) { Fail "找不到 $supportPath；无法读取最低支持版本。" }
$supportText = Get-Content -LiteralPath $supportPath -Raw -Encoding UTF8
$minVersionMatch = [regex]::Match($supportText, 'MinimumSupportedVersion\s*=\s*new\s+Version\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)')
if (-not $minVersionMatch.Success) { Fail '无法从 SyncthingSupport.cs 解析 MinimumSupportedVersion。' }
$minSyncthingVersion = 'v' + $minVersionMatch.Groups[1].Value + '.' + $minVersionMatch.Groups[2].Value + '.' + $minVersionMatch.Groups[3].Value

$versionInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exePath)
$version = $versionInfo.ProductVersion
if (-not $version) { $version = $versionInfo.FileVersion }
if (-not $version) { Fail '无法从 SyncthingDock.exe 读取版本号。' }
$version = $version.Trim()
if (-not $version.StartsWith('v')) { $version = 'v' + $version }
$versionLabel = $version -replace '[^0-9A-Za-z._-]', '-'

if (-not $OutputDir) {
    $OutputDir = Join-Path $dist 'release'
} elseif (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path $root $OutputDir
}
if (-not (Test-Path -LiteralPath $OutputDir)) {
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
}

$zipName = "SyncthingDock-$versionLabel-win-x64.zip"
$zipPath = Join-Path $OutputDir $zipName
$shaPath = $zipPath + '.sha256'
$exeHash = (Get-FileHash -LiteralPath $exePath -Algorithm SHA256).Hash
$signature = (Get-AuthenticodeSignature -LiteralPath $exePath).Status
if ($signature -eq 'Valid') {
    $signText = '此构建已进行代码签名。'
} else {
    $signText = "此构建未进行代码签名（Authenticode 状态：$signature）。Windows SmartScreen 或其他安全软件可能在首次运行时提示未知发布者，请核对 SHA-256 校验值。"
}

$staging = Join-Path ([System.IO.Path]::GetTempPath()) ('SyncthingDock-release-' + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Path $staging | Out-Null
    Copy-Item -LiteralPath $exePath -Destination (Join-Path $staging 'SyncthingDock.exe')
    Copy-Item -LiteralPath $readmePath -Destination (Join-Path $staging 'README.md')
    Copy-Item -LiteralPath $readmeEnPath -Destination (Join-Path $staging 'README.en.md')
    Copy-Item -LiteralPath $licensePath -Destination (Join-Path $staging 'LICENSE')
    Copy-Item -LiteralPath $noticesPath -Destination (Join-Path $staging 'THIRD-PARTY-NOTICES.md')

    $notes = @(
        "# Syncthing Dock $versionLabel（Windows x64）",
        '',
        "> $signText",
        '',
        'Syncthing Dock 是独立的第三方开源工具（非官方项目），与 Syncthing 项目及其维护者没有隶属关系，也未获得其背书。Syncthing 的名称与相关权利归其权利人所有。',
        '',
        '## 系统要求',
        '',
        '- Windows 10 / 11 x64',
        '- .NET Framework 4.8（Windows 10/11 通常已自带）',
        "- 单独安装的 Syncthing $minSyncthingVersion 或更高版本（本发布包不包含 Syncthing）",
        '',
        '## 包内文件',
        '',
        '- `SyncthingDock.exe`：主程序，可直接运行；不需要安装程序。',
        '- `README.md`：中文使用说明、系统要求、低完整性说明与已知限制。',
        '- `README.en.md`：英文使用说明。',
        '- `LICENSE`：本项目采用的 MIT 许可证。',
        '- `THIRD-PARTY-NOTICES.md`：第三方组件与许可声明。',
        '- `RELEASE-NOTES.md`：本说明。',
        '',
        '## 重要行为',
        '',
        '- 默认开启「启动时自动启动 Syncthing」：Dock 启动时若 Syncthing 未运行，会使用已保存或自动检测到的可执行文件拉起它（PATH 结果不参与自动启动）。',
        '- 默认开启「退出时同时停止 Syncthing」：从 Dock 退出或 Windows 注销/关机时，会通过 API 停止当前配置的 Syncthing 实例，即使该实例不是由 Syncthing Dock 启动的。如希望它继续运行，请先在设置中关闭该选项。',
        '- 文件夹卡片和最近同步条目可直接用文件资源管理器打开文件夹或文件所在目录。',
        '- 请阅读包内 `README.md` 或 `README.en.md` 的「低完整性说明」，不要把 exe 放在受限目录或带有 Low 完整性标签的目录中。',
        '',
        '## 校验值',
        '',
        ('- `SyncthingDock.exe` SHA-256：`' + $exeHash + '`'),
        ('- 压缩包 SHA-256 见同目录的 `' + $zipName + '.sha256`。'),
        '',
        '设置文件保存在 `%LOCALAPPDATA%\SyncthingDock\settings.json`，不随发布包提供。'
    )
    $utf8Bom = New-Object System.Text.UTF8Encoding($true)
    [System.IO.File]::WriteAllLines((Join-Path $staging 'RELEASE-NOTES.md'), [string[]]$notes, $utf8Bom)

    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zipPath -CompressionLevel Optimal

    $zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    [System.IO.File]::WriteAllText($shaPath, "$zipHash *$zipName`r`n", [System.Text.Encoding]::ASCII)

    Write-Host "已生成：$zipPath" -ForegroundColor Green
    Write-Host "SHA-256：$zipHash"
    Write-Host "校验文件：$shaPath"
    Write-Host "exe 签名状态：$signature"
    Write-Host "Syncthing 最低版本：$minSyncthingVersion（读取自 SyncthingSupport.cs）"

    $otherZips = @(Get-ChildItem -LiteralPath $OutputDir -File -Filter 'SyncthingDock-v*-win-x64.zip' | Where-Object { $_.FullName -ne $zipPath })
    if ($otherZips.Count -gt 0) {
        Write-Host '提示：输出目录中还保留着其他版本的发布包，发布/上传前请确认不要误用：' -ForegroundColor Yellow
        foreach ($oldZip in $otherZips) { Write-Host ("  " + $oldZip.Name) -ForegroundColor Yellow }
    }
}
finally {
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue }
}
