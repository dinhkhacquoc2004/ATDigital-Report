param(
    [string]$PostgresBin = 'C:\Program Files\PostgreSQL\17\bin',
    [int]$Port = 55432,
    [string]$Dump = (Join-Path $PSScriptRoot '..\work\VPL\DB_VPL2.sql')
)
$ErrorActionPreference = 'Stop'
# A separate, loopback-only development cluster. Never changes the installed service.
$devRoot = Join-Path $env:LOCALAPPDATA 'ATDigital Report\dev'
$legacyDevRoot = Join-Path $env:LOCALAPPDATA 'VPL Report\dev'
if (!(Test-Path (Join-Path $devRoot 'postgres\PG_VERSION')) -and (Test-Path (Join-Path $legacyDevRoot 'postgres\PG_VERSION'))) { $devRoot = $legacyDevRoot }
$dataPath = Join-Path $devRoot 'postgres'
$passPath = Join-Path $devRoot 'pgpass.conf'
New-Item -ItemType Directory -Force -Path $devRoot | Out-Null
$env:PGPASSFILE = $passPath
if (!(Test-Path (Join-Path $dataPath 'PG_VERSION'))) {
    $adminPassword = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
    $readerPassword = [Guid]::NewGuid().ToString('N')
    $pwPath = Join-Path $devRoot 'init-password.tmp'
    [IO.File]::WriteAllText($pwPath, $adminPassword)
    try {
        & "$PostgresBin\initdb.exe" -D $dataPath -U postgres --encoding=UTF8 --locale=C --auth=scram-sha-256 --pwfile=$pwPath
        if ($LASTEXITCODE) { throw 'initdb failed' }
    } finally { Remove-Item -LiteralPath $pwPath -Force -ErrorAction SilentlyContinue }
    [IO.File]::WriteAllLines($passPath, @("localhost:${Port}:*:postgres:$adminPassword", "localhost:${Port}:MEAS:vpl_reader:$readerPassword"))
    $acl = Get-Acl -LiteralPath $passPath
    $acl.SetAccessRuleProtection($true, $false)
    $acl.SetAccessRule((New-Object Security.AccessControl.FileSystemAccessRule([Security.Principal.WindowsIdentity]::GetCurrent().Name, 'FullControl', 'Allow')))
    Set-Acl -LiteralPath $passPath -AclObject $acl
}
& "$PostgresBin\pg_ctl.exe" status -D $dataPath *> $null
if ($LASTEXITCODE) {
    & "$PostgresBin\pg_ctl.exe" start -D $dataPath -l (Join-Path $devRoot 'postgres.log') -o "-p $Port -h localhost" -w
    if ($LASTEXITCODE) { throw 'pg_ctl failed' }
}
$exists = & "$PostgresBin\psql.exe" -w -h localhost -p $Port -U postgres -d postgres -Atc "SELECT 1 FROM pg_database WHERE datname='MEAS'"
if ($exists -ne '1') {
    & "$PostgresBin\pg_restore.exe" -w -h localhost -p $Port -U postgres -C -d postgres --exit-on-error $Dump
    if ($LASTEXITCODE) { throw 'pg_restore failed' }
}
$readerLine = Get-Content -LiteralPath $passPath | Where-Object { $_ -like '*:vpl_reader:*' }
$readerPassword = ($readerLine -split ':')[-1]
$sql = @"
SELECT 'CREATE ROLE vpl_reader LOGIN' WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname='vpl_reader')\gexec
ALTER ROLE vpl_reader PASSWORD '$readerPassword';
ALTER ROLE vpl_reader SET default_transaction_read_only=on;
GRANT CONNECT ON DATABASE "MEAS" TO vpl_reader;
GRANT USAGE ON SCHEMA public TO vpl_reader;
GRANT SELECT ON public."Annotations",public."Meas_132",public."Meas_402",public."Meas_432",public."Meas_472",public."Meas_474",public."Meas_TUC42" TO vpl_reader;
"@
$sql | & "$PostgresBin\psql.exe" -w -h localhost -p $Port -U postgres -d MEAS -v ON_ERROR_STOP=1 -q
if ($LASTEXITCODE) { throw 'Creating read-only role failed' }
Write-Output "VPL sample database ready: localhost:$Port/MEAS; reader credentials: $passPath"
