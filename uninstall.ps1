[CmdletBinding()]
param([switch]$KeepData)

$ErrorActionPreference = 'Stop'
$targetDir = Join-Path $env:LOCALAPPDATA 'Programs\SideQuota'
$targetExe = Join-Path $targetDir 'SideQuota.exe'
$legacyDir = Join-Path $env:LOCALAPPDATA 'Programs\DeepSeekQuotaBar'
$legacyExe = Join-Path $legacyDir 'DeepSeekQuotaBar.exe'

if (-not $KeepData) {
    $clearExe = if (Test-Path -LiteralPath $targetExe) { $targetExe } elseif (Test-Path -LiteralPath $legacyExe) { $legacyExe } else { $null }
    if ($clearExe) { Start-Process -FilePath $clearExe -ArgumentList '--clear-token' -Wait }
}
foreach ($procName in 'SideQuota','DeepSeekQuotaBar') {
    Get-Process $procName -ErrorAction SilentlyContinue | Stop-Process -Force
}
$startupDir = [Environment]::GetFolderPath('Startup')
$programsDir = [Environment]::GetFolderPath('Programs')
$shortcuts = @(
    (Join-Path $startupDir 'SideQuota.lnk'),
    (Join-Path $programsDir 'SideQuota.lnk'),
    (Join-Path $startupDir 'DeepSeekQuotaBar.lnk'),
    (Join-Path $programsDir 'DeepSeek 额度条.lnk')
)
foreach ($path in $shortcuts) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue } }

function Remove-FlatDirectory([string]$dir) {
    if (-not (Test-Path -LiteralPath $dir)) { return }
    Get-ChildItem -LiteralPath $dir -File -Force -ErrorAction SilentlyContinue | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue
    }
    Get-ChildItem -LiteralPath $dir -Directory -Force -ErrorAction SilentlyContinue | ForEach-Object {
        Remove-FlatDirectory $_.FullName
    }
    Remove-Item -LiteralPath $dir -Force -ErrorAction SilentlyContinue
}

Remove-FlatDirectory $targetDir
Remove-FlatDirectory $legacyDir
if (-not $KeepData) {
    Remove-FlatDirectory (Join-Path $env:LOCALAPPDATA 'SideQuota')
    Remove-FlatDirectory (Join-Path $env:LOCALAPPDATA 'DeepSeekQuotaBar')
}
Write-Host 'SideQuota 已卸载。'
