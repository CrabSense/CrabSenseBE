#!/usr/bin/env python3
"""Conservative deployment guard; inspect generated UP SQL, never rewrite executed SQL."""
import hashlib
import re
import sys
from pathlib import Path

INCIDENT_MIGRATION = "20261113123000_RepairAlertIncidentIdText"
BENCH_MIGRATION = "20261126100000_WaterBenchConfiguration"
FROZEN_MIGRATION = "20261126151539_AddFrozenLotInboundWorkflow"
# Reviewed UP only: widening varchar(1) to varchar(3) preserves stored values.
# The deployment script still refuses app rollback across different schema markers.
FROZEN_WIDEN = 'ALTER TABLE be."FrozenCrabItems" ALTER COLUMN "Grade" TYPE character varying(3);'
# 2026-12-02 14:20 (+07): Reconcile chỉ gỡ NOT NULL của FarmingAreaId (nới ràng buộc, không mất dữ liệu).
RECONCILE_MIGRATION = "20261201161718_ReconcileCrabLotInspectionSchema"
RECONCILE_LINES = [
    'ALTER TABLE be."CrabLotInspectionAssignments"',
    'ALTER COLUMN "FarmingAreaId"',
    'DROP NOT NULL;',
]
# 2026-12-06 08:50 (+07): only widen ControllerPorts.Gpio so an ADS1115 channel can omit a pin.
GPIO_MIGRATION = "20261206085000_AllowControllerPortGpioNull"
GPIO_LINES = [
    'ALTER TABLE be."ControllerPorts"',
    'ALTER COLUMN "Gpio"',
    'DROP NOT NULL;',
]
RAIL_CONTROLLER_MIGRATION = "20261209064530_AllowRailWithoutController"
RAIL_CONTROLLER_STATEMENT = 'ALTER TABLE be."CameraRails" ALTER COLUMN "ControllerDeviceId" DROP NOT NULL;'
INCIDENT_STATEMENT = 'ALTER TABLE be."Alerts" ALTER COLUMN "IncidentId" TYPE text;'
BENCH_DELETE = 'DELETE FROM be."WaterBenchHardwareClaims" WHERE "StationId"=NEW."Id";'
# Reviewed trigger definition from the immutable migration. Ignore indentation only.
# This DELETE runs on revocation of a single station, not while applying the migration.
BENCH_FUNCTION = """CREATE FUNCTION be.water_bench_claim_hardware() RETURNS trigger LANGUAGE plpgsql AS $fn$
BEGIN
IF TG_OP = 'UPDATE' THEN
IF NEW."KioskId" <> OLD."KioskId" OR NEW."MasterHardwareId" <> OLD."MasterHardwareId" OR NEW."SlaveHardwareId" <> OLD."SlaveHardwareId" THEN
RAISE EXCEPTION 'Water bench identity is immutable' USING ERRCODE='23514';
END IF;
IF OLD."RevokedAt" IS NOT NULL AND NEW."RevokedAt" IS DISTINCT FROM OLD."RevokedAt" THEN
RAISE EXCEPTION 'Revoked water bench cannot be reactivated' USING ERRCODE='23514';
END IF;
IF OLD."RevokedAt" IS NULL AND NEW."RevokedAt" IS NOT NULL THEN
DELETE FROM be."WaterBenchHardwareClaims" WHERE "StationId"=NEW."Id";
END IF;
ELSIF NEW."RevokedAt" IS NULL THEN
INSERT INTO be."WaterBenchHardwareClaims" ("HardwareId","StationId")
SELECT x,NEW."Id" FROM unnest(ARRAY[NEW."MasterHardwareId",NEW."SlaveHardwareId"]) AS x ORDER BY x;
END IF;
RETURN NEW;
END $fn$;""".splitlines()

DESTRUCTIVE = re.compile(
    r"\b(?:DROP\s+(?:TABLE|COLUMN)|RENAME\s+(?:TABLE|COLUMN)|ALTER\s+COLUMN|TRUNCATE|DELETE\s+FROM)\b",
    re.IGNORECASE,
)


# Reviewed WF08 reconciliation UP body.
# Only line endings are normalized before fingerprint verification.
# Never derive the expected fingerprint from the current migration.
WF08_MIGRATION = "20261204073604_ReconcileCrabLotStockingSummarySchema"
WF08_BODY_SHA256 = (
    "e5a808db7f5cde2d207dee7a900befc9c"
    "211eb181fd4816b2e44d4ac2dffdd12"
)
WF08_BODY_PATTERN = re.compile(
    r"\bDO\s+\$wf08\$(?P<body>.*?)\$wf08\$\s*;",
    re.DOTALL,
)


