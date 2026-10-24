param(
    [Parameter(Mandatory = $true)][string]$EvidenceRoot,
    [Parameter(Mandatory = $true)][string]$RunLabel
)
$ErrorActionPreference = 'Stop'
function Annotation([string]$level, [string]$title, [string]$message) {
    $escaped = $message.Replace('%', '%25').Replace("`r", '%0D').Replace("`n", '%0A')
    Write-Output "::${level} title=${title}::$escaped"
}
$regression = Join-Path $EvidenceRoot "ddbot-regression-$RunLabel"
$resultFile = Join-Path $regression 'results.json'
if (Test-Path -LiteralPath $resultFile) {
    $result = Get-Content -LiteralPath $resultFile -Raw -Encoding UTF8 | ConvertFrom-Json
    Annotation 'notice' 'Regression totals' "TOTAL=$($result.total) PASS=$($result.passed) FAIL=$($result.failed)"
    foreach ($case in $result.cases) {
        if ($case.status -eq 'FAIL') { Annotation 'error' $case.id $case.detail }
    }
} else {
    Annotation 'error' 'Regression results missing' 'No results.json was produced; inspect compiler and runner evidence.'
}
foreach ($name in @('InstallLandingProbe', 'DlGuardProbe')) {
    $directory = Join-Path (Join-Path $EvidenceRoot "ddbot-probes-$RunLabel") $name
    $codeFile = Join-Path $directory 'exit-code.txt'
    $code = if (Test-Path -LiteralPath $codeFile) { [IO.File]::ReadAllText($codeFile) } else { '<missing>' }
    Annotation 'notice' $name "Recorded exit code: [$code]"
    foreach ($filename in @('execution.txt', 'stderr.txt', 'compile.txt')) {
        $file = Join-Path $directory $filename
        if (Test-Path -LiteralPath $file) {
            $errors = @(Get-Content -LiteralPath $file -Encoding UTF8 | Where-Object { $_ -match '^FAIL\s|^FAIL=[1-9][0-9]*\s*$|RESULT: FAIL|Exception|error CS|ERROR' } | Select-Object -First 12)
            foreach ($line in $errors) { Annotation 'error' $name ([string]$line) }
        }
    }
}
# Child PowerShell can fail before its own evidence files are written. Retain
# and annotate that invocation's diagnostics as well, without losing its status.
foreach ($kind in @('regression', 'probes')) {
    $runner = Join-Path $EvidenceRoot "ddbot-$kind-runner-$RunLabel.txt"
    if (Test-Path -LiteralPath $runner) {
        $errors = @(Get-Content -LiteralPath $runner -Encoding UTF8 | Where-Object { $_ -match 'Exception|error CS|Cannot |not found|At .+:[0-9]+' } | Select-Object -First 12)
        foreach ($line in $errors) { Annotation 'error' "$kind runner" ([string]$line) }
    }
}
