param(
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [string]$CaseFilter
)
$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent $PSScriptRoot
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'OutputDirectory must be a new directory; existing evidence is never overwritten.' }
[IO.Directory]::CreateDirectory($output) | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $csc)) { throw 'The Windows .NET Framework C# compiler was not found.' }
$names = @('Util.cs', 'Net.cs', 'Versions.cs', 'Main.cs', 'ConfigForm.cs', 'BotConfig.cs', 'SubsPage.cs', 'Templates.cs', 'Onboarding.cs', 'CommandsPage.cs', 'CommandsPageUI.cs', 'SelfUpdate.cs', 'DdbotAdminApi.cs', 'CookieRenew.cs', 'PushMonitorPage.cs', 'ConsoleHostPage.cs', 'MailCommand.cs')
$files = @($names | ForEach-Object { Join-Path $source $_ })
$tests = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$exe = Join-Path $output 'RegressionTests.exe'
$compilerArgs = @('/nologo', '/target:exe', '/main:DDBOTManagerTests.RegressionTests', '/platform:x64', '/optimize+', '/codepage:65001', '/warn:4',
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
# 预算依据（2026-12-07 实测）：全量 239 例的用例耗时合计 ≈ 98~101 秒，旧值 120 秒只留
# ~20 秒给编译/进程启动/收尾开销，机器稍忙就在 R9S-014 处被整轮掐断并误报"疑似模态框阻塞"。
# 现按 用例耗时合计 × ~3 取整为 300 秒：真实模态框挂死仍会暴露，正常全量有充裕余量。
$timeoutSec = 300
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exe
$filterArg = ''
if ($CaseFilter) { $filterArg = ' "' + $CaseFilter + '"' }
$psi.Arguments = '"' + (Join-Path $output 'sandbox') + '" "' + $resultPath + '"' + $filterArg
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

if ($CaseFilter) {
    Write-Output ('TARGETED: ' + $CaseFilter + '；定向运行不参与全量基线门禁')
    exit $testExit
}

# ---- 基线门禁（DDM-P01 · B1）----
# 目的：回归不允许"静默劣化"。任何一次运行都必须满足两条：
#   ① 用例总数 >= 基线（不许删用例、不许让用例静默不注册）；
#   ② 失败集合 == 基线的失败集合（目前基线里唯一失败是 AUTO-R35-020：依赖运行外部官方用例清单，隔离沙箱内必失败）。
# 任一条不满足就以退出码 3 结束，让上层脚本/CI 直接判失败，而不是靠人眼看最后一行。
# 基线路径：从源码树逐级向上找 .workbuddy/p0-baseline/results-baseline.json（源码树位于 .workbuddy/r41-bugfix-src/ 之下，
# 固定向上 1 级会落到 r41-bugfix-src 而不是 DDManager），找不到也不静默放过，见下方 GATE SKIP 分支。
$baselinePath = $null
$probe = $source
for ($i = 0; $i -lt 6 -and $probe -ne $null; $i++) {
    $candidate = Join-Path (Join-Path $probe '.workbuddy') 'p0-baseline/results-baseline.json'
    if (Test-Path -LiteralPath $candidate) { $baselinePath = $candidate; break }
    $parent = Split-Path -Parent $probe
    if ($parent -eq $probe -or [string]::IsNullOrEmpty($parent)) { break }
    $probe = $parent
}
$gateExit = 0
if ($null -ne $baselinePath -and (Test-Path -LiteralPath $baselinePath)) {
    if (-not (Test-Path -LiteralPath $resultPath)) {
        Write-Output ('GATE FAIL: 未生成 results.json（testExit=' + $testExit + '）')
        $gateExit = 3
    } else {
        $payload = [IO.File]::ReadAllText($resultPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
        $actualFail = @($payload.cases | Where-Object { $_.status -ne 'PASS' } | ForEach-Object { $_.id })
        $basePayload = [IO.File]::ReadAllText($baselinePath, [Text.Encoding]::UTF8) | ConvertFrom-Json
        $baseFail = @($basePayload.cases | Where-Object { $_.status -ne 'PASS' } | ForEach-Object { $_.id })
        $newFail = @($actualFail | Where-Object { $baseFail -notcontains $_ })
        $fixedFail = @($baseFail | Where-Object { $actualFail -notcontains $_ })
        $dropped = @($basePayload.cases | Where-Object { $_.status -eq 'PASS' } | ForEach-Object { $_.id } | Where-Object { @($payload.cases | ForEach-Object { $_.id }) -notcontains $_ })
        Write-Output ('GATE: total=' + $payload.total + ' baselineTotal=' + $basePayload.total + ' fail=' + $actualFail.Count + ' baselineFail=' + $baseFail.Count)
        if ([int]$payload.total -lt [int]$basePayload.total) {
            Write-Output ('GATE FAIL: 用例总数回退 ' + $payload.total + ' < ' + $basePayload.total + '；消失用例：' + ($dropped -join ','))
            $gateExit = 3
        }
        if ($newFail.Count -gt 0) {
            Write-Output ('GATE FAIL: 新增失败 ' + ($newFail -join ','))
            $gateExit = 3
        }
        if ($fixedFail.Count -gt 0) {
            Write-Output ('GATE NOTE: 基线失败项已转 PASS（需同步更新基线）' + ($fixedFail -join ','))
        }
        if ($gateExit -eq 0) { Write-Output 'GATE PASS: 无回退' }
    }
} else {
    Write-Output ('GATE SKIP: 未找到基线文件 ' + $baselinePath)
}
if ($gateExit -ne 0) { exit $gateExit }
if ($testExit -ne 0) { exit $testExit }
exit 0
