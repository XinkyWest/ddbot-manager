# ResetOnb.ps1 -- blank the Onboarded key (keep everything else untouched)
$p = Join-Path (Split-Path -Parent $PSScriptRoot) 'ddbot-manager.ini'
$t = [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8)
$t = $t -replace '(?m)^Onboarded=.*$', 'Onboarded='
[IO.File]::WriteAllText($p, $t, (New-Object Text.UTF8Encoding($false)))
$chk = [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8)
if ($chk -match '(?m)^Onboarded=\s*$') { Write-Host 'Onboarded reset OK' } else { Write-Host 'Onboarded reset FAILED' }
