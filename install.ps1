[CmdletBinding()]
param([switch]$NoStart)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$built = Join-Path $root 'dist\SideQuota.exe'
if (-not (Test-Path -LiteralPath $built)) { & (Join-Path $root 'build.ps1') }

$targetDir = Join-Path $env:LOCALAPPDATA 'Programs\SideQuota'
$targetExe = Join-Path $targetDir 'SideQuota.exe'
New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

# 停止新版与旧版进程，避免旧托盘图标/旧互斥体残留。
foreach ($procName in 'SideQuota','DeepSeekQuotaBar') {
    Get-Process $procName -ErrorAction SilentlyContinue | Stop-Process -Force
}
Start-Sleep -Milliseconds 500

Copy-Item -LiteralPath $built -Destination $targetExe -Force
Copy-Item -LiteralPath "$built.sha256" -Destination "$targetExe.sha256" -Force

function New-Shortcut([string]$Path, [string]$Target) {
    $folder = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $folder)) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($Path)
    $shortcut.TargetPath = $Target
    $shortcut.WorkingDirectory = Split-Path -Parent $Target
    $shortcut.Description = 'SideQuota · DeepSeek 余额、今日/本月消耗与峰谷时段'
    $shortcut.Save()
}

$startupDir = [Environment]::GetFolderPath('Startup')
$programsDir = [Environment]::GetFolderPath('Programs')
$startup = Join-Path $startupDir 'SideQuota.lnk'
$startMenu = Join-Path $programsDir 'SideQuota.lnk'
New-Shortcut $startup $targetExe
New-Shortcut $startMenu $targetExe

# 清理旧名称快捷方式与旧安装目录（旧数据目录保留用于自动迁移）。
foreach ($legacyShortcut in @(
    (Join-Path $startupDir 'DeepSeekQuotaBar.lnk'),
    (Join-Path $programsDir 'DeepSeek 额度条.lnk'),
    (Join-Path $programsDir 'DeepSeekQuotaBar.lnk')
)) {
    if (Test-Path -LiteralPath $legacyShortcut) { Remove-Item -LiteralPath $legacyShortcut -Force -ErrorAction SilentlyContinue }
}
$legacyDir = Join-Path $env:LOCALAPPDATA 'Programs\DeepSeekQuotaBar'
if (Test-Path -LiteralPath $legacyDir) {
    Get-ChildItem -LiteralPath $legacyDir -File -Force -ErrorAction SilentlyContinue | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath $legacyDir -Force -ErrorAction SilentlyContinue
}

if (-not $NoStart) { Start-Process -FilePath $targetExe -WorkingDirectory $targetDir }
Write-Host "已安装：$targetExe"
Write-Host "已启用开机启动：$startup"
