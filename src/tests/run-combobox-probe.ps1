param([Parameter(Mandatory = $true)][string]$Root)
$ErrorActionPreference = 'Stop'
$ev = Join-Path $Root 'docs\evidence\R46-20261123-startup-window-2\ui'
$exe = Join-Path $ev 'DDBOTManager.UiSmoke.exe'
$sb = Join-Path $ev 'sandbox'
$log = Join-Path $ev 'combobox.log'
$wt = 'DDBOT' + [char]0x7BA1 + [char]0x7406 + [char]0x5668 + 'Beta'
$probe = Join-Path $Root ('.workbuddy\r41-bugfix-src\' + $wt + '\tests\probe-combobox.ps1')
if (Test-Path -LiteralPath $sb) { throw 'sandbox already exists' }
$p = Start-Process -FilePath $exe -ArgumentList $sb -PassThru
Start-Sleep -Milliseconds 2500
& powershell -ExecutionPolicy Bypass -File $probe -ProcessId $p.Id *> $log
$rc = $LASTEXITCODE
Write-Output ("PROBE_RC=" + $rc)
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
