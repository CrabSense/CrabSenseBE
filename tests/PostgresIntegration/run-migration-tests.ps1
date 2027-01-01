param(
    [string]$PostgresBin = "",
    [int]$Port = 55440,
    [string]$MigrationBundle = "",
    [switch]$UseExistingBuild,
    [string]$RecoveryEvidenceDirectory = ""
)

$ErrorActionPreference = "Stop"
$windows = [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT
$exe = if ($windows) { ".exe" } else { "" }
if ([string]::IsNullOrWhiteSpace($PostgresBin)) {
    if ($windows) {
        $PostgresBin = Get-ChildItem "C:\Program Files\PostgreSQL" -Directory -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName "bin" } |
            Where-Object { Test-Path (Join-Path $_ "initdb.exe") } |
            Select-Object -First 1
    } else {
        $pgConfig = Get-Command pg_config -ErrorAction SilentlyContinue
        if ($pgConfig) { $PostgresBin = (& $pgConfig.Source --bindir).Trim() }
    }
}
if ([string]::IsNullOrWhiteSpace($PostgresBin)) { throw "PostgreSQL binaries not found." }
$initdb = Join-Path $PostgresBin "initdb$exe"
$pgctl = Join-Path $PostgresBin "pg_ctl$exe"
$createdb = Join-Path $PostgresBin "createdb$exe"
$psql = Join-Path $PostgresBin "psql$exe"
foreach ($binary in @($initdb, $pgctl, $createdb, $psql)) {
    if (!(Test-Path $binary)) { throw "Missing binary: $binary" }
}
$data = Join-Path ([System.IO.Path]::GetTempPath()) ("crabsense-migration-" + [Guid]::NewGuid().ToString("N"))
$oldConnection = $env:ConnectionStrings__DefaultConnection
$oldEnvironment = $env:ASPNETCORE_ENVIRONMENT
$oldDotnetEnvironment = $env:DOTNET_ENVIRONMENT
$oldJwt = $env:Jwt__Secret
$started = $false
function Assert-Exit([string]$Message) {
    if ($LASTEXITCODE -ne 0) { throw "$Message (exit $LASTEXITCODE)" }
}
function Invoke-Psql([string]$Database, [string]$Sql) {
    $output = $Sql | & $psql -X -q -v ON_ERROR_STOP=1 -h 127.0.0.1 -p $Port -U postgres -d $Database -At 2>&1
    if ($LASTEXITCODE -ne 0) {
        $exit = $LASTEXITCODE
        throw "SQL assertion failed for $Database (exit $exit): $($output -join [Environment]::NewLine)"
    }
    return ($output -join "`n").Trim()
}
function Update-Database([string]$Database, [string]$Target = "") {
    $env:ConnectionStrings__DefaultConnection = "Host=127.0.0.1;Port=$Port;Database=$Database;Username=postgres"
    if ($MigrationBundle -and !$Target) {
        # Test the same self-contained artifact and environment-based connection
        # used on VPS. Historical target/rollback checks still use EF CLI.
        $bundle = (Resolve-Path $MigrationBundle).Path
        $oldAspRoot = $env:ASPNETCORE_CONTENTROOT
        $oldDotnetRoot = $env:DOTNET_CONTENTROOT
        Push-Location (Split-Path $bundle -Parent)
        try {
            $env:ASPNETCORE_CONTENTROOT = (Get-Location).Path
            $env:DOTNET_CONTENTROOT = (Get-Location).Path
            & $bundle
            Assert-Exit "EF bundle update failed for $Database"
        }
        finally {
            Pop-Location
            $env:ASPNETCORE_CONTENTROOT = $oldAspRoot
            $env:DOTNET_CONTENTROOT = $oldDotnetRoot
        }
        return
    }
    $arguments = @("ef","database","update")
    if ($Target) { $arguments += $Target }
    $arguments += @("--project","src/CrabSenseBE.Infrastructure/CrabSenseBE.Infrastructure.csproj",
        "--startup-project","src/CrabSenseBE.Api/CrabSenseBE.Api.csproj",
        "--context","AppDbContext","--configuration","Release","--no-build")
    & dotnet @arguments
    Assert-Exit "EF database update failed for $Database"
}

try {
    & $initdb -D $data --auth=trust --username=postgres --encoding=UTF8 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "initdb failed (exit $LASTEXITCODE)" }
    $serverLog = Join-Path $data "server.log"
    $serverOptions = "-p $Port -F -h 127.0.0.1"
    # Ubuntu packages default to /var/run/postgresql, which the runner may not own.
    # All test clients use TCP; do not create a system Unix-domain socket.
    if (!$windows) { $serverOptions += " -c unix_socket_directories=" }
    if ($windows) {
        # A redirected PowerShell pipeline can wait for postgres to close the
        # inherited output handle. Wait only for the pg_ctl process itself.
        $pgArgs = @('-D', ('"{0}"' -f $data), '-l', ('"{0}"' -f $serverLog),
            '-o', ('"{0}"' -f $serverOptions), '-w', '-t', '60', 'start')
        $startup = Start-Process -FilePath $pgctl -ArgumentList $pgArgs -WindowStyle Hidden -PassThru
        $startup.WaitForExit()
        $startExitCode = $startup.ExitCode
    } else {
        & $pgctl -D $data -l $serverLog -o $serverOptions -w -t 60 start
        $startExitCode = $LASTEXITCODE
    }
    if ($startExitCode -ne 0) {
        if (Test-Path $serverLog) { Get-Content $serverLog | Write-Host }
        throw "PostgreSQL test server failed to start; see server.log above."
    }
    $started = $true

    Write-Host "===== ISOLATED POSTGRESQL VERSION ====="

    $serverVersion = Invoke-Psql "postgres" "SHOW server_version;"
    $serverVersionNumber = Invoke-Psql "postgres" "SHOW server_version_num;"

    Write-Host "POSTGRESQL_SERVER_VERSION=$serverVersion"
    Write-Host "POSTGRESQL_SERVER_VERSION_NUM=$serverVersionNumber"
    Write-Host "POSTGRESQL_BIN_DIRECTORY=$PostgresBin"

    & $psql -X -q -v ON_ERROR_STOP=1 -h 127.0.0.1 -p $Port -U postgres -d postgres -c "SELECT 1"
    if ($LASTEXITCODE -ne 0) { throw "PostgreSQL TCP readiness check failed." }
    $env:ASPNETCORE_ENVIRONMENT = "Production"
    $env:DOTNET_ENVIRONMENT = "Production"
    $env:Jwt__Secret = "migration-test-only-local-secret-not-for-production-2026"

    # CI has just built the same commit via dotnet ef migrations bundle.
    # Keep standalone execution unchanged and fall back to build if outputs are missing.
    $apiAssembly = "src/CrabSenseBE.Api/bin/Release/net8.0/CrabSenseBE.Api.dll"
    $migrationAssembly = "src/CrabSenseBE.Infrastructure/bin/Release/net8.0/CrabSenseBE.Infrastructure.dll"
    if ($UseExistingBuild -and $MigrationBundle -and (Test-Path $apiAssembly) -and (Test-Path $migrationAssembly)) {
        Write-Host "Reusing Release assemblies from current CI migration bundle build."
    } else {
        & dotnet build src/CrabSenseBE.Api/CrabSenseBE.Api.csproj -c Release --no-restore
        Assert-Exit "Could not compile migration assembly"
    }

    & $createdb -h 127.0.0.1 -p $Port -U postgres clean_migration
    Assert-Exit "Could not create clean database"
    Update-Database "clean_migration"

    # Build an actual previous EF schema, not a hand-written subset.
    & $createdb -h 127.0.0.1 -p $Port -U postgres legacy_migration
    Assert-Exit "Could not create legacy database"
    Update-Database "legacy_migration" "20260924164600_TrainingDataEvents"
    $fixture = @'
