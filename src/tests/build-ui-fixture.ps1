param([Parameter(Mandatory = $true)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Use a new output directory; existing evidence must be retained.' }
[IO.Directory]::CreateDirectory($output) | Out-Null
$source = Split-Path -Parent $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
# ⚠ 身份界限（20261024 审计 beta-debug-version-audit）：本夹具只运行独立 ConfigForm
# （旧式标签页外观）——不是完整 Beta 主窗，不能用于主界面/教程验收；教程与认主/指令窗
# 需要 Onboarding.cs（已补入源码清单，此前缺失会误导执行者）。完整 Beta 主窗验收一律用
# build.bat 产物按绝对路径启动并核对 PID/SHA256。
$files = @('Util.cs','Net.cs','Versions.cs','Main.cs','ConfigForm.cs','BotConfig.cs','SubsPage.cs','Templates.cs','Onboarding.cs','CommandsPage.cs','CommandsPageUI.cs') | ForEach-Object { Join-Path $source $_ }
$argsList = @('/nologo','/target:winexe','/main:DDBOTManagerTests.UiSmokeFixture','/platform:anycpu','/optimize+','/codepage:65001','/warn:4',
'/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Management.dll','/r:System.Web.Extensions.dll','/r:Microsoft.CSharp.dll',
'/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll',('/out:' + (Join-Path $output 'DDBOTManager.UiSmoke.exe'))) + $files + @(Join-Path $PSScriptRoot 'UiSmokeFixture.cs')
$lines = @(& $csc $argsList 2>&1)
$code = $LASTEXITCODE
[IO.File]::WriteAllLines((Join-Path $output 'compile.txt'), [string[]]$lines, [Text.UTF8Encoding]::new($false))
$lines | ForEach-Object { Write-Output $_ }
exit $code
