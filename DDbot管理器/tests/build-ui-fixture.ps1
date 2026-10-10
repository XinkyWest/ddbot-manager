param([Parameter(Mandatory = $true)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Use a new output directory; existing evidence must be retained.' }
[IO.Directory]::CreateDirectory($output) | Out-Null
$source = Split-Path -Parent $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$files = @('Util.cs','Net.cs','Versions.cs','Main.cs','ConfigForm.cs','BotConfig.cs','SubsPage.cs','Templates.cs') | ForEach-Object { Join-Path $source $_ }
$argsList = @('/nologo','/target:winexe','/main:DDBOTManagerTests.UiSmokeFixture','/platform:anycpu','/optimize+','/codepage:65001','/warn:4',
'/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Management.dll','/r:System.Web.Extensions.dll','/r:Microsoft.CSharp.dll',
'/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll',('/out:' + (Join-Path $output 'DDBOTManager.UiSmoke.exe'))) + $files + @(Join-Path $PSScriptRoot 'UiSmokeFixture.cs')
$lines = @(& $csc $argsList 2>&1)
$code = $LASTEXITCODE
[IO.File]::WriteAllLines((Join-Path $output 'compile.txt'), [string[]]$lines, [Text.UTF8Encoding]::new($false))
$lines | ForEach-Object { Write-Output $_ }
exit $code
