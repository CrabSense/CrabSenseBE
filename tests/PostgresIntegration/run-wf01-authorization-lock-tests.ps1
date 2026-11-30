param(
    [string]$PostgresBin = "D:\pgAdmin4\bin",
    [int]$Port = 55432
)

$ErrorActionPreference = "Stop"

$database = "crabsense_wf01_integration"
$user = "crabsense_test"

if ($Port -ne 55432) {
    throw "Unexpected verification port."
}

$psql = Join-Path $PostgresBin "psql.exe"

if (!(Test-Path -LiteralPath $psql)) {
    throw "PostgreSQL client not found."
}

function Invoke-TestSql {
    param([string]$Sql)

    $result = $Sql | & $psql `
        -X -q -At `
        -v ON_ERROR_STOP=1 `
        -h 127.0.0.1 `
        -p $Port `
        -U $user `
        -d $database

    if ($LASTEXITCODE -ne 0) {
        throw "PostgreSQL assertion failed."
    }

    return ($result -join "`n").Trim()
}

$identity = Invoke-TestSql @'
SELECT current_database() || '|' ||
       current_user || '|' ||
       host(inet_server_addr()) || '|' ||
       inet_server_port()::text;
'@

if ($identity -ne "$database|$user|127.0.0.1|$Port") {
    throw "Unexpected PostgreSQL database identity: $identity"
}

$job = $null

try {
    $job = Start-Job -ScriptBlock {
        param($Psql, $Port, $Database, $User)

        @'
BEGIN;

SELECT pg_advisory_xact_lock_shared(437190, 4);

SELECT pg_sleep(30);

ROLLBACK;
'@ | & $Psql `
            -X -q `
            -v ON_ERROR_STOP=1 `
            -h 127.0.0.1 `
            -p $Port `
            -U $User `
            -d $Database

        if ($LASTEXITCODE -ne 0) {
            throw "Shared lock session failed."
        }

    } -ArgumentList $psql, $Port, $database, $user

    $sharedLockPid = $null

    # Wait for observable lock acquisition.
    # Do not rely on a fixed startup delay.
    for ($i = 0; $i -lt 50; $i++) {

        $sharedLockPid = Invoke-TestSql @'
SELECT l.pid
FROM pg_locks l
JOIN pg_stat_activity a ON a.pid = l.pid
WHERE l.locktype = 'advisory'
  AND l.database = (
      SELECT oid FROM pg_database
      WHERE datname = current_database()
  )
  AND l.classid = 437190
  AND l.objid = 4
  AND l.objsubid = 2
  AND l.mode = 'ShareLock'
  AND l.granted
  AND a.usename = current_user
  AND a.query LIKE '%pg_sleep(30)%';
'@

        if ($sharedLockPid -match '^\d+$') {
            break
        }

        Start-Sleep -Milliseconds 200
    }

    if ($sharedLockPid -notmatch '^\d+$') {
        throw "Shared advisory lock was not acquired."
    }

    # PG-03A:
    # Exclusive acquisition must fail while shared
    # authorization coordination is active.
    $exclusiveResult = Invoke-TestSql @'
SELECT pg_try_advisory_xact_lock(437190, 4);
'@

    if ($exclusiveResult -ne "f") {
        throw "PG-03A FAILED: Exclusive lock acquired unexpectedly."
    }

    Write-Host `
        "PG-03A DATABASE PASS: Shared lock blocks exclusive acquisition." `
        -ForegroundColor Green

    # PG-03B:
    # Terminate only the identified synthetic lock holder.
    # This demonstrates the separate-connection failure mode.
    $terminated = Invoke-TestSql @"
SELECT pg_terminate_backend($sharedLockPid)
WHERE EXISTS (
    SELECT 1
    FROM pg_stat_activity
    WHERE pid = $sharedLockPid
      AND datname = current_database()
      AND usename = current_user
      AND query LIKE '%pg_sleep(30)%'
);
"@

    if ($terminated -ne "t") {
        throw "Could not terminate the synthetic lock holder."
    }

    $exclusiveAfterLoss = "f"

    for ($i = 0; $i -lt 50; $i++) {

        $exclusiveAfterLoss = Invoke-TestSql @'
SELECT pg_try_advisory_xact_lock(437190, 4);
'@

        if ($exclusiveAfterLoss -eq "t") {
            break
        }

        Start-Sleep -Milliseconds 100
    }

    if ($exclusiveAfterLoss -ne "t") {
        throw "Advisory lock was not released after connection loss."
    }

    Write-Host `
        "PG-03B DIAGNOSTIC: Exclusive lock available after connection loss." `
        -ForegroundColor Yellow

    Write-Host `
        "APPLICATION LOCK-LOSS PROTECTION: NOT VERIFIED." `
        -ForegroundColor Yellow
}
finally {
    if ($null -ne $job) {
        Stop-Job -Job $job -ErrorAction SilentlyContinue
        Remove-Job -Job $job -Force -ErrorAction SilentlyContinue
    }
}
