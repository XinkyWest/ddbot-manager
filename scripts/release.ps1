param(
    [string]$Tag,
    [string]$OutDir = '',
    [switch]$Publish,
    [string]$Notes = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root 'src'
if ([string]::IsNullOrEmpty($OutDir)) {
    $OutDir = Join-Path $root '.workbuddy\release-out'
}
if (-not (Test-Path -LiteralPath $OutDir)) { [IO.Directory]::CreateDirectory($OutDir) | Out-Null }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $csc)) { throw 'csc.exe not found' }

$exe = Join-Path $OutDir 'DDBOTManager.exe'
$names = @('Util.cs','Net.cs','Versions.cs','Main.cs','ConfigForm.cs','BotConfig.cs','SubsPage.cs','Templates.cs','Onboarding.cs','CommandsPage.cs','CommandsPageUI.cs','SelfUpdate.cs','DdbotAdminApi.cs','CookieRenew.cs','PushMonitorPage.cs','ConsoleHostPage.cs','MailCommand.cs')
$files = @($names | ForEach-Object { Join-Path $src $_ })
$args = @(
    '/nologo', '/target:winexe', ("/win32icon:" + (Join-Path $src 'app.ico')),
    '/platform:x64', '/optimize+', '/codepage:65001', '/warn:0',
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Management.dll',
    '/r:System.Web.Extensions.dll', '/r:Microsoft.CSharp.dll',
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
    ('/resource:' + (Join-Path $src 'avatars\04-normal.png') + ',DDBOTManager.Avatars.04-normal.png'),
    ('/resource:' + (Join-Path $src 'avatars\04-night.png') + ',DDBOTManager.Avatars.04-night.png'),
    ('/resource:' + (Join-Path $src 'avatars\06-normal.png') + ',DDBOTManager.Avatars.06-normal.png'),
    ('/resource:' + (Join-Path $src 'avatars\06-night.png') + ',DDBOTManager.Avatars.06-night.png'),
    ('/out:' + $exe)
) + $files

& $csc $args
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit=$LASTEXITCODE" }

$fi = Get-Item -LiteralPath $exe
$sha = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host "Build OK: $exe"
Write-Host "Size: $($fi.Length) bytes | SHA256: $sha"

if ($Publish) {
    if ([string]::IsNullOrEmpty($Tag)) { throw '-Tag is required when -Publish is set (e.g. r67-deploy-20261210)' }
    $noteText = if ([string]::IsNullOrEmpty($Notes)) { "DDBOTManager $Tag`nSHA256: $sha" } else { $Notes }
    gh release create $Tag $exe --repo XinkyWest/ddbot-manager --title $Tag --notes $noteText
    if ($LASTEXITCODE -ne 0) { throw "gh release create failed with exit=$LASTEXITCODE" }
    Write-Host "Published release $Tag to XinkyWest/ddbot-manager"
}