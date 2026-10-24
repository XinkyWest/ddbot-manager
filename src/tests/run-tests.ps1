param(
    [Parameter(Mandatory = $true)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent $PSScriptRoot
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'OutputDirectory must be a new directory; existing evidence is never overwritten.' }
[IO.Directory]::CreateDirectory($output) | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $csc)) { throw 'The Windows .NET Framework C# compiler was not found.' }
$names = @('Util.cs', 'Net.cs', 'Versions.cs', 'Main.cs', 'ConfigForm.cs', 'BotConfig.cs', 'SubsPage.cs', 'Templates.cs', 'Onboarding.cs')
$files = @($names | ForEach-Object { Join-Path $source $_ })
$tests = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$exe = Join-Path $output 'RegressionTests.exe'
$compilerArgs = @('/nologo', '/target:exe', '/main:DDBOTManagerTests.RegressionTests', '/platform:anycpu', '/optimize+', '/codepage:65001', '/warn:4',
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Management.dll', '/r:System.Web.Extensions.dll', '/r:Microsoft.CSharp.dll',
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', ('/out:' + $exe)) + $files + $tests
$avatarFiles = @(Get-ChildItem -LiteralPath (Join-Path $source 'avatars') -Filter '*.png' | Sort-Object Name)
$compilerArgs += @($avatarFiles | ForEach-Object { '/resource:' + $_.FullName + ',DDBOTManager.Avatars.' + $_.Name })
$compileOutput = @(& $csc $compilerArgs 2>&1)
$buildExit = $LASTEXITCODE
[IO.File]::WriteAllLines((Join-Path $output 'compile.txt'), [string[]]$compileOutput, [Text.UTF8Encoding]::new($false))
$compileOutput | ForEach-Object { Write-Output $_ }
$manifest = @($files + $tests + @($avatarFiles | ForEach-Object { $_.FullName }) + @($PSCommandPath) | ForEach-Object {
    [PSCustomObject]@{ file = [IO.Path]::GetFileName($_); sha256 = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant() }
})
$metadata = [PSCustomObject]@{
    timestampUtc = [DateTime]::UtcNow.ToString('o')
    powershell = $PSVersionTable.PSVersion.ToString()
    clr = [Environment]::Version.ToString()
    os = [Environment]::OSVersion.VersionString
    compiler = [IO.File]::GetLastWriteTimeUtc($csc).ToString('o')
    compileExit = $buildExit
    files = $manifest
}
[IO.File]::WriteAllText((Join-Path $output 'manifest.json'), ($metadata | ConvertTo-Json -Depth 6), [Text.UTF8Encoding]::new($false))
if ($buildExit -ne 0) { exit $buildExit }
$resultPath = Join-Path $output 'results.json'
# 有界执行：任何用例弹出模态框/死循环都不能让回归无限等待。
# 超时只结束本次由本脚本启动的子进程（按句柄，不按进程名），并如实记为失败。
$timeoutSec = 120
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exe
$psi.Arguments = ('"' + (Join-Path $output 'sandbox') + '" "' + $resultPath + '"')
$psi.UseShellExecute = $false
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.CreateNoWindow = $true
$proc = [System.Diagnostics.Process]::Start($psi)
$stdout = $proc.StandardOutput.ReadToEndAsync()
$stderr = $proc.StandardError.ReadToEndAsync()
if (-not $proc.WaitForExit($timeoutSec * 1000)) {
    try { $proc.Kill() } catch { }
    $proc.WaitForExit(10000) | Out-Null
    $runOutput = @(($stdout.Result + $stderr.Result) -split [Environment]::NewLine) + @('TIMEOUT: 用例超过 ' + $timeoutSec + ' 秒未结束（疑似模态框阻塞），已结束本次测试进程')
    $testExit = 124
} else {
    $proc.WaitForExit()
    $runOutput = @(($stdout.Result + $stderr.Result) -split [Environment]::NewLine)
    $testExit = $proc.ExitCode
}
[IO.File]::WriteAllLines((Join-Path $output 'execution.txt'), [string[]]$runOutput, [Text.UTF8Encoding]::new($false))
$runOutput | ForEach-Object { Write-Output $_ }
exit $testExit