INSERT INTO be."SyncInboxItems"
("Id","IdempotencyKey","EntityType","EntityId","OperationType","PayloadJson","Status","ReceivedAt","ProcessedAt")
VALUES
('60000000-0000-0000-0000-000000000001','legacy-key','crab','legacy-crab','create_crab','{}','processed',now(),now());
'@
    $fixture | & $psql -X -q -v ON_ERROR_STOP=1 -h 127.0.0.1 -p $Port -U postgres -d legacy_migration | Out-Null
    Assert-Exit "Could not insert legacy inbox evidence"

    # Validate the historic EdgeCommands duplicate-table fix against a populated inbox.
    Update-Database "legacy_migration" "20260926075139_EdgeCommands"
    Update-Database "legacy_migration" "20260924164600_TrainingDataEvents"
    $inboxBeforeUpgrade = Invoke-Psql "legacy_migration" 'SELECT "Status" FROM be."SyncInboxItems" WHERE "IdempotencyKey" = ''legacy-key'';'
    if ($inboxBeforeUpgrade -ne "processed") { throw "EdgeCommands rollback removed or changed the earlier sync inbox." }
    Update-Database "legacy_migration" "20260926075139_EdgeCommands"

    # Some deployed developer schemas retained the nullable FoodResponse field.
    Invoke-Psql "legacy_migration" 'ALTER TABLE be."TrainingLabels" ADD COLUMN IF NOT EXISTS "FoodResponse" text NULL;' | Out-Null
    Invoke-Psql "legacy_migration" 'INSERT INTO be."TrainingLabels" ("Id","LabelSource","LabeledAt","CreatedAt","FoodResponse") VALUES (''60000000-0000-0000-0000-000000000002'',''legacy'',now(),now(),''legacy-label'');' | Out-Null
    Update-Database "legacy_migration" "20261003105028_AddFrozenCrabItems"
    $legacyLabel = Invoke-Psql "legacy_migration" 'SELECT "FoodResponse" FROM be."TrainingLabels" WHERE "Id" = ''60000000-0000-0000-0000-000000000002'';'
    if ($legacyLabel -ne "legacy-label") { throw "Legacy training annotation was lost: $legacyLabel" }

    # Reproduce the old missing-table condition only in this disposable test DB.
    Invoke-Psql "legacy_migration" 'DROP TABLE be."FrozenCrabItems";' | Out-Null
    Update-Database "legacy_migration" "20261007084724_RepairMissingFrozenCrabItems"
    $repairedTable = Invoke-Psql "legacy_migration" 'SELECT to_regclass(''be."FrozenCrabItems"'') IS NOT NULL;'
    if ($repairedTable -ne "t") { throw "FrozenCrabItems repair did not restore the missing table." }
    $repairIndexes = Invoke-Psql "legacy_migration" 'SELECT count(*) FROM pg_indexes WHERE schemaname = ''be'' AND tablename = ''FrozenCrabItems'' AND indexname IN (''IX_FrozenCrabItems_BarcodeValue'', ''IX_FrozenCrabItems_CrabId'', ''IX_FrozenCrabItems_FrozenLotId'', ''IX_FrozenCrabItems_HarvestLineId'');'
    if ($repairIndexes -ne "4") { throw "FrozenCrabItems repair indexes incomplete: $repairIndexes" }
    Update-Database "legacy_migration" "20261003105028_AddFrozenCrabItems"
    if ((Invoke-Psql "legacy_migration" 'SELECT to_regclass(''be."FrozenCrabItems"'') IS NOT NULL;') -ne "t") { throw "Repair rollback removed the earlier inventory table." }

    Update-Database "legacy_migration" "20261112081944_AddAlertIncidentIdentity"
    Invoke-Psql "legacy_migration" @'
INSERT INTO be."EdgeCommands" ("Id","DeviceCode","Command","Channel","Status","CreatedAt","ExpiresAt","AttemptCount","ConcurrencyVersion","RequestSource")
VALUES ('60000000-0000-0000-0000-000000000003','legacy-esp','on','1','pending',now(),now()+interval '5 minutes',0,0,'manual');
'@ | Out-Null
    # Simulate a deployed schema where the original undiscovered migration SQL was applied manually.
    # Existing area assignment and metadata must survive the new additive repair.
    Invoke-Psql "legacy_migration" @'
ALTER TABLE be."Devices"
    ADD COLUMN IF NOT EXISTS "Name" text NULL,
    ADD COLUMN IF NOT EXISTS "MacAddress" varchar(64) NULL,
    ADD COLUMN IF NOT EXISTS "IpAddress" varchar(64) NULL,
    ADD COLUMN IF NOT EXISTS "FarmingAreaId" uuid NULL;
INSERT INTO be."FarmingAreas" ("Id","Code","Name","Address","IsActive","Status","CreatedAt")
VALUES ('60000000-0000-0000-0000-000000000090','DEVICE-LEGACY-AREA','Legacy camera area','test',true,'Active',now());
INSERT INTO be."Devices" ("Id","DeviceCode","DeviceType","Status","EdgeState","CreatedAt","Name","MacAddress","IpAddress","FarmingAreaId")
VALUES ('60000000-0000-0000-0000-000000000091','legacy-camera','camera','Offline','Approved',now(),
        'Legacy camera','00:11:22:33:44:55','192.0.2.10','60000000-0000-0000-0000-000000000090');
'@ | Out-Null

    # Simulate the historical DevDbBootstrap column drift on a disposable DB.
    Update-Database "legacy_migration" "20261113120000_DiscoverControllerPorts"
    Invoke-Psql "legacy_migration" @'
ALTER TABLE be."Alerts" ALTER COLUMN "IncidentId" TYPE varchar(64);
INSERT INTO be."Alerts" ("Id","IncidentId","Message","Severity","Status","OccurrenceCount","CreatedAt")
VALUES ('60000000-0000-0000-0000-000000000004','legacy-incident','legacy alert','Warning','Active',1,now());
'@ | Out-Null
    # 2026-12-02 13:20 (+07): chỉ nâng đến migration sửa IncidentId, vì lùi từ bản mới nhất
    # sẽ đi qua ReconcileCrabLotInspectionSchema (cố ý không cho hoàn tác).
    Update-Database "legacy_migration" "20261113123000_RepairAlertIncidentIdText"
    $incidentType = Invoke-Psql "legacy_migration" 'SELECT data_type FROM information_schema.columns WHERE table_schema = ''be'' AND table_name = ''Alerts'' AND column_name = ''IncidentId'';'
    if ($incidentType -ne "text") { throw "Legacy IncidentId was not repaired: $incidentType" }
    $legacyIncident = Invoke-Psql "legacy_migration" 'SELECT "IncidentId" FROM be."Alerts" WHERE "Id" = ''60000000-0000-0000-0000-000000000004'';'
    if ($legacyIncident -ne "legacy-incident") { throw "Incident repair lost existing data." }
    Invoke-Psql "legacy_migration" @'
UPDATE be."Alerts" SET "IncidentId" = repeat('x', 120)
WHERE "Id" = '60000000-0000-0000-0000-000000000004';
'@ | Out-Null
    $longIncident = Invoke-Psql "legacy_migration" 'SELECT length("IncidentId") FROM be."Alerts" WHERE "Id" = ''60000000-0000-0000-0000-000000000004'';'
    if ($longIncident -ne "120") { throw "Long incident identity failed after repair." }
    Update-Database "legacy_migration" "20261113120000_DiscoverControllerPorts"
    $rollbackIncident = Invoke-Psql "legacy_migration" 'SELECT length("IncidentId") FROM be."Alerts" WHERE "Id" = ''60000000-0000-0000-0000-000000000004'';'
    if ($rollbackIncident -ne "120") { throw "Incident repair rollback narrowed the column." }
    Update-Database "legacy_migration"
    $legacyCommand = Invoke-Psql "legacy_migration" 'SELECT "Status" || ''|'' || ("CommandSequence" > 0)::text FROM be."EdgeCommands" WHERE "Id" = ''60000000-0000-0000-0000-000000000003'';'
    if ($legacyCommand -ne "superseded|true") { throw "Legacy pending command was not safely retired: $legacyCommand" }
    $legacyRow = Invoke-Psql "legacy_migration" 'SELECT "IdempotencyKey" || ''|'' || coalesce("ActorUserId"::text,''NULL'') || ''|'' || "RequestHash" || ''|'' || "Status" FROM be."SyncInboxItems" WHERE "IdempotencyKey" = ''legacy-key'';'
    if ($legacyRow -ne "legacy-key|NULL||processed") { throw "Legacy inbox history changed: $legacyRow" }
    $finalLegacyLabel = Invoke-Psql "legacy_migration" 'SELECT "FoodResponse" FROM be."TrainingLabels" WHERE "Id" = ''60000000-0000-0000-0000-000000000002'';'
    if ($finalLegacyLabel -ne "legacy-label") { throw "Legacy training annotation changed after full upgrade: $finalLegacyLabel" }
    # Synthetic receipt constraints only in the disposable migration cluster.
    Invoke-Psql "clean_migration" @'