def mask_reviewed_wf08_operations(sql: str) -> str:
    """Exempt only the two reviewed operations in the pinned SQL body."""
    sql = sql.replace("\r\n", "\n").replace("\r", "\n")

    bodies = list(WF08_BODY_PATTERN.finditer(sql))

    if len(bodies) != 1 or sql.count("$wf08$") != 2:
        raise ValueError(
            "WF08 requires exactly one reviewed reconciliation SQL body."
        )

    reviewed = bodies[0]
    body = reviewed.group("body")

    digest = hashlib.sha256(body.encode("utf-8")).hexdigest()

    if digest != WF08_BODY_SHA256:
        raise ValueError("WF08 reviewed SQL body fingerprint mismatch.")

    operations = list(DESTRUCTIVE.finditer(body))

    if [match.group(0) for match in operations] != [
        "ALTER COLUMN",
        "DROP TABLE",
    ]:
        raise ValueError("Unexpected WF08 destructive operation inventory.")

    # Mask only the reviewed matched tokens, preserving line boundaries.
    # The resulting text is used for inspection only, never execution.
    inspected = list(sql)
    body_start = reviewed.start("body")

    for operation in operations:
        start = body_start + operation.start()
        end = body_start + operation.end()

        for index in range(start, end):
            if inspected[index] != "\n":
                inspected[index] = " "

    return "".join(inspected)


def check(migration: str, sql: str) -> None:
    if migration == WF08_MIGRATION:
        sql = mask_reviewed_wf08_operations(sql)

    lines = sql.splitlines()
    normalized = [line.strip() for line in lines]
    excluded = set()
    if migration == INCIDENT_MIGRATION:
        matches = [i for i, line in enumerate(normalized) if line == INCIDENT_STATEMENT]
        if len(matches) == 1:
            excluded.add(matches[0])
    if migration == RECONCILE_MIGRATION:
        starts = [
            i for i in range(len(normalized) - len(RECONCILE_LINES) + 1)
            if normalized[i:i + len(RECONCILE_LINES)] == RECONCILE_LINES
        ]
        # Chỉ miễn đúng một câu ALTER COLUMN ... DROP NOT NULL của bảng assignment.
        if len(starts) == 1:
            excluded.add(starts[0] + 1)
    if migration == GPIO_MIGRATION:
        starts = [
            i for i in range(len(normalized) - len(GPIO_LINES) + 1)
            if normalized[i:i + len(GPIO_LINES)] == GPIO_LINES
        ]
        # Chỉ miễn đúng một câu cho phép GPIO trống trên ControllerPorts.
        if len(starts) == 1:
            excluded.add(starts[0] + 1)
    if migration == FROZEN_MIGRATION:
        matches = [i for i, line in enumerate(normalized) if line == FROZEN_WIDEN]
        if len(matches) == 1:
            excluded.add(matches[0])
    if migration == RAIL_CONTROLLER_MIGRATION:
        matches = [i for i, line in enumerate(normalized) if line == RAIL_CONTROLLER_STATEMENT]
        if len(matches) == 1:
            excluded.add(matches[0])
    if migration == BENCH_MIGRATION:
        starts = [
            i for i in range(len(lines) - len(BENCH_FUNCTION) + 1)
            if normalized[i:i + len(BENCH_FUNCTION)] == BENCH_FUNCTION
        ]
        # Only the single DELETE in the exact reviewed function is exempt.
        # Any change in condition, function body, table or predicate is rejected.
        if len(starts) == 1 and BENCH_FUNCTION.count(BENCH_DELETE) == 1:
            excluded.add(starts[0] + BENCH_FUNCTION.index(BENCH_DELETE))
    checked = "\n".join(line if i not in excluded else "" for i, line in enumerate(lines))
    if DESTRUCTIVE.search(checked):
        raise ValueError("Latest migration is destructive and cannot use app-only rollback.")


def main() -> int:
    if len(sys.argv) != 3:
        print("Usage: check-deploy-migration.py MIGRATION_ID SQL_FILE", file=sys.stderr)
        return 2
    try:
        sql = Path(sys.argv[2]).read_text(encoding="utf-8-sig")
        if not sql.strip():
            raise ValueError("Generated migration SQL is empty.")
        check(sys.argv[1], sql)
    except (OSError, UnicodeError, ValueError) as exc:
        print(str(exc), file=sys.stderr)
        return 1
    print("Latest migration deployment guard passed.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
