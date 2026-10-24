param([Parameter(Mandatory = $true)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repo 'src'
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'OutputDirectory must be new.' }
[IO.Directory]::CreateDirectory($output) | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $csc)) { throw 'Windows .NET Framework compiler not found.' }
$app = Join-Path $source 'DDBOTManagerBeta.exe'
if (-not (Test-Path -LiteralPath $app)) { throw 'Build the application with src/build.bat first.' }
$common = @('/nologo', '/target:exe', '/platform:anycpu', '/optimize+', '/codepage:65001', '/warn:4',
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Management.dll',
    '/r:System.Web.Extensions.dll', '/r:Microsoft.CSharp.dll',
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll')
$sources = @(Get-ChildItem -LiteralPath $source -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$tests = @(Get-ChildItem -LiteralPath (Join-Path $source 'tests') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$resources = @(Get-ChildItem -LiteralPath (Join-Path $source 'avatars') -Filter '*.png' | Sort-Object Name | ForEach-Object {
    '/resource:' + $_.FullName + ',DDBOTManager.Avatars.' + $_.Name
})
$overall = 0
foreach ($name in @('InstallLandingProbe', 'DlGuardProbe')) {
    $directory = Join-Path $output $name
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $exe = Join-Path $directory ($name + '.exe')
    if ($name -eq 'InstallLandingProbe') {
        $compilerArgs = $common + @('/main:DDBOTManagerTests.InstallLandingProbe', ('/out:' + $exe)) + $sources + $tests + $resources
        $probeArgs = @('"' + (Join-Path $directory 'sandbox') + '"')
    } else {
        $compilerArgs = @('/nologo', '/target:exe', ('/out:' + $exe), (Join-Path $source 'tests/DlGuardProbe.cs'))
        $probeArgs = @('"' + $app + '"')
    }
    $compileOutput = @(& $csc $compilerArgs 2>&1)
    $compileExit = $LASTEXITCODE
    [IO.File]::WriteAllLines((Join-Path $directory 'compile.txt'), [string[]]$compileOutput)
    if ($compileExit -ne 0) {
        $overall = 1
        Write-Output "$name compile failed ($compileExit)"
        continue
    }
    $stdout = Join-Path $directory 'execution.txt'
    $stderr = Join-Path $directory 'stderr.txt'
    $process = Start-Process -FilePath $exe -ArgumentList $probeArgs -WorkingDirectory $directory `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr -NoNewWindow -PassThru
    try {
        # Cache the native handle before waiting. Windows PowerShell otherwise
        # can return a null ExitCode for a completed Start-Process instance.
        $null = $process.Handle
        if (-not $process.WaitForExit(120000)) {
            $process.Kill()
            $process.WaitForExit()
            $probeExit = 124
        } else {
            # Drain redirected output after the bounded wait.
            $process.WaitForExit()
            $probeExit = $process.ExitCode
            if ($null -eq $probeExit) { throw "$name completed without an available native exit code." }
        }
    } finally {
        $process.Dispose()
    }
    [IO.File]::WriteAllText((Join-Path $directory 'exit-code.txt'), [string]$probeExit)
    $text = [IO.File]::ReadAllText($stdout)
    Write-Output $text
    $expected = if ($name -eq 'InstallLandingProbe') { '(?m)^FAIL=0\s*$' } else { '(?m)^RESULT: ALL PASS\s*$' }
    if ($probeExit -ne 0 -or $text -notmatch $expected) { $overall = 1 }
}
exit $overall