BEGIN;
INSERT INTO be."CrabLotCreateReceipts"
 ("Id","OwnerId","RequestKey","Fingerprint","ResponseJson","CrabLotId","CreatedAt")
 VALUES ('00000000-0000-0000-0000-000000000001','00000000-0000-0000-0000-000000000011','test-key',repeat('a',64),'{}','00000000-0000-0000-0000-000000000021',now());
DO $$
BEGIN
  BEGIN
    INSERT INTO be."CrabLotCreateReceipts"
      ("Id","OwnerId","RequestKey","Fingerprint","ResponseJson","CrabLotId","CreatedAt")
      VALUES ('00000000-0000-0000-0000-000000000002','00000000-0000-0000-0000-000000000011','test-key',repeat('b',64),'{}','00000000-0000-0000-0000-000000000022',now());
    RAISE EXCEPTION 'Duplicate owner/key accepted';
  EXCEPTION WHEN unique_violation THEN NULL;
  END;
  INSERT INTO be."CrabLotCreateReceipts"
    ("Id","OwnerId","RequestKey","Fingerprint","ResponseJson","CrabLotId","CreatedAt")
    VALUES ('00000000-0000-0000-0000-000000000003','00000000-0000-0000-0000-000000000012','test-key',repeat('c',64),'{}','00000000-0000-0000-0000-000000000023',now());
END $$;
ROLLBACK;
DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM be."CrabLotCreateReceipts" WHERE "RequestKey" = 'test-key') THEN
    RAISE EXCEPTION 'Receipt rollback failed';
  END IF;
END $$;
'@ | Out-Null
    Write-Output "CRAB_LOT_RECEIPT_CONSTRAINT_ROLLBACK_PASSED=1"

    $cleanHistory = Invoke-Psql "clean_migration" 'SELECT "MigrationId" FROM be."__EFMigrationsHistory" ORDER BY "MigrationId";'
    $legacyHistory = Invoke-Psql "legacy_migration" 'SELECT "MigrationId" FROM be."__EFMigrationsHistory" ORDER BY "MigrationId";'
    if ($cleanHistory -ne $legacyHistory) { throw "Clean and upgraded migration history differ." }
    foreach ($dbName in @("clean_migration","legacy_migration")) {
        Invoke-Psql $dbName @'
DO $device_repair$
DECLARE
    a uuid := gen_random_uuid();
    d uuid := gen_random_uuid();
BEGIN
    IF (SELECT count(*) FROM information_schema.columns WHERE table_schema='be' AND table_name='Devices'
        AND ((column_name='Name' AND data_type='text') OR
             (column_name IN ('MacAddress','IpAddress') AND data_type='character varying' AND character_maximum_length=64) OR
             (column_name='FarmingAreaId' AND data_type='uuid')) AND is_nullable='YES') <> 4
        THEN RAISE EXCEPTION 'Device metadata schema incomplete'; END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_indexes WHERE schemaname='be' AND tablename='Devices' AND indexname='IX_Devices_FarmingAreaId')
        THEN RAISE EXCEPTION 'Device area index missing'; END IF;
    INSERT INTO be."FarmingAreas" ("Id","Code","Name","Address","IsActive","Status","CreatedAt")
        VALUES (a,'DEVICE-REPAIR-CI','Test device area','test',true,'Active',now());
    INSERT INTO be."Devices" ("Id","DeviceCode","DeviceType","Status","EdgeState","CreatedAt","Name","MacAddress","IpAddress","FarmingAreaId")
        VALUES (d,'device-repair-ci','camera','Offline','Approved',now(),'CI camera','00:11:22:33:44:66','192.0.2.11',a);
    BEGIN
        UPDATE be."Devices" SET "FarmingAreaId"=gen_random_uuid() WHERE "Id"=d;
        RAISE EXCEPTION 'Invalid device area accepted';
    EXCEPTION WHEN foreign_key_violation THEN NULL;
    END;
    DELETE FROM be."FarmingAreas" WHERE "Id"=a;
    IF NOT EXISTS (SELECT 1 FROM be."Devices" WHERE "Id"=d AND "FarmingAreaId" IS NULL AND "Name"='CI camera')
        THEN RAISE EXCEPTION 'Device did not survive area deletion with null assignment'; END IF;
END $device_repair$;
'@ | Out-Null
    }
    $devicePreserved = Invoke-Psql "legacy_migration" @'
SELECT "Name" || '|' || "MacAddress" || '|' || "IpAddress" || '|' || "FarmingAreaId"::text
FROM be."Devices" WHERE "Id"='60000000-0000-0000-0000-000000000091';
'@
    if ($devicePreserved -ne "Legacy camera|00:11:22:33:44:55|192.0.2.10|60000000-0000-0000-0000-000000000090") {
        throw "Existing device metadata or area assignment changed: $devicePreserved"
    }
    Write-Output "DEVICE_AREA_SCHEMA_REPAIR_PASSED=1"
    # Test the actual migrated EF schema (not a handcrafted fixture schema).
    Invoke-Psql "clean_migration" @'
DO $$
DECLARE
    admin_id uuid := '70000000-0000-0000-0000-000000000001';
    manager_id uuid := '70000000-0000-0000-0000-000000000002';
    staff_id uuid := '70000000-0000-0000-0000-000000000003';
    area_a uuid := '70000000-0000-0000-0000-000000000010';
    area_b uuid := '70000000-0000-0000-0000-000000000020';
    cmd_a uuid := '70000000-0000-0000-0000-000000000101';
    cmd_b uuid := '70000000-0000-0000-0000-000000000102';
    cmd_other uuid := '70000000-0000-0000-0000-000000000103';
    cmd_alloff uuid := '70000000-0000-0000-0000-000000000104';
    seq_a bigint;
    seq_b bigint;
