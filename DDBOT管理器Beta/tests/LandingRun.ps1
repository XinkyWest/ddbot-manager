# LandingRun.ps1 -- 落盘探针 runner（常驻回归资产）：beta+stable 两版各跑一遍。
# 探针模式（G.SuppressProcessLaunch=true）下产品代码自动跳过 PE 自检与真实启动，
# 探针源文件无需修补。跑完自动清沙箱（防假 exe 残留被误启动——2026-10-17 教训）。
$ErrorActionPreference = 'Continue'
$root = 'D:\Desktop\DDManager'
$cn = [string][char]0x7BA1 + [string][char]0x7406 + [string][char]0x5668
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$allDirs = New-Object System.Collections.ArrayList
[void]$allDirs.Add(@{ tag = 'stable'; dir = ('DDbot' + $cn) })
[void]$allDirs.Add(@{ tag = 'beta'; dir = ('DDBOT' + $cn + 'Beta') })
for ($i = 0; $i -lt $allDirs.Count; $i++)
{
    $tag = $allDirs[$i]['tag']
    $dirName = $allDirs[$i]['dir']
    $src = Join-Path $root $dirName
    $out = Join-Path $root ("docs\evidence\20261017-peeguard-$tag-landing")
    Write-Host ("=== $tag ($dirName) ===")
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $csc2 = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $files = @('Util.cs','Net.cs','Versions.cs','Main.cs','ConfigForm.cs','BotConfig.cs','SubsPage.cs','Templates.cs','Onboarding.cs','CommandsPage.cs','CommandsPageUI.cs') | ForEach-Object { Join-Path $src $_ }
    & $csc2 /nologo /target:exe /main:DDBOTManagerTests.InstallLandingProbe /platform:anycpu /optimize+ /codepage:65001 "/out:$out\probe.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll $files (Join-Path $src 'tests\InstallLandingProbe.cs') 2>&1 | Select-Object -Last 2
    if (-not (Test-Path "$out\probe.exe")) { Write-Host 'FAIL: probe build failed'; continue }
    & "$out\probe.exe" (Join-Path $out 'sandbox') 2>&1 | Select-Object -Last 3
    Remove-Item (Join-Path $out 'sandbox') -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'sandbox cleaned'
}
