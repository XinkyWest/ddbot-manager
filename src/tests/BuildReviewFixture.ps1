# BuildReviewFixture.ps1 -- ALAS theme review screenshot fixture runner (2026-10-17).
# Builds BetaUiReviewFixture from tests/UiPolishRegressionTests.cs (real WinForms +
# CopyFromScreen native screenshots: home/versions/subscriptions/minimum/wide,
# synthetic data only; no relay/keepalive/real components).
# Usage: BuildReviewFixture.ps1 -OutputDirectory <new dir>
param([Parameter(Mandatory = $true)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent $PSScriptRoot
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Use a new output directory; existing evidence must be retained.' }
[IO.Directory]::CreateDirectory($output) | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$files = @('Util.cs','Net.cs','Versions.cs','Main.cs','ConfigForm.cs','BotConfig.cs','SubsPage.cs','Templates.cs','Onboarding.cs','CommandsPage.cs','CommandsPageUI.cs') | ForEach-Object { Join-Path $source $_ }
# BetaUiReviewFixture needs Assert/Run from the partial class family -- compile ALL test files
# (same set as run-tests.ps1; /main selects BetaUiReviewFixture as the entry point)
$tests = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$argsList = @('/nologo','/target:winexe','/main:DDBOTManagerTests.BetaUiReviewFixture','/platform:anycpu','/optimize+','/codepage:65001','/warn:4',
'/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Management.dll','/r:System.Web.Extensions.dll','/r:Microsoft.CSharp.dll',
'/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll',('/out:' + (Join-Path $output 'DDBOTManager.Review.exe'))) + $files + $tests
$lines = @(& $csc $argsList 2>&1)
[IO.File]::WriteAllLines((Join-Path $output 'compile.txt'), [string[]]$lines, [Text.UTF8Encoding]::new($false))
$lines | ForEach-Object { Write-Output $_ }
if ($LASTEXITCODE -ne 0) { throw 'fixture build failed' }
# Run: sandbox = <out>\review-sandbox; the fixture captures 5 shots then exits by itself
& (Join-Path $output 'DDBOTManager.Review.exe') (Join-Path $output 'review-sandbox') | Out-Null
Get-ChildItem $output -Filter '*.png' | ForEach-Object { Write-Output ('SHOT ' + $_.FullName) }
