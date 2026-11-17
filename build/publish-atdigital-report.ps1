param(
    [string]$Dotnet,
    [string]$PublishDir = (Join-Path $env:LOCALAPPDATA 'ATDigital Report\publish'),
    [switch]$BuildInstaller,
    [string]$Iscc
)
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if (!$Dotnet) {
    $portable = Join-Path $env:LOCALAPPDATA 'ATDigital\build-tools\dotnet\dotnet.exe'
    $Dotnet = if (Test-Path $portable) { $portable } else { (Get-Command dotnet -ErrorAction Stop).Source }
}
$env:DOTNET_ROOT = Split-Path $Dotnet
$publishPath = [IO.Path]::GetFullPath($PublishDir).TrimEnd('\')
$parentPath = Split-Path $publishPath -Parent
if (!$parentPath -or $publishPath -eq [IO.Path]::GetPathRoot($publishPath)) { throw 'PublishDir must be a dedicated app folder.' }
New-Item -ItemType Directory -Force -Path $parentPath | Out-Null
$stagePath = Join-Path $parentPath ('atdigital-staging-' + [Guid]::NewGuid().ToString('N'))
if (![IO.Path]::GetFullPath($stagePath).StartsWith($parentPath.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid staging directory.' }
& $Dotnet publish (Join-Path $repoRoot 'Projects\ATDigital.Report.Desktop') -c Release -r win-x64 --self-contained '-p:DocumentationFile=' -o $stagePath -v minimal
if ($LASTEXITCODE) { throw 'dotnet publish failed' }
$targetRepo = Join-Path $stagePath 'Repository'
$folders = @('Sources','Sources\TableTemplates','Reports\VPL','Views','Settings\Templates','Security\Providers','Devices\Email','Devices\FileServer','Devices\SharePoint','Assemblies\Dynamics\Net','Assemblies\Dynamics\Win','Assemblies\Extensions\Net','Assemblies\Extensions\Win','Assemblies\RazorCache\Net','Assemblies\RazorCache\Win','SubReports','SpecialFolders\Personal','SpecialFolders\Schedules','Settings\AI\Prompts','Settings\AI\Samples','Settings\AI\Scripts','Settings\AI\Skills','Translations')
foreach ($folder in $folders) { New-Item -ItemType Directory -Force -Path (Join-Path $targetRepo $folder) | Out-Null }
Copy-Item -LiteralPath (Join-Path $repoRoot 'Repository\Sources\VPL MEAS.scfx') -Destination (Join-Path $targetRepo 'Sources')
Copy-Item -Path (Join-Path $repoRoot 'Repository\Sources\TableTemplates\*.cshtml') -Destination (Join-Path $targetRepo 'Sources\TableTemplates')
Copy-Item -Path (Join-Path $repoRoot 'Repository\Reports\VPL\*.srex') -Destination (Join-Path $targetRepo 'Reports\VPL')
Copy-Item -Path (Join-Path $repoRoot 'Repository\Views\*') -Destination (Join-Path $targetRepo 'Views') -Recurse
Copy-Item -LiteralPath (Join-Path $repoRoot 'Repository\Settings\Templates\VPL_Template.xlsx') -Destination (Join-Path $targetRepo 'Settings\Templates')
Copy-Item -LiteralPath (Join-Path $repoRoot 'Projects\ATDigital.Report.Desktop\RepositoryDefaults\Security.xml') -Destination (Join-Path $targetRepo 'Security\Security.xml')
Copy-Item -LiteralPath (Join-Path $repoRoot 'Repository\Security\Providers\No Security.cshtml') -Destination (Join-Path $targetRepo 'Security\Providers')
if (Test-Path (Join-Path $repoRoot 'Repository\Settings\Translations.csv')) { Copy-Item (Join-Path $repoRoot 'Repository\Settings\Translations.csv') (Join-Path $targetRepo 'Settings') }
$configuration = '<?xml version="1.0" encoding="utf-8"?><SealServerConfiguration><WebProductName>ATDigital Report</WebProductName><LogoName>atdigital-logo.svg</LogoName><EnableRazorCache>false</EnableRazorCache><LogDays>0</LogDays></SealServerConfiguration>'
[IO.File]::WriteAllText((Join-Path $targetRepo 'Settings\Configuration.xml'), $configuration)
[IO.File]::WriteAllText((Join-Path $stagePath 'atdigital-report.json'), '{"Host":"localhost","Port":5432,"Database":"MEAS","Username":"vpl_reader"}')
Copy-Item -LiteralPath (Join-Path $repoRoot 'ATDigital-Report-Guide.txt') -Destination $stagePath
$prerequisites = Join-Path $stagePath 'Prerequisites'
New-Item -ItemType Directory -Force -Path $prerequisites | Out-Null
$bootstrapper = Join-Path $prerequisites 'MicrosoftEdgeWebview2Setup.exe'
Invoke-WebRequest -Uri 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $bootstrapper
$signature = Get-AuthenticodeSignature -LiteralPath $bootstrapper
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Microsoft Corporation') { throw 'Invalid Microsoft WebView2 bootstrapper signature.' }
$unexpected = Get-ChildItem -LiteralPath $stagePath -Recurse -File | Where-Object { $_.Name -match '(?i)pgpass|\.secret$|DB_VPL2|Historian_VPL' }
if ($unexpected) { throw 'Unexpected credential or raw sample file in publish staging.' }
$sources = Get-ChildItem (Join-Path $targetRepo 'Sources') -Filter '*.scfx'
if ($sources.Count -ne 1 -or $sources[0].Name -ne 'VPL MEAS.scfx') { throw 'Unexpected source files in publish staging.' }
if (Test-Path -LiteralPath $publishPath) {
    $backupPath = $publishPath + '-previous-' + [Guid]::NewGuid().ToString('N')
    if (![IO.Path]::GetFullPath($backupPath).StartsWith($parentPath.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid backup directory.' }
    # Retain the previous publish, so publishing is reversible.
    Move-Item -LiteralPath $publishPath -Destination $backupPath
}
Move-Item -LiteralPath $stagePath -Destination $publishPath
Write-Output "Published ATDigital Report: $publishPath"
if ($BuildInstaller) {
    if (!$Iscc) {
        $candidates = @((Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'), (Join-Path $env:LOCALAPPDATA 'ATDigital\build-tools\InnoSetup\{app}\ISCC.exe'))
        $Iscc = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    }
    if (!$Iscc) { throw 'Install Inno Setup 6, or supply -Iscc. Publish output is available.' }
    $installerOutput = Join-Path $parentPath 'installer'
    & $Iscc "/DPublishDir=$publishPath" "/DOutputDir=$installerOutput" (Join-Path $repoRoot 'installer\ATDigital-Report.iss')
    if ($LASTEXITCODE) { throw 'Inno Setup compilation failed' }
    Write-Output "Installer: $(Join-Path $installerOutput 'ATDigital-Report-Setup.exe')"
}