BEGIN
    INSERT INTO be."AppUsers" ("Id","Username","Email","FullName","PasswordHash","Role","IsActive","CreatedAt","TokenVersion","RefreshTokenVersion")
    VALUES (admin_id,'test-fa','fa@example.test','FA','test','FarmAdministrator',true,now(),0,0),
           (manager_id,'test-fm','fm@example.test','FM','test','FarmManager',true,now(),0,0),
           (staff_id,'test-fs','fs@example.test','FS','test','FarmStaff',true,now(),0,0);
    INSERT INTO be."FarmingAreas" ("Id","Code","Name","Address","IsActive","Status","CreatedAt")
    VALUES (area_a,'TEST-AREA-A','Area A','test',true,'Active',now()),
           (area_b,'TEST-AREA-B','Area B','test',true,'Active',now());
    INSERT INTO be."FarmManagerAssignments" ("Id","ManagerUserId","FarmingAreaId","AssignedByUserId","CreatedAt")
    VALUES ('70000000-0000-0000-0000-000000000030',manager_id,area_a,admin_id,now());

    BEGIN
        INSERT INTO be."FarmStaffAssignments" ("Id","StaffUserId","ManagerUserId","FarmingAreaId","AssignedByUserId","CreatedAt")
        VALUES ('70000000-0000-0000-0000-000000000040',staff_id,manager_id,area_b,admin_id,now());
        RAISE EXCEPTION 'Mismatched manager-area pair accepted';
    EXCEPTION WHEN foreign_key_violation THEN
        NULL;
    END;
    INSERT INTO be."FarmStaffAssignments" ("Id","StaffUserId","ManagerUserId","FarmingAreaId","AssignedByUserId","CreatedAt")
    VALUES ('70000000-0000-0000-0000-000000000040',staff_id,manager_id,area_a,admin_id,now());
    BEGIN
        DELETE FROM be."FarmManagerAssignments" WHERE "ManagerUserId"=manager_id AND "FarmingAreaId"=area_a;
        RAISE EXCEPTION 'Assignment with dependent staff was deleted';
    EXCEPTION WHEN foreign_key_violation OR restrict_violation THEN NULL;
    END;

    INSERT INTO be."NotificationRules" ("Id","TypeCode","DisplayName","IsEnabled","RecipientRoles","ScopeByArea","ChannelCodes","CreatedAt","FarmingAreaId")
    VALUES ('70000000-0000-0000-0000-000000000050','scope-test','Test',true,'FarmAdministrator',true,'in_app',now(),NULL),
           ('70000000-0000-0000-0000-000000000051','scope-test','Test',false,'FarmAdministrator',true,'in_app',now(),area_a),
           ('70000000-0000-0000-0000-000000000052','scope-test','Test',true,'FarmAdministrator',true,'in_app',now(),area_b);
    BEGIN
        INSERT INTO be."NotificationRules" ("Id","TypeCode","DisplayName","IsEnabled","RecipientRoles","ScopeByArea","ChannelCodes","CreatedAt","FarmingAreaId")
        VALUES ('70000000-0000-0000-0000-000000000053','scope-test','Test',true,'FarmAdministrator',true,'in_app',now(),area_a);
        RAISE EXCEPTION 'Duplicate area rule accepted';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;

    INSERT INTO be."EdgeCommands" ("Id","DeviceCode","Command","Channel","Status","CreatedAt","ExpiresAt","AttemptCount","ConcurrencyVersion","RequestSource")
    VALUES (cmd_a,'test-esp','on','1','delivered',now(),now()+interval '5 minutes',1,0,'manual')
    RETURNING "CommandSequence" INTO seq_a;
    INSERT INTO be."EdgeCommands" ("Id","DeviceCode","Command","Channel","Status","CreatedAt","ExpiresAt","AttemptCount","ConcurrencyVersion","RequestSource")
    VALUES (cmd_other,'test-esp','on','2','pending',now(),now()+interval '5 minutes',0,0,'manual');
    INSERT INTO be."EdgeCommands" ("Id","DeviceCode","Command","Channel","Status","CreatedAt","ExpiresAt","AttemptCount","ConcurrencyVersion","RequestSource")
    VALUES (cmd_b,'test-esp','off','1','pending',now(),now()+interval '5 minutes',0,0,'manual')
    RETURNING "CommandSequence" INTO seq_b;
    IF seq_a <= 0 OR seq_b <= seq_a THEN RAISE EXCEPTION 'Sequence is not monotonic'; END IF;
    IF NOT EXISTS (SELECT 1 FROM be."EdgeCommands" WHERE "Id"=cmd_a AND "Status"='superseded'
        AND "SupersededByCommandId"=cmd_b AND "ConcurrencyVersion"=1 AND "DeliveryAttemptId" IS NULL)
        THEN RAISE EXCEPTION 'Older same-channel command not invalidated'; END IF;
    IF NOT EXISTS (SELECT 1 FROM be."EdgeCommands" WHERE "Id"=cmd_other AND "Status"='pending')
        THEN RAISE EXCEPTION 'Unrelated channel was incorrectly superseded'; END IF;
    INSERT INTO be."EdgeCommands" ("Id","DeviceCode","Command","Channel","Status","CreatedAt","ExpiresAt","AttemptCount","ConcurrencyVersion","RequestSource")
    VALUES (cmd_alloff,'test-esp','alloff',NULL,'pending',now(),now()+interval '5 minutes',0,0,'manual');
    IF EXISTS (SELECT 1 FROM be."EdgeCommands" WHERE "DeviceCode"='test-esp' AND "Id"<>cmd_alloff
        AND "Status" IN ('pending','delivered'))
        THEN RAISE EXCEPTION 'Alloff did not invalidate older commands'; END IF;
END $$;
'@ | Out-Null
    Invoke-Psql "clean_migration" @'
DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FK_Customers_FarmingAreas_FarmingAreaId')
        THEN RAISE EXCEPTION 'Customer area ownership FK missing'; END IF;
    BEGIN
        INSERT INTO be."Customers" ("Id","Name","CustomerType","IsActive","CreatedAt","FarmingAreaId")
        VALUES ('70000000-0000-0000-0000-000000000080','Customer','retail',true,now(),'70000000-0000-0000-0000-000000000099');
        RAISE EXCEPTION 'Invalid customer area accepted';
    EXCEPTION WHEN foreign_key_violation THEN NULL;
    END;
END $$;
'@ | Out-Null
    Invoke-Psql "clean_migration" @'
DO $$
DECLARE
    area_a uuid := '70000000-0000-0000-0000-000000000010';
    area_b uuid := '70000000-0000-0000-0000-000000000020';
    sensor_a uuid := '70000000-0000-0000-0000-000000000201';
    sensor_b uuid := '70000000-0000-0000-0000-000000000202';
BEGIN
    INSERT INTO be."FarmSettings" ("Id","Key","Value","Category","CreatedAt","FarmingAreaId")
    VALUES (gen_random_uuid(),'scope-test','A','general',now(),area_a),
           (gen_random_uuid(),'scope-test','B','general',now(),area_b);
    BEGIN
        INSERT INTO be."FarmSettings" ("Id","Key","Value","Category","CreatedAt","FarmingAreaId")
        VALUES (gen_random_uuid(),'scope-test','duplicate','general',now(),area_a);
        RAISE EXCEPTION 'Duplicate farm area setting accepted';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    INSERT INTO be."Sensors" ("Id","SensorCode","SensorType","IsActive","CreatedAt")
    VALUES (sensor_a,'schema-sensor-a','PH',true,now()),
           (sensor_b,'schema-sensor-b','PH',true,now());
    BEGIN
        INSERT INTO be."Sensors" ("Id","SensorCode","SensorType","IsActive","CreatedAt")
        VALUES (gen_random_uuid(),'schema-sensor-a','PH',true,now());
        RAISE EXCEPTION 'Duplicate SensorCode accepted';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    IF to_regclass('be."SensorCalibrations"') IS NULL OR to_regclass('be."SensorDiagnosticRuns"') IS NULL THEN
        RAISE EXCEPTION 'Sensor management tables missing';
    END IF;
    INSERT INTO be."WaterMeasurements" ("Id","SensorId","Value","MeasuredAt","Source","CreatedAt","EdgeEventKey")
    VALUES (gen_random_uuid(),sensor_a,7.2,now(),'edge:test',now(),repeat('A',64)),
           (gen_random_uuid(),sensor_b,7.3,now(),'edge:test',now(),repeat('A',64));
    BEGIN
        INSERT INTO be."WaterMeasurements" ("Id","SensorId","Value","MeasuredAt","Source","CreatedAt","EdgeEventKey")
        VALUES (gen_random_uuid(),sensor_a,7.4,now(),'edge:test',now(),repeat('A',64));
        RAISE EXCEPTION 'Concurrent replay index missing';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    INSERT INTO be."UserPushTokens" ("Id","UserId","Token","Platform","IsActive","LastSeenAt","CreatedAt")
    VALUES (gen_random_uuid(),'70000000-0000-0000-0000-000000000001','same-device-token','android',true,now(),now());
    BEGIN
        INSERT INTO be."UserPushTokens" ("Id","UserId","Token","Platform","IsActive","LastSeenAt","CreatedAt")
        VALUES (gen_random_uuid(),'70000000-0000-0000-0000-000000000002','same-device-token','android',true,now(),now());
        RAISE EXCEPTION 'Active push token shared across accounts';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='FK_FrozenCrabItems_OutboundTransaction')
        THEN RAISE EXCEPTION 'Frozen outbound FK missing'; END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema='be'
        AND table_name='BackupScheduleSettings' AND column_name='LastAttemptSlotUtc')
        THEN RAISE EXCEPTION 'Backup schedule execution history missing'; END IF;
