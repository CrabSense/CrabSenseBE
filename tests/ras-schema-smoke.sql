\set ON_ERROR_STOP on
BEGIN;
INSERT INTO be."FarmingAreas" ("Id", "Name", "Code", "Address", "IsActive", "CreatedAt") VALUES
('11111111-1111-4111-8111-111111111111', 'RAS test A', 'RAS-TEST-A', '', true, now()),
('22222222-2222-4222-8222-222222222222', 'RAS test B', 'RAS-TEST-B', '', true, now());
INSERT INTO be."Devices" ("Id", "DeviceCode", "Status", "CreatedAt") VALUES
('33333333-3333-4333-8333-333333333333', 'RAS-TEST-CONTROLLER', 'Online', now());
INSERT INTO be."WaterSystems" ("Id", "Name", "Type", "FarmingAreaId", "IsActive", "CreatedAt", "ControllerDeviceId") VALUES
('44444444-4444-4444-8444-444444444444', 'RAS A', 'RAS', '11111111-1111-4111-8111-111111111111', true, now(), '33333333-3333-4333-8333-333333333333');
DO $$
BEGIN
  BEGIN
    INSERT INTO be."WaterSystems" ("Id", "Name", "Type", "FarmingAreaId", "IsActive", "CreatedAt")
    VALUES ('55555555-5555-4555-8555-555555555555', 'RAS duplicate', 'RAS', '11111111-1111-4111-8111-111111111111', true, now());
    RAISE EXCEPTION 'Duplicate RAS was accepted';
  EXCEPTION WHEN unique_violation THEN NULL;
  END;
  BEGIN
    INSERT INTO be."WaterSystems" ("Id", "Name", "Type", "FarmingAreaId", "IsActive", "CreatedAt", "ControllerDeviceId")
    VALUES ('66666666-6666-4666-8666-666666666666', 'RAS B', 'RAS', '22222222-2222-4222-8222-222222222222', true, now(), '33333333-3333-4333-8333-333333333333');
    RAISE EXCEPTION 'Duplicate controller was accepted';
  EXCEPTION WHEN unique_violation THEN NULL;
  END;
END $$;
ROLLBACK;
