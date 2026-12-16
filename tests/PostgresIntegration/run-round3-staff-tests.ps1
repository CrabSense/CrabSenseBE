$ErrorActionPreference = 'Stop'
$pgBin = 'C:\Program Files\PostgreSQL\18\bin'
$cluster = Join-Path ([IO.Path]::GetTempPath()) ('crabsense-round3-' + [guid]::NewGuid().ToString('N'))
$previousConnection = $env:ConnectionStrings__DefaultConnection
$previousTestDb = $env:CRABSENSE_WF01_TEST_DB
$started = $false
function Assert-Command {
    if ($LASTEXITCODE -ne 0) { throw "Test command failed: $LASTEXITCODE" }
}
try {
    & "$pgBin\initdb.exe" -D $cluster --auth=trust --username=postgres --encoding=UTF8 | Out-Null
    Assert-Command
    $process = Start-Process "$pgBin\pg_ctl.exe" -ArgumentList @('-D', ('"{0}"' -f $cluster), '-l', ('"{0}\server.log"' -f $cluster), '-o', '"-p 55432 -F -h 127.0.0.1"', '-w', 'start') -WindowStyle Hidden -PassThru
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw 'Cannot start isolated test cluster.' }
    $started = $true
    & "$pgBin\psql.exe" -X -w -h 127.0.0.1 -p 55432 -U postgres -d postgres -v ON_ERROR_STOP=1 -c 'CREATE ROLE crabsense_test LOGIN SUPERUSER;'
    Assert-Command
    & "$pgBin\createdb.exe" -h 127.0.0.1 -p 55432 -U postgres -O crabsense_test crabsense_wf01_integration
    Assert-Command
    $env:ConnectionStrings__DefaultConnection = 'Host=127.0.0.1;Port=55432;Database=crabsense_wf01_integration;Username=crabsense_test'
    & dotnet ef database update --project src/CrabSenseBE.Infrastructure --startup-project src/CrabSenseBE.Api --context AppDbContext --configuration Release --no-build
    Assert-Command
    $env:CRABSENSE_WF01_TEST_DB = $env:ConnectionStrings__DefaultConnection
    & dotnet test tests/CrabSenseBE.UnitTests -c Release --no-restore --filter 'FullyQualifiedName~Wf01StaffReassignmentPostgresTests' --logger 'trx;LogFileName=round3-staff.trx' --results-directory D:/CrabSense/outputs/round3-postgres-staff
    Assert-Command
    [xml]$report = Get-Content D:/CrabSense/outputs/round3-postgres-staff/round3-staff.trx -Raw
    $counts = $report.TestRun.ResultSummary.Counters
    if ([int]$counts.passed -ne 3 -or [int]$counts.notExecuted -ne 0 -or [int]$counts.failed -ne 0) { throw 'Expected exactly three executed passes.' }
}
finally {
    $env:ConnectionStrings__DefaultConnection = $previousConnection
    $env:CRABSENSE_WF01_TEST_DB = $previousTestDb
    if ($started) { & "$pgBin\pg_ctl.exe" -D $cluster stop -m fast -w | Out-Null }
    if (Test-Path -LiteralPath $cluster) {
        $resolved = (Resolve-Path -LiteralPath $cluster).Path
        $tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\','/')
        if ((Split-Path $resolved -Parent) -ne $tempRoot -or (Split-Path $resolved -Leaf) -notmatch '^crabsense-round3-[a-f0-9]{32}$' -or (Test-Path -LiteralPath (Join-Path $resolved 'postmaster.pid'))) { throw 'Unsafe test cleanup path.' }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
