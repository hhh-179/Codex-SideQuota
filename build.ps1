[CmdletBinding()]
param([switch]$Clean)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $fx 'WPF'
$csc = Join-Path $fx 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw '未找到 .NET Framework 4.x 编译器 csc.exe' }
if ($Clean -and (Test-Path -LiteralPath $dist)) {
    Get-ChildItem -LiteralPath $dist -File -Force | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
}
New-Item -ItemType Directory -Force -Path $dist | Out-Null

# 旧版 csc.exe 对含中文的工程路径解析不稳定。这里把工程根目录临时映射为
# 一个空闲盘符，在纯 ASCII 路径下编译；临时映射与 _build 目录都会在结束后清理，
# 所有生成文件始终位于 D:\deepseek余额软件 内。
Push-Location -LiteralPath $root
try {
$driveLetter = $null
foreach ($letter in 'Z','Y','X','W','V','U','T','S','R','Q','P','O','N','M','L','K','J','I','H','G','F','E','D') {
    if (-not (Get-PSDrive -Name $letter -PSProvider FileSystem -ErrorAction SilentlyContinue)) { $driveLetter = "${letter}:"; break }
}
if ($null -eq $driveLetter) { throw '没有可用的空闲盘符用于临时编译映射' }
$stage = Join-Path $root '_build'
if (Test-Path -LiteralPath $stage) {
    foreach ($sub in 'src','dist') {
        $subDir = Join-Path $stage $sub
        if (Test-Path -LiteralPath $subDir) {
            Get-ChildItem -LiteralPath $subDir -File -Force | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
            Remove-Item -LiteralPath $subDir -Force
        }
    }
    Remove-Item -LiteralPath $stage -Force
}
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'src'),(Join-Path $stage 'dist') | Out-Null
Copy-Item -Path (Join-Path $src '*') -Destination (Join-Path $stage 'src') -Force
& "$env:WINDIR\System32\subst.exe" $driveLetter $root
if ($LASTEXITCODE -ne 0) { throw "无法创建临时编译盘符 $driveLetter" }
try {

$sources = @('Program.cs','AppController.cs','CodexUiInspector.cs','Credentials.cs','DeepSeekClient.cs','Models.cs','NativeMethods.cs','AssemblyInfo.cs','TimelineBar.cs','QuotaSchedule.cs','ThemePalette.cs','ThemeDetector.cs','PreviewRenderer.cs') | ForEach-Object { 'src\' + $_ }
$refs = @(
    'System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Security.dll','System.Xml.dll','System.Xaml.dll','System.Net.Http.dll'
) | ForEach-Object { Join-Path $fx $_ }
$refs += @('PresentationCore.dll','PresentationFramework.dll','WindowsBase.dll','UIAutomationClient.dll','UIAutomationTypes.dll') | ForEach-Object { Join-Path $wpf $_ }

$arguments = @('/nologo','/target:winexe','/platform:anycpu','/optimize+','/debug-','/warn:4','/codepage:65001',
    '/win32manifest:src\app.manifest',
    '/resource:src\MainWindow.xaml,DeepSeekQuotaBar.MainWindow.xaml',
    '/out:dist\SideQuota.exe')
$refs | ForEach-Object { $arguments += "/r:$_" }
$sources | ForEach-Object { $arguments += $_ }

Push-Location "$driveLetter\_build"
try {
    & $csc @arguments
    if ($LASTEXITCODE -ne 0) { throw "编译失败（退出码 $LASTEXITCODE）" }
    Copy-Item -LiteralPath (Join-Path $stage 'dist\SideQuota.exe') -Destination "$dist\SideQuota.exe" -Force
} finally { Pop-Location }
} finally {
    & "$env:WINDIR\System32\subst.exe" $driveLetter /D | Out-Null
}

& "$dist\SideQuota.exe" --self-test
if ($LASTEXITCODE -ne 0) { throw "自检失败（退出码 $LASTEXITCODE）" }
$hash = (Get-FileHash -LiteralPath "$dist\SideQuota.exe" -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath "$dist\SideQuota.exe.sha256" -Value "$hash  SideQuota.exe" -Encoding ascii
Write-Host "Built: $dist\SideQuota.exe"
Write-Host "SHA-256: $hash"
} finally {
    if ($stage -and (Test-Path -LiteralPath $stage)) {
        foreach ($sub in 'src','dist') {
            $subDir = Join-Path $stage $sub
            if (Test-Path -LiteralPath $subDir) {
                Get-ChildItem -LiteralPath $subDir -File -Force | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue }
                Remove-Item -LiteralPath $subDir -Force -ErrorAction SilentlyContinue
            }
        }
        Remove-Item -LiteralPath $stage -Force -ErrorAction SilentlyContinue
    }
    Pop-Location
}