END $$;
'@ | Out-Null
    Invoke-Psql "clean_migration" @'
DO $$
DECLARE
    row_id uuid := gen_random_uuid();
    box_id uuid := gen_random_uuid();
    version_after bigint;
    affected integer;
BEGIN
    INSERT INTO be."FarmingRows" ("Id","FarmingAreaId","Code","Name","Capacity","SortOrder","Status","IsActive","CreatedAt")
    VALUES (row_id,'70000000-0000-0000-0000-000000000010','VERSION-ROW','Version test',2,0,'Active',true,now());
    INSERT INTO be."Boxes" ("Id","FarmingRowId","Code","Status","IsOccupied","CreatedAt")
    VALUES (box_id,row_id,'VERSION-BOX','empty',false,now());
    UPDATE be."Boxes" SET "Status"='maintenance' WHERE "Id"=box_id AND "ConcurrencyVersion"=0
    RETURNING "ConcurrencyVersion" INTO version_after;
    IF version_after <> 1 OR version_after IS NULL THEN RAISE EXCEPTION 'Box version did not advance'; END IF;
    UPDATE be."Boxes" SET "Status"='empty' WHERE "Id"=box_id AND "ConcurrencyVersion"=0;
    GET DIAGNOSTICS affected = ROW_COUNT;
    IF affected <> 0 THEN RAISE EXCEPTION 'Stale box write accepted'; END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname='trg_crabs_state_version' AND NOT tgisinternal)
        THEN RAISE EXCEPTION 'Crab version trigger missing'; END IF;
END $$;
'@ | Out-Null
    # Fresh migrated DB for real HTTP ingest/history test; no production connection.
    & $createdb -h 127.0.0.1 -p $Port -U postgres scoped_history_test
    Assert-Exit "Could not create isolated history database"
    Update-Database "scoped_history_test"
    $oldHistoryDb = $env:CRABSENSE_SCOPED_HISTORY_TEST_DB
    $historyResults = Join-Path $data "history-test-results"
    try {
        $env:CRABSENSE_SCOPED_HISTORY_TEST_DB = "Host=127.0.0.1;Port=$Port;Database=scoped_history_test;Username=postgres"
        & dotnet test tests/CrabSenseBE.UnitTests/CrabSenseBE.UnitTests.csproj -c Release `
            --filter "FullyQualifiedName~ScopedSensorHistoryPostgresTests" `
            --environment "CRABSENSE_SCOPED_HISTORY_TEST_DB=$env:CRABSENSE_SCOPED_HISTORY_TEST_DB" `
            --logger "trx;LogFileName=scoped-history.trx" --results-directory $historyResults
        Assert-Exit "Scoped sensor history HTTP/PostgreSQL test failed"
        [xml]$report = Get-Content (Join-Path $historyResults "scoped-history.trx") -Raw
        $results = @($report.SelectNodes("//*[local-name()='UnitTestResult']"))
        $passed = @($results | Where-Object {
            $_.GetAttribute("testName") -eq "CrabSenseBE.UnitTests.Api.ScopedSensorHistoryPostgresTests.AuthenticatedIngestAndScopedHistoryUseMigratedPostgres" -and
            $_.GetAttribute("outcome") -eq "Passed"
        })
        if ($results.Count -ne 1 -or $passed.Count -ne 1) {
            $reported = @($results | ForEach-Object {
                "$($_.GetAttribute('testName'))=$($_.GetAttribute('outcome'))"
            }) -join ", "
            throw "Expected one passed scoped history test. TRX outcomes: [$reported]."
        }
        Write-Output "SCOPED_SENSOR_HISTORY_HTTP_POSTGRES_PASSED=1"
    }
    finally {
        $env:CRABSENSE_SCOPED_HISTORY_TEST_DB = $oldHistoryDb
    }


    # ============================================
    # WF-01 STEP 06: Stocking authorization
    # ============================================
    #
    # Execute the existing critical stocking tests
    # against a dedicated disposable database.
    #
    # Never use a shared application database.
    # Require actual execution, not skipped tests.

    if ($Port -ne 55440) {
        throw "WF-06 CI verification requires isolated PostgreSQL port 55440."
    }

    Write-Host "===== WF06 POSTGRESQL CRITICAL TESTS ====="

    $wf06Database = "crabsense_wf06_ci"

    $wf06EnvironmentNames = @(
        "CRABSENSE_WF06_TEST_DB",
        "CRABSENSE_WF06_TEST_PROFILE",
        "CRABSENSE_WF06_TEST_CLUSTER",
        "ConnectionStrings__DefaultConnection"
    )

    $wf06PreviousEnvironment = @{}

    foreach ($name in $wf06EnvironmentNames) {
        $wf06PreviousEnvironment[$name] =
            [Environment]::GetEnvironmentVariable(
                $name,
                "Process"
            )
    }

    $wf06Results = Join-Path `
        $data `
        "wf06-test-results"

    try {
        # Verify the temporary server before creating
        # the dedicated stocking test database.
        $wf06ActualCluster = Invoke-Psql `
            "postgres" `
            "SHOW data_directory;"

        $wf06ExpectedCluster =
            [IO.Path]::GetFullPath($data)

        $wf06ActualClusterPath =
            [IO.Path]::GetFullPath(
                $wf06ActualCluster
            )

        if (
            $wf06ExpectedCluster -cne
            $wf06ActualClusterPath
        ) {
            throw "WF-06 PostgreSQL cluster identity mismatch."
        }

        # Verify that the target is not an existing
        # application or previously populated database.
        $wf06ExistingDatabase = Invoke-Psql `
            "postgres" `
            "SELECT COUNT(*) FROM pg_database WHERE datname = 'crabsense_wf06_ci';"

        if ($wf06ExistingDatabase -ne "0") {
            throw "WF-06 isolated database already exists."
        }

        & $createdb `
            -h 127.0.0.1 `
            -p $Port `
            -U postgres `
            $wf06Database

        Assert-Exit "Could not create WF-06 isolated database"

        # Reuse the same migration execution mechanism
        # used by the existing clean and legacy tests.
        Update-Database $wf06Database

        $wf06Identity = Invoke-Psql `
            $wf06Database `
            @'
SELECT current_database() || '|' ||
       current_user || '|' ||
       host(inet_server_addr()) || '|' ||
       inet_server_port()::text;
'@

        $wf06ExpectedIdentity =
            "$wf06Database|postgres|127.0.0.1|$Port"

        if (
            $wf06Identity -ne
            $wf06ExpectedIdentity
        ) {
            throw "WF-06 database identity mismatch."
        }

        Write-Host "WF06 database identity: $wf06Identity"

        $wf06Connection =
            "Host=127.0.0.1;" +
            "Port=$Port;" +
            "Database=$wf06Database;" +
            "Username=postgres;" +
            "SSL Mode=Disable;" +
            "Pooling=false;" +
            "Timeout=5;" +
            "Command Timeout=30"

        $env:CRABSENSE_WF06_TEST_DB =
            $wf06Connection

        $env:CRABSENSE_WF06_TEST_PROFILE =
            "CI"

        $env:CRABSENSE_WF06_TEST_CLUSTER =
            $wf06ExpectedCluster

        $env:ConnectionStrings__DefaultConnection =
            $wf06Connection

        $wf06Filter =
            "FullyQualifiedName~Wf01StockingPostgresTests"

        # Reuse the test assembly compiled by the
        # preceding scoped sensor history test.
        $wf06TestAssembly =
            "tests/CrabSenseBE.UnitTests/bin/Release/net8.0/CrabSenseBE.UnitTests.dll"

        if (!(Test-Path $wf06TestAssembly)) {
            throw "Expected Release test assembly is missing."
        }

        & dotnet test `
            tests/CrabSenseBE.UnitTests/CrabSenseBE.UnitTests.csproj `
            -c Release `
            --no-build `
            --filter $wf06Filter `
            --logger "trx;LogFileName=wf06-stocking.trx" `
            --results-directory $wf06Results

        Assert-Exit "WF-06 PostgreSQL critical tests failed"

        $wf06TrxPath = Join-Path `
            $wf06Results `
            "wf06-stocking.trx"

        if (!(Test-Path $wf06TrxPath)) {
            throw "WF-06 TRX evidence is missing."
        }

        [xml] $wf06Report =
            Get-Content `
                -LiteralPath $wf06TrxPath `
                -Raw

        $wf06Counters =
            $wf06Report.SelectSingleNode(
                "//*[local-name()='ResultSummary']/*[local-name()='Counters']"
            )

        if ($null -eq $wf06Counters) {
            throw "WF-06 TRX counters are missing."
        }

        $wf06ExpectedTests = @(
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Phase2E_ThreeAreas_InspectionStockingApprovalAndClosure",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Phase2D_CreateFault_RollsBackLotReservationAndImage",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Phase2D_CreateFortyThirtyFiveTwentyFive_ReservesExactlyOneHundred",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Phase2D_ConcurrentCreate_RespectsSharedCapacity",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Phase2D_IdempotentCreate_ConcurrentReplayConsumesImageOnce",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Phase2D_CreateMultiArea_PersistsOneLotAndReservations",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Phase2D_AdjustMultiArea_AtomicAndRejectsStaleVersion",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Phase2D_AreasStartIndependently",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.DirectStocking_OnlyLastAreaCompletesLot",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Shortfall_ZeroRegistered_AllMissing",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Shortfall_PartialReduction_CanRegisterRemaining",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.Shortfall_MultipleApprovals_PreservesHistory",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.StartStocking_PersistsCanonicalTimestampsAndPreventsPrematureClosure",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.AssignStocking_ConcurrentRequestsAndPersistenceFailureRemainAtomic",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingPostgresTests.WholeLotInspection_PartialAcceptance_AllocateThenComplete"
        )
        $wf06ExpectedCount = $wf06ExpectedTests.Count

        if (
            [int] $wf06Counters.GetAttribute("total") -ne $wf06ExpectedCount -or
            [int] $wf06Counters.GetAttribute("executed") -ne $wf06ExpectedCount -or
            [int] $wf06Counters.GetAttribute("passed") -ne $wf06ExpectedCount -or
            [int] $wf06Counters.GetAttribute("failed") -ne 0 -or
            [int] $wf06Counters.GetAttribute("notExecuted") -ne 0
        ) {
            throw "WF-06 requires exactly $wf06ExpectedCount executed and passed tests."
        }

        $wf06TestResults = @(
            $wf06Report.SelectNodes(
                "//*[local-name()='UnitTestResult']"
            )
        )


        if ($wf06TestResults.Count -ne $wf06ExpectedCount) {
            throw "Unexpected WF-06 test result count."
        }

        foreach ($expectedTest in $wf06ExpectedTests) {
            $matchingResults = @(
                $wf06TestResults |
                Where-Object {
                    $_.GetAttribute("testName") -ceq $expectedTest -and
                    $_.GetAttribute("outcome") -ceq "Passed"
                }
            )

            if ($matchingResults.Count -ne 1) {
                throw "Missing successful WF-06 test: $expectedTest"
            }

            Write-Host "WF06 PASS: $expectedTest"
        }

        Write-Output "WF06_STOCKING_POSTGRES_TESTS_PASSED=$wf06ExpectedCount"
    }
    finally {
        foreach ($name in $wf06EnvironmentNames) {
            [Environment]::SetEnvironmentVariable(
                $name,
                $wf06PreviousEnvironment[$name],
                "Process"
            )
        }
    }

    # ============================================
    # WF-01 STEP 07: Crab registration and box allocation
    # ============================================
    #
    # Execute the existing critical registration tests
    # against a dedicated disposable database.
    #
    # Never use a shared application database.
    # Require actual execution, not skipped tests.

    if ($Port -ne 55440) {
        throw "WF-07 CI verification requires isolated PostgreSQL port 55440."
    }

    Write-Host "===== WF07 POSTGRESQL CRITICAL TESTS ====="

    $wf07Database = "crabsense_wf07_ci"

    $wf07EnvironmentNames = @(
        "CRABSENSE_WF07_TEST_DB",
        "CRABSENSE_WF07_TEST_PROFILE",
        "CRABSENSE_WF07_TEST_CLUSTER",
        "ConnectionStrings__DefaultConnection"
    )

    $wf07PreviousEnvironment = @{}

    foreach ($name in $wf07EnvironmentNames) {
        $wf07PreviousEnvironment[$name] =
            [Environment]::GetEnvironmentVariable(
                $name,
                "Process"
            )
    }

    $wf07Results = Join-Path `
        $data `
        "wf07-test-results"

    try {
        # Verify the temporary server before creating
        # the dedicated registration test database.
        $wf07ActualCluster = Invoke-Psql `
            "postgres" `
            "SHOW data_directory;"

        $wf07ExpectedCluster =
            [IO.Path]::GetFullPath($data)

        $wf07ActualClusterPath =
            [IO.Path]::GetFullPath(
                $wf07ActualCluster
            )

        if (
            $wf07ExpectedCluster -cne
            $wf07ActualClusterPath
        ) {
            throw "WF-07 PostgreSQL cluster identity mismatch."
        }

        # Verify that the target is not an existing
        # application or previously populated database.
        $wf07ExistingDatabase = Invoke-Psql `
            "postgres" `
            "SELECT COUNT(*) FROM pg_database WHERE datname = 'crabsense_wf07_ci';"

        if ($wf07ExistingDatabase -ne "0") {
            throw "WF-07 isolated database already exists."
        }

        & $createdb `
            -h 127.0.0.1 `
            -p $Port `
            -U postgres `
            $wf07Database

        Assert-Exit "Could not create WF-07 isolated database"

        # Reuse the same migration execution mechanism
        # used by the existing clean and legacy tests.
        Update-Database $wf07Database

        $wf07Identity = Invoke-Psql `
            $wf07Database `
            @'
SELECT current_database() || '|' ||
       current_user || '|' ||
       host(inet_server_addr()) || '|' ||
       inet_server_port()::text;
'@

        $wf07ExpectedIdentity =
            "$wf07Database|postgres|127.0.0.1|$Port"

        if (
            $wf07Identity -ne
            $wf07ExpectedIdentity
        ) {
            throw "WF-07 database identity mismatch."
        }

        Write-Host "WF07 database identity: $wf07Identity"

        $wf07Connection =
            "Host=127.0.0.1;" +
            "Port=$Port;" +
            "Database=$wf07Database;" +
            "Username=postgres;" +
            "SSL Mode=Disable;" +
            "Pooling=false;" +
            "Timeout=5;" +
            "Command Timeout=30"

        $env:CRABSENSE_WF07_TEST_DB =
            $wf07Connection

        $env:CRABSENSE_WF07_TEST_PROFILE =
            "CI"

        $env:CRABSENSE_WF07_TEST_CLUSTER =
            $wf07ExpectedCluster

        $env:ConnectionStrings__DefaultConnection =
            $wf07Connection

        $wf07Filter =
            "FullyQualifiedName~Wf01RegistrationPostgresTests"

        # Reuse the test assembly compiled by the
        # preceding scoped sensor history test.
        $wf07TestAssembly =
            "tests/CrabSenseBE.UnitTests/bin/Release/net8.0/CrabSenseBE.UnitTests.dll"

        if (!(Test-Path $wf07TestAssembly)) {
            throw "Expected Release test assembly is missing."
        }

        & dotnet test `
            tests/CrabSenseBE.UnitTests/CrabSenseBE.UnitTests.csproj `
            -c Release `
            --no-build `
            --filter $wf07Filter `
            --logger "trx;LogFileName=wf07-registration.trx" `
            --results-directory $wf07Results

        Assert-Exit "WF-07 PostgreSQL critical tests failed"

        $wf07TrxPath = Join-Path `
            $wf07Results `
            "wf07-registration.trx"

        if (!(Test-Path $wf07TrxPath)) {
            throw "WF-07 TRX evidence is missing."
        }

        [xml] $wf07Report =
            Get-Content `
                -LiteralPath $wf07TrxPath `
                -Raw

        $wf07Counters =
            $wf07Report.SelectSingleNode(
                "//*[local-name()='ResultSummary']/*[local-name()='Counters']"
            )

        if ($null -eq $wf07Counters) {
            throw "WF-07 TRX counters are missing."
        }

        if (
            [int] $wf07Counters.GetAttribute("total") -ne 2 -or
            [int] $wf07Counters.GetAttribute("executed") -ne 2 -or
            [int] $wf07Counters.GetAttribute("passed") -ne 2 -or
            [int] $wf07Counters.GetAttribute("failed") -ne 0 -or
            [int] $wf07Counters.GetAttribute("notExecuted") -ne 0
        ) {
            throw "WF-07 requires exactly two executed and passed tests."
        }

        $wf07TestResults = @(
            $wf07Report.SelectNodes(
                "//*[local-name()='UnitTestResult']"
            )
        )

        $wf07ExpectedTests = @(
            "CrabSenseBE.UnitTests.Infrastructure.Wf01RegistrationPostgresTests.CT07_04_Registration_ConcurrentRequestsRespectTargetAndBox",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01RegistrationPostgresTests.CT07_05_Registration_PostgresFailureRollsBackEntireBatch"
        )

        if ($wf07TestResults.Count -ne 2) {
            throw "Unexpected WF-07 test result count."
        }

        foreach ($expectedTest in $wf07ExpectedTests) {
            $matchingResults = @(
                $wf07TestResults |
                Where-Object {
                    $_.GetAttribute("testName") -ceq $expectedTest -and
                    $_.GetAttribute("outcome") -ceq "Passed"
                }
            )

            if ($matchingResults.Count -ne 1) {
                throw "Missing successful WF-07 test: $expectedTest"
            }

            Write-Host "WF07 PASS: $expectedTest"
        }

        Write-Output "WF07_REGISTRATION_POSTGRES_TESTS_PASSED=2"
    }
    finally {
        foreach ($name in $wf07EnvironmentNames) {
            [Environment]::SetEnvironmentVariable(
                $name,
                $wf07PreviousEnvironment[$name],
                "Process"
            )
        }
    }

    # ============================================
    # WF-08: Stocking Summary Review and Correction
    # ============================================
    # Dedicated isolated PostgreSQL CI verification.
    # Require exactly five executed and passed tests.

    if ($Port -ne 55440) {
        throw "WF-08 CI verification requires isolated PostgreSQL port 55440."
    }

    Write-Host "===== WF08 POSTGRESQL CRITICAL TESTS ====="

    $wf08Database = "crabsense_wf08_ci"

    $wf08EnvironmentNames = @(
        "CRABSENSE_WF08_TEST_DB",
        "CRABSENSE_WF08_TEST_PROFILE",
        "CRABSENSE_WF08_TEST_CLUSTER",
        "ConnectionStrings__DefaultConnection"
    )

    $wf08PreviousEnvironment = @{}

    foreach ($name in $wf08EnvironmentNames) {
        $wf08PreviousEnvironment[$name] =
            [Environment]::GetEnvironmentVariable(
                $name,
                "Process"
            )
    }

    $wf08Results = Join-Path `
        $data `
        "wf08-test-results"

    try {
        # Verify the temporary server before creating
        # the dedicated stocking summary test database.
        $wf08ActualCluster = Invoke-Psql `
            "postgres" `
            "SHOW data_directory;"

        $wf08ExpectedCluster =
            [IO.Path]::GetFullPath($data)

        $wf08ActualClusterPath =
            [IO.Path]::GetFullPath(
                $wf08ActualCluster
            )

        if (
            $wf08ExpectedCluster -cne
            $wf08ActualClusterPath
        ) {
            throw "WF-08 PostgreSQL cluster identity mismatch."
        }

        # Verify that the target is not an existing
        # application or previously populated database.
        $wf08ExistingDatabase = Invoke-Psql `
            "postgres" `
            "SELECT COUNT(*) FROM pg_database WHERE datname = 'crabsense_wf08_ci';"

        if ($wf08ExistingDatabase -ne "0") {
            throw "WF-08 isolated database already exists."
        }

        & $createdb `
            -h 127.0.0.1 `
            -p $Port `
            -U postgres `
            $wf08Database

        Assert-Exit "Could not create WF-08 isolated database"

        # Reuse the same migration execution mechanism
        # used by the existing clean and legacy tests.
        Update-Database $wf08Database

        $wf08Identity = Invoke-Psql `
            $wf08Database `
            @'
SELECT current_database() || '|' ||
       current_user || '|' ||
       host(inet_server_addr()) || '|' ||
       inet_server_port()::text;
'@

        $wf08ExpectedIdentity =
            "$wf08Database|postgres|127.0.0.1|$Port"

        if (
            $wf08Identity -ne
            $wf08ExpectedIdentity
        ) {
            throw "WF-08 database identity mismatch."
        }

        Write-Host "WF08 database identity: $wf08Identity"

        $wf08Connection =
            "Host=127.0.0.1;" +
            "Port=$Port;" +
            "Database=$wf08Database;" +
            "Username=postgres;" +
            "SSL Mode=Disable;" +
            "Pooling=false;" +
            "Timeout=5;" +
            "Command Timeout=30"

        $env:CRABSENSE_WF08_TEST_DB =
            $wf08Connection

        $env:CRABSENSE_WF08_TEST_PROFILE =
            "CI"

        $env:CRABSENSE_WF08_TEST_CLUSTER =
            $wf08ExpectedCluster

        $env:ConnectionStrings__DefaultConnection =
            $wf08Connection

        $wf08Filter =
            "FullyQualifiedName~Wf01StockingSummaryPostgresTests"

        # Reuse the test assembly compiled by the
        # preceding scoped sensor history test.
        $wf08TestAssembly =
            "tests/CrabSenseBE.UnitTests/bin/Release/net8.0/CrabSenseBE.UnitTests.dll"

        if (!(Test-Path $wf08TestAssembly)) {
            throw "Expected Release test assembly is missing."
        }

        & dotnet test `
            tests/CrabSenseBE.UnitTests/CrabSenseBE.UnitTests.csproj `
            -c Release `
            --no-build `
            --filter $wf08Filter `
            --logger "trx;LogFileName=wf08-stocking-summary.trx" `
            --results-directory $wf08Results

        Assert-Exit "WF-08 PostgreSQL critical tests failed"

        $wf08TrxPath = Join-Path `
            $wf08Results `
            "wf08-stocking-summary.trx"

        if (!(Test-Path $wf08TrxPath)) {
            throw "WF-08 TRX evidence is missing."
        }

        [xml] $wf08Report =
            Get-Content `
                -LiteralPath $wf08TrxPath `
                -Raw

        $wf08Counters =
            $wf08Report.SelectSingleNode(
                "//*[local-name()='ResultSummary']/*[local-name()='Counters']"
            )

        if ($null -eq $wf08Counters) {
            throw "WF-08 TRX counters are missing."
        }

        if (
            [int] $wf08Counters.GetAttribute("total") -ne 10 -or
            [int] $wf08Counters.GetAttribute("executed") -ne 10 -or
            [int] $wf08Counters.GetAttribute("passed") -ne 10 -or
            [int] $wf08Counters.GetAttribute("failed") -ne 0 -or
            [int] $wf08Counters.GetAttribute("notExecuted") -ne 0
        ) {
            throw "WF-08/WF-09 requires exactly ten executed and passed tests."
        }

        $wf08TestResults = @(
            $wf08Report.SelectNodes(
                "//*[local-name()='UnitTestResult']"
            )
        )

        $wf08ExpectedTests = @(
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingSummaryPostgresTests.CT08_01_LegacySnapshot_RemainsReadable",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingSummaryPostgresTests.CT08_02_Authorization_EnforcesRoleOwnershipAndAssignmentScope",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingSummaryPostgresTests.CT08_03_Correction_PreservesRegistrationAndInvalidatesDraft",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingSummaryPostgresTests.CT08_04_Validity_DetectsStalenessAndSnapshotIntegrityFailures",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingSummaryPostgresTests.CT08_05_CorrectionPersistenceFailure_RemainsAtomic",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingSummaryPostgresTests.CT09_01_LegacySubmittedSummaryRemainsReadable",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingSummaryPostgresTests.CT09_02_Review_EnforcesResponsibleManagerAuthorization",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingSummaryPostgresTests.CT09_03_Rejection_PreservesHistoricalRevisions",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingSummaryPostgresTests.CT09_04_Approval_PreservesHistoryAndEnablesIndependentClosure",
            "CrabSenseBE.UnitTests.Infrastructure.Wf01StockingSummaryPostgresTests.CT09_05_ConcurrentReviewAndPersistenceFailure_RemainAtomic"
        )

        if ($wf08TestResults.Count -ne 10) {
            throw "Unexpected WF-08/WF-09 test result count."
        }

        foreach ($expectedTest in $wf08ExpectedTests) {
            $matchingResults = @(
                $wf08TestResults |
                Where-Object {
                    $_.GetAttribute("testName") -ceq $expectedTest -and
                    $_.GetAttribute("outcome") -ceq "Passed"
                }
            )

            if ($matchingResults.Count -ne 1) {
                throw "Missing successful WF-08/WF-09 test: $expectedTest"
            }

            if ($expectedTest -cmatch '\.CT08_') {
                Write-Host "WF08 PASS: $expectedTest"
            }
            else {
                Write-Host "WF09 PASS: $expectedTest"
            }
        }

        Write-Output "WF08_STOCKING_SUMMARY_POSTGRES_TESTS_PASSED=5"
        Write-Output "WF09_STOCKING_SUMMARY_POSTGRES_TESTS_PASSED=5"
        Write-Output "WF08_WF09_STOCKING_SUMMARY_POSTGRES_TESTS_PASSED=10"
    }
    finally {
        foreach ($name in $wf08EnvironmentNames) {
            [Environment]::SetEnvironmentVariable(
                $name,
                $wf08PreviousEnvironment[$name],
                "Process"
            )
        }
    }

    # Recovery drill: a separate target cloned from the isolated migrated fixture.
    # The test validates current_database and the actual cluster data directory
    # before invoking the production backup service; never use a VPS connection.
    & $createdb -h 127.0.0.1 -p $Port -U postgres -T clean_migration recovery_target
    Assert-Exit "Could not create isolated recovery target"
    $oldRecoveryPort = $env:CRABSENSE_RECOVERY_TEST_PORT
    $oldRecoveryDir = $env:CRABSENSE_RECOVERY_TEST_CLUSTER
    $oldRecoveryBin = $env:CRABSENSE_RECOVERY_TEST_PGBIN
    $oldRecoveryEvidence = $env:CRABSENSE_RECOVERY_TEST_EVIDENCE
    # Store only metrics/TRX outside the disposable cluster, never its archive or data.
    if ([string]::IsNullOrWhiteSpace($RecoveryEvidenceDirectory)) {
        $RecoveryEvidenceDirectory = Join-Path ([System.IO.Path]::GetTempPath()) ("crabsense-recovery-evidence-" + [Guid]::NewGuid().ToString("N"))
    }
    $recoveryResults = [System.IO.Path]::GetFullPath($RecoveryEvidenceDirectory)
    $clusterRoot = [System.IO.Path]::GetFullPath($data)
    if ($recoveryResults -eq $clusterRoot -or $recoveryResults.StartsWith($clusterRoot + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Recovery evidence must be outside the disposable PostgreSQL cluster."
    }
    if (Test-Path -LiteralPath $recoveryResults) { throw "Recovery evidence directory must be new." }
    New-Item -ItemType Directory -Path $recoveryResults | Out-Null
    try {
        $env:CRABSENSE_RECOVERY_TEST_PORT = "$Port"
        $env:CRABSENSE_RECOVERY_TEST_CLUSTER = $data
        $env:CRABSENSE_RECOVERY_TEST_PGBIN = $PostgresBin
        $env:CRABSENSE_RECOVERY_TEST_EVIDENCE = $recoveryResults
        & dotnet test tests/CrabSenseBE.UnitTests/CrabSenseBE.UnitTests.csproj -c Release --filter "FullyQualifiedName~DatabaseBackupRecoveryPostgresTests" --logger "trx;LogFileName=recovery.trx" --results-directory $recoveryResults
        Assert-Exit "Isolated backup/recovery test failed"
        [xml]$report = Get-Content (Join-Path $recoveryResults "recovery.trx") -Raw
        $results = @($report.TestRun.Results.UnitTestResult)
        if ($results.Count -ne 1 -or $results[0].outcome -ne "Passed") { throw "Expected one executed and passed recovery test, not a skip." }
        $counters = $report.TestRun.ResultSummary.Counters
        if ([int]$counters.total -ne 1 -or [int]$counters.executed -ne 1 -or [int]$counters.passed -ne 1 -or [int]$counters.failed -ne 0 -or [int]$counters.notExecuted -ne 0) {
            throw "Recovery TRX counters must show exactly one executed pass."
        }
        $metrics = Get-Content -LiteralPath (Join-Path $recoveryResults "recovery-metrics.json") -Raw | ConvertFrom-Json
        if ($metrics.schema_version -ne 1 -or $metrics.scope -cne "isolated_synthetic_postgresql" -or
            $metrics.sha256_verified -isnot [bool] -or !$metrics.sha256_verified -or
            $metrics.restore_includes_safety_backup -isnot [bool] -or !$metrics.restore_includes_safety_backup) {
            throw "Invalid recovery metrics contract."
        }
        foreach ($key in @("backup_ms", "restore_ms", "archive_bytes", "tables")) {
            $value = $metrics.$key
            if (($value -isnot [long] -and $value -isnot [int]) -or $value -le 0) { throw "Missing or invalid recovery metric: $key" }
        }
        if ($metrics.archive_bytes -lt 1024) { throw "Invalid recovery archive size metric." }
        Write-Output ("RECOVERY_DRILL backup_ms={0} restore_ms={1} tables={2} archive_bytes={3} sha256_verified=true restore_includes_safety_backup=true scope=isolated_synthetic_postgresql" -f $metrics.backup_ms,$metrics.restore_ms,$metrics.tables,$metrics.archive_bytes)
        Write-Output "ISOLATED_BACKUP_RECOVERY_PASSED=1"
    }
    finally {
        $env:CRABSENSE_RECOVERY_TEST_PORT = $oldRecoveryPort
        $env:CRABSENSE_RECOVERY_TEST_CLUSTER = $oldRecoveryDir
        $env:CRABSENSE_RECOVERY_TEST_PGBIN = $oldRecoveryBin
        $env:CRABSENSE_RECOVERY_TEST_EVIDENCE = $oldRecoveryEvidence
    }
    Write-Output "FARM_STATE_VERSION_TESTS_PASSED=1"
    Write-Output "NON_SALES_SCHEMA_TESTS_PASSED=1"
    Write-Output "CUSTOMER_AREA_SCHEMA_TESTS_PASSED=1"
    Write-Output "AREA_AND_EDGE_SCHEMA_TESTS_PASSED=1"
    Write-Output "CLEAN_MIGRATION_PASSED=1"
    Write-Output "LEGACY_FULL_UPGRADE_PASSED=1"
}
finally {
    $env:ConnectionStrings__DefaultConnection = $oldConnection
    $env:ASPNETCORE_ENVIRONMENT = $oldEnvironment
    $env:DOTNET_ENVIRONMENT = $oldDotnetEnvironment
    $env:Jwt__Secret = $oldJwt
    if ($started) { & $pgctl -D $data stop -m fast -w | Out-Null }
    if (Test-Path -LiteralPath $data) {
        $resolved = (Resolve-Path -LiteralPath $data).Path
        $tempRoot = (Resolve-Path -LiteralPath ([System.IO.Path]::GetTempPath())).Path
        if ((Split-Path $resolved -Parent) -ne $tempRoot.TrimEnd('\','/') -or
            (Split-Path $resolved -Leaf) -notmatch '^crabsense-migration-[a-f0-9]{32}$' -or
            (Test-Path -LiteralPath (Join-Path $resolved "postmaster.pid"))) {
            throw "Unsafe to remove PostgreSQL test directory: $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
