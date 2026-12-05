DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'be') THEN
        CREATE SCHEMA be;
    END IF;
END $EF$;
CREATE TABLE IF NOT EXISTS be."__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'be') THEN
            CREATE SCHEMA be;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."AiRecommendations" (
        "Id" uuid NOT NULL,
        "Category" text NOT NULL,
        "Recommendation" text NOT NULL,
        "Priority" numeric,
        "RelatedEntityId" uuid,
        "RelatedEntityType" text,
        "IsActedUpon" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_AiRecommendations" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."AlertThresholds" (
        "Id" uuid NOT NULL,
        "SensorType" text NOT NULL,
        "MinValue" numeric NOT NULL,
        "MaxValue" numeric NOT NULL,
        "Severity" integer NOT NULL,
        "IsActive" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_AlertThresholds" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."AppUsers" (
        "Id" uuid NOT NULL,
        "Username" text NOT NULL,
        "Email" text NOT NULL,
        "PasswordHash" text NOT NULL,
        "FullName" text NOT NULL,
        "Role" text NOT NULL,
        "IsActive" boolean NOT NULL,
        "LastLoginAt" timestamp with time zone,
        "RefreshToken" text,
        "RefreshTokenExpiry" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_AppUsers" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."CrabLots" (
        "Id" uuid NOT NULL,
        "LotCode" text NOT NULL,
        "ImportDate" timestamp with time zone NOT NULL,
        "Quantity" integer NOT NULL,
        "AverageWeightGram" numeric,
        "SupplierName" text,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CrabLots" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."CropBatches" (
        "Id" uuid NOT NULL,
        "BatchCode" text NOT NULL,
        "StartDate" timestamp with time zone NOT NULL,
        "EndDate" timestamp with time zone,
        "Status" text,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CropBatches" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Customers" (
        "Id" uuid NOT NULL,
        "Name" text NOT NULL,
        "Phone" text,
        "Email" text,
        "Address" text,
        "CustomerType" text NOT NULL,
        "TaxCode" text,
        "IsActive" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Customers" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Devices" (
        "Id" uuid NOT NULL,
        "DeviceCode" text NOT NULL,
        "FirmwareVersion" text,
        "BatteryLevel" numeric,
        "RssiDbm" numeric,
        "Status" text NOT NULL,
        "LastSeenAt" timestamp with time zone,
        "ApiKey" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Devices" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."FarmingAreas" (
        "Id" uuid NOT NULL,
        "Name" text NOT NULL,
        "Description" text,
        "IsActive" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FarmingAreas" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."FarmSettings" (
        "Id" uuid NOT NULL,
        "Key" text NOT NULL,
        "Value" text NOT NULL,
        "Description" text,
        "Category" text NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FarmSettings" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."HarvestVouchers" (
        "Id" uuid NOT NULL,
        "VoucherCode" text NOT NULL,
        "CropBatchId" uuid,
        "HarvestDate" timestamp with time zone NOT NULL,
        "Status" text NOT NULL,
        "TotalQuantity" integer NOT NULL,
        "TotalWeightKg" numeric NOT NULL,
        "Notes" text,
        "CreatedBy" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_HarvestVouchers" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."NotificationChannels" (
        "Id" uuid NOT NULL,
        "ChannelCode" text NOT NULL,
        "DisplayName" text NOT NULL,
        "IsEnabled" boolean NOT NULL,
        "ConfigJson" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_NotificationChannels" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."PriceLists" (
        "Id" uuid NOT NULL,
        "Name" text NOT NULL,
        "Grade" text NOT NULL,
        "CustomerType" text NOT NULL,
        "PricePerKg" numeric NOT NULL,
        "EffectiveFrom" timestamp with time zone NOT NULL,
        "EffectiveTo" timestamp with time zone,
        "IsActive" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_PriceLists" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."OperationLogs" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "Action" text NOT NULL,
        "EntityType" text,
        "EntityId" uuid,
        "Details" text,
        "IpAddress" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_OperationLogs" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_OperationLogs_AppUsers_UserId" FOREIGN KEY ("UserId") REFERENCES be."AppUsers" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."SalesOrders" (
        "Id" uuid NOT NULL,
        "OrderCode" text NOT NULL,
        "CustomerId" uuid NOT NULL,
        "OrderDate" timestamp with time zone NOT NULL,
        "Status" text NOT NULL,
        "TotalAmount" numeric NOT NULL,
        "Notes" text,
        "CreatedBy" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_SalesOrders" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_SalesOrders_Customers_CustomerId" FOREIGN KEY ("CustomerId") REFERENCES be."Customers" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Hdf5Uploads" (
        "Id" uuid NOT NULL,
        "DeviceId" uuid,
        "FileName" text NOT NULL,
        "StoragePath" text NOT NULL,
        "Checksum" text,
        "FileSizeBytes" bigint NOT NULL,
        "ChunkStartTime" timestamp with time zone NOT NULL,
        "ChunkEndTime" timestamp with time zone NOT NULL,
        "Status" text NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Hdf5Uploads" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Hdf5Uploads_Devices_DeviceId" FOREIGN KEY ("DeviceId") REFERENCES be."Devices" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."FarmingRows" (
        "Id" uuid NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "Name" text NOT NULL,
        "Capacity" integer NOT NULL,
        "IsActive" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FarmingRows" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FarmingRows_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."WaterSystems" (
        "Id" uuid NOT NULL,
        "FarmingAreaId" uuid,
        "Name" text NOT NULL,
        "Type" text,
        "IsActive" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_WaterSystems" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_WaterSystems_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."FrozenLots" (
        "Id" uuid NOT NULL,
        "LotCode" text NOT NULL,
        "HarvestVoucherId" uuid,
        "FrozenDate" timestamp with time zone NOT NULL,
        "ExpiryDate" timestamp with time zone NOT NULL,
        "WeightKg" numeric NOT NULL,
        "Grade" text,
        "Quantity" integer NOT NULL,
        "Status" text NOT NULL,
        "StorageLocation" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FrozenLots" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FrozenLots_HarvestVouchers_HarvestVoucherId" FOREIGN KEY ("HarvestVoucherId") REFERENCES be."HarvestVouchers" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Deliveries" (
        "Id" uuid NOT NULL,
        "SalesOrderId" uuid NOT NULL,
        "PlannedDate" timestamp with time zone,
        "ActualDate" timestamp with time zone,
        "Address" text,
        "Driver" text,
        "VehiclePlate" text,
        "Status" text NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Deliveries" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Deliveries_SalesOrders_SalesOrderId" FOREIGN KEY ("SalesOrderId") REFERENCES be."SalesOrders" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Invoices" (
        "Id" uuid NOT NULL,
        "SalesOrderId" uuid NOT NULL,
        "InvoiceNumber" text NOT NULL,
        "IssuedAt" timestamp with time zone NOT NULL,
        "TotalAmount" numeric NOT NULL,
        "PaymentStatus" text NOT NULL,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Invoices" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Invoices_SalesOrders_SalesOrderId" FOREIGN KEY ("SalesOrderId") REFERENCES be."SalesOrders" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Payments" (
        "Id" uuid NOT NULL,
        "SalesOrderId" uuid NOT NULL,
        "Amount" numeric NOT NULL,
        "Method" text NOT NULL,
        "PaidAt" timestamp with time zone NOT NULL,
        "Status" text NOT NULL,
        "Reference" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Payments" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Payments_SalesOrders_SalesOrderId" FOREIGN KEY ("SalesOrderId") REFERENCES be."SalesOrders" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Boxes" (
        "Id" uuid NOT NULL,
        "FarmingRowId" uuid NOT NULL,
        "Code" text NOT NULL,
        "Status" text,
        "IsOccupied" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Boxes" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Boxes_FarmingRows_FarmingRowId" FOREIGN KEY ("FarmingRowId") REFERENCES be."FarmingRows" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Sensors" (
        "Id" uuid NOT NULL,
        "WaterSystemId" uuid,
        "DeviceId" uuid,
        "SensorCode" text NOT NULL,
        "SensorType" text NOT NULL,
        "Unit" text,
        "MinThreshold" numeric,
        "MaxThreshold" numeric,
        "IsActive" boolean NOT NULL,
        "LastSeenAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Sensors" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Sensors_Devices_DeviceId" FOREIGN KEY ("DeviceId") REFERENCES be."Devices" ("Id"),
        CONSTRAINT "FK_Sensors_WaterSystems_WaterSystemId" FOREIGN KEY ("WaterSystemId") REFERENCES be."WaterSystems" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."SalesOrderLines" (
        "Id" uuid NOT NULL,
        "SalesOrderId" uuid NOT NULL,
        "FrozenLotId" uuid,
        "Grade" text,
        "QuantityKg" numeric NOT NULL,
        "UnitPricePerKg" numeric NOT NULL,
        "TotalAmount" numeric NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_SalesOrderLines" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_SalesOrderLines_FrozenLots_FrozenLotId" FOREIGN KEY ("FrozenLotId") REFERENCES be."FrozenLots" ("Id"),
        CONSTRAINT "FK_SalesOrderLines_SalesOrders_SalesOrderId" FOREIGN KEY ("SalesOrderId") REFERENCES be."SalesOrders" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Crabs" (
        "Id" uuid NOT NULL,
        "BoxId" uuid NOT NULL,
        "CrabLotId" uuid,
        "Tag" text,
        "WeightGram" numeric,
        "MoltingStage" text,
        "IsAlive" boolean NOT NULL,
        "MoltedAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Crabs" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Crabs_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_Crabs_CrabLots_CrabLotId" FOREIGN KEY ("CrabLotId") REFERENCES be."CrabLots" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."QrCodes" (
        "Id" uuid NOT NULL,
        "Code" text NOT NULL,
        "EntityType" text NOT NULL,
        "BoxId" uuid,
        "FrozenLotId" uuid,
        "HarvestVoucherId" uuid,
        "Payload" text,
        "ExpiresAt" timestamp with time zone,
        "ScanCount" integer NOT NULL,
        "IsActive" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_QrCodes" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_QrCodes_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id"),
        CONSTRAINT "FK_QrCodes_FrozenLots_FrozenLotId" FOREIGN KEY ("FrozenLotId") REFERENCES be."FrozenLots" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Alerts" (
        "Id" uuid NOT NULL,
        "SensorId" uuid,
        "AlertThresholdId" uuid,
        "Message" text NOT NULL,
        "Severity" text NOT NULL,
        "Status" text NOT NULL,
        "TriggerValue" numeric,
        "AcknowledgedAt" timestamp with time zone,
        "AcknowledgedBy" uuid,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Alerts" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Alerts_AlertThresholds_AlertThresholdId" FOREIGN KEY ("AlertThresholdId") REFERENCES be."AlertThresholds" ("Id"),
        CONSTRAINT "FK_Alerts_Sensors_SensorId" FOREIGN KEY ("SensorId") REFERENCES be."Sensors" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."WaterMeasurements" (
        "Id" uuid NOT NULL,
        "SensorId" uuid NOT NULL,
        "WaterSystemId" uuid,
        "Value" numeric NOT NULL,
        "Unit" text,
        "MeasuredAt" timestamp with time zone NOT NULL,
        "Source" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_WaterMeasurements" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_WaterMeasurements_Sensors_SensorId" FOREIGN KEY ("SensorId") REFERENCES be."Sensors" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_WaterMeasurements_WaterSystems_WaterSystemId" FOREIGN KEY ("WaterSystemId") REFERENCES be."WaterSystems" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."AiDetections" (
        "Id" uuid NOT NULL,
        "CrabId" uuid,
        "DeviceId" uuid,
        "ModelVersion" text NOT NULL,
        "DetectionType" text NOT NULL,
        "Confidence" numeric NOT NULL,
        "ResultJson" text,
        "ImagePath" text,
        "DetectedAt" timestamp with time zone NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_AiDetections" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_AiDetections_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id"),
        CONSTRAINT "FK_AiDetections_Devices_DeviceId" FOREIGN KEY ("DeviceId") REFERENCES be."Devices" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."CrabBoxAllocations" (
        "Id" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "BoxId" uuid NOT NULL,
        "StartTime" timestamp with time zone NOT NULL,
        "EndTime" timestamp with time zone,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CrabBoxAllocations" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CrabBoxAllocations_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_CrabBoxAllocations_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."HarvestLines" (
        "Id" uuid NOT NULL,
        "HarvestVoucherId" uuid NOT NULL,
        "CrabId" uuid,
        "WeightGram" numeric NOT NULL,
        "Grade" text,
        "IsSoftshell" boolean NOT NULL,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_HarvestLines" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_HarvestLines_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id"),
        CONSTRAINT "FK_HarvestLines_HarvestVouchers_HarvestVoucherId" FOREIGN KEY ("HarvestVoucherId") REFERENCES be."HarvestVouchers" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Inspections" (
        "Id" uuid NOT NULL,
        "CrabId" uuid,
        "InspectorId" uuid NOT NULL,
        "InspectionType" text NOT NULL,
        "Result" text NOT NULL,
        "Score" numeric,
        "Notes" text,
        "InspectedAt" timestamp with time zone NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Inspections" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Inspections_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."MediaAssets" (
        "Id" uuid NOT NULL,
        "Category" text NOT NULL,
        "FileName" text NOT NULL,
        "ContentType" text NOT NULL,
        "SizeBytes" bigint NOT NULL,
        "Provider" text NOT NULL,
        "StorageKey" text NOT NULL,
        "WebViewLink" text,
        "WebContentLink" text,
        "ShareLink" text,
        "IsShared" boolean NOT NULL,
        "BoxId" uuid,
        "CrabId" uuid,
        "DeviceId" uuid,
        "UploadedBy" uuid,
        "RelatedEntityType" text,
        "RelatedEntityId" uuid,
        "Notes" text,
        "UploaderId" uuid,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_MediaAssets" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_MediaAssets_AppUsers_UploaderId" FOREIGN KEY ("UploaderId") REFERENCES be."AppUsers" ("Id"),
        CONSTRAINT "FK_MediaAssets_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id"),
        CONSTRAINT "FK_MediaAssets_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id"),
        CONSTRAINT "FK_MediaAssets_Devices_DeviceId" FOREIGN KEY ("DeviceId") REFERENCES be."Devices" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."MoltingRecords" (
        "Id" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "BoxId" uuid,
        "MoltTime" timestamp with time zone NOT NULL,
        "WeightAfterGram" numeric,
        "Result" text NOT NULL,
        "Source" text NOT NULL,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_MoltingRecords" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_MoltingRecords_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id"),
        CONSTRAINT "FK_MoltingRecords_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."TraceabilityLinks" (
        "Id" uuid NOT NULL,
        "QrCodeId" uuid NOT NULL,
        "LinkType" text NOT NULL,
        "LinkedEntityId" uuid NOT NULL,
        "LinkedEntityType" text NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_TraceabilityLinks" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_TraceabilityLinks_QrCodes_QrCodeId" FOREIGN KEY ("QrCodeId") REFERENCES be."QrCodes" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."Notifications" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "AlertId" uuid,
        "Title" text NOT NULL,
        "Body" text NOT NULL,
        "Channel" text NOT NULL,
        "IsRead" boolean NOT NULL,
        "ReadAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Notifications" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Notifications_Alerts_AlertId" FOREIGN KEY ("AlertId") REFERENCES be."Alerts" ("Id"),
        CONSTRAINT "FK_Notifications_AppUsers_UserId" FOREIGN KEY ("UserId") REFERENCES be."AppUsers" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."AiFeedbacks" (
        "Id" uuid NOT NULL,
        "AiDetectionId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "IsCorrect" boolean NOT NULL,
        "CorrectLabel" text,
        "Comment" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_AiFeedbacks" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_AiFeedbacks_AiDetections_AiDetectionId" FOREIGN KEY ("AiDetectionId") REFERENCES be."AiDetections" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE TABLE be."NotificationDeliveries" (
        "Id" uuid NOT NULL,
        "NotificationId" uuid NOT NULL,
        "ChannelCode" text NOT NULL,
        "Recipient" text,
        "Status" text NOT NULL,
        "SentAt" timestamp with time zone,
        "ErrorMessage" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_NotificationDeliveries" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_NotificationDeliveries_Notifications_NotificationId" FOREIGN KEY ("NotificationId") REFERENCES be."Notifications" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_AiDetections_CrabId" ON be."AiDetections" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_AiDetections_DeviceId" ON be."AiDetections" ("DeviceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_AiFeedbacks_AiDetectionId" ON be."AiFeedbacks" ("AiDetectionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Alerts_AlertThresholdId" ON be."Alerts" ("AlertThresholdId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Alerts_SensorId" ON be."Alerts" ("SensorId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Boxes_FarmingRowId" ON be."Boxes" ("FarmingRowId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_CrabBoxAllocations_BoxId" ON be."CrabBoxAllocations" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_CrabBoxAllocations_CrabId" ON be."CrabBoxAllocations" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Crabs_BoxId" ON be."Crabs" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Crabs_CrabLotId" ON be."Crabs" ("CrabLotId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Deliveries_SalesOrderId" ON be."Deliveries" ("SalesOrderId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_FarmingRows_FarmingAreaId" ON be."FarmingRows" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_FrozenLots_HarvestVoucherId" ON be."FrozenLots" ("HarvestVoucherId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_HarvestLines_CrabId" ON be."HarvestLines" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_HarvestLines_HarvestVoucherId" ON be."HarvestLines" ("HarvestVoucherId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Hdf5Uploads_DeviceId" ON be."Hdf5Uploads" ("DeviceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Inspections_CrabId" ON be."Inspections" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE UNIQUE INDEX "IX_Invoices_SalesOrderId" ON be."Invoices" ("SalesOrderId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_MediaAssets_BoxId" ON be."MediaAssets" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_MediaAssets_CrabId" ON be."MediaAssets" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_MediaAssets_DeviceId" ON be."MediaAssets" ("DeviceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_MediaAssets_UploaderId" ON be."MediaAssets" ("UploaderId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_MoltingRecords_BoxId" ON be."MoltingRecords" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_MoltingRecords_CrabId" ON be."MoltingRecords" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_NotificationDeliveries_NotificationId" ON be."NotificationDeliveries" ("NotificationId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Notifications_AlertId" ON be."Notifications" ("AlertId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Notifications_UserId" ON be."Notifications" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_OperationLogs_UserId" ON be."OperationLogs" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Payments_SalesOrderId" ON be."Payments" ("SalesOrderId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_QrCodes_BoxId" ON be."QrCodes" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_QrCodes_FrozenLotId" ON be."QrCodes" ("FrozenLotId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_SalesOrderLines_FrozenLotId" ON be."SalesOrderLines" ("FrozenLotId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_SalesOrderLines_SalesOrderId" ON be."SalesOrderLines" ("SalesOrderId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_SalesOrders_CustomerId" ON be."SalesOrders" ("CustomerId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Sensors_DeviceId" ON be."Sensors" ("DeviceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_Sensors_WaterSystemId" ON be."Sensors" ("WaterSystemId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_TraceabilityLinks_QrCodeId" ON be."TraceabilityLinks" ("QrCodeId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_WaterMeasurements_SensorId" ON be."WaterMeasurements" ("SensorId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_WaterMeasurements_WaterSystemId" ON be."WaterMeasurements" ("WaterSystemId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    CREATE INDEX "IX_WaterSystems_FarmingAreaId" ON be."WaterSystems" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719032457_InitialBeSchema') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260719032457_InitialBeSchema', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    ALTER TABLE be."Crabs" DROP CONSTRAINT "FK_Crabs_CrabLots_CrabLotId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    ALTER TABLE be."FarmingAreas" ADD "OwnerId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    INSERT INTO be."AppUsers" (
        "Id", "Username", "Email", "PasswordHash", "FullName", "Role", "IsActive", "CreatedAt", "UpdatedAt")
    SELECT gen_random_uuid(), 'owner', 'owner@crabsense.local',
           '$2a$11$placeholderhashforbootstraponlyxxxxxx.', 'Chủ trại',
           'FarmOwner', TRUE, NOW() AT TIME ZONE 'utc', NOW() AT TIME ZONE 'utc'
    WHERE NOT EXISTS (SELECT 1 FROM be."AppUsers" LIMIT 1);

    UPDATE be."FarmingAreas" a
    SET "OwnerId" = COALESCE(
        (SELECT u."Id" FROM be."AppUsers" u WHERE u."Username" = 'owner' LIMIT 1),
        (SELECT u."Id" FROM be."AppUsers" u WHERE u."Role" = 'FarmOwner' ORDER BY u."CreatedAt" LIMIT 1),
        (SELECT u."Id" FROM be."AppUsers" u ORDER BY u."CreatedAt" LIMIT 1)
    )
    WHERE a."OwnerId" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    ALTER TABLE be."FarmingAreas" ALTER COLUMN "OwnerId" SET NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    ALTER TABLE be."Crabs" ADD "CropBatchId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    INSERT INTO be."CrabLots" ("Id", "LotCode", "ImportDate", "Quantity", "CreatedAt", "UpdatedAt")
    SELECT gen_random_uuid(), 'LEGACY-LOT', NOW() AT TIME ZONE 'utc', 0, NOW() AT TIME ZONE 'utc', NOW() AT TIME ZONE 'utc'
    WHERE NOT EXISTS (SELECT 1 FROM be."CrabLots" WHERE "LotCode" = 'LEGACY-LOT')
      AND EXISTS (SELECT 1 FROM be."Crabs" WHERE "CrabLotId" IS NULL);

    INSERT INTO be."CropBatches" ("Id", "BatchCode", "StartDate", "Status", "CreatedAt", "UpdatedAt")
    SELECT gen_random_uuid(), 'LEGACY-BATCH', NOW() AT TIME ZONE 'utc', 'legacy', NOW() AT TIME ZONE 'utc', NOW() AT TIME ZONE 'utc'
    WHERE NOT EXISTS (SELECT 1 FROM be."CropBatches" WHERE "BatchCode" = 'LEGACY-BATCH')
      AND (
        EXISTS (SELECT 1 FROM be."Crabs" WHERE "CropBatchId" IS NULL)
        OR EXISTS (SELECT 1 FROM be."Crabs")
      );

    UPDATE be."Crabs" c
    SET "CrabLotId" = (SELECT l."Id" FROM be."CrabLots" l WHERE l."LotCode" = 'LEGACY-LOT' LIMIT 1)
    WHERE c."CrabLotId" IS NULL;

    UPDATE be."Crabs" c
    SET "CropBatchId" = COALESCE(
        c."CropBatchId",
        (SELECT b."Id" FROM be."CropBatches" b WHERE b."BatchCode" = 'LEGACY-BATCH' LIMIT 1),
        (SELECT b."Id" FROM be."CropBatches" b ORDER BY b."CreatedAt" LIMIT 1)
    )
    WHERE c."CropBatchId" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    DO $$
    BEGIN
      IF EXISTS (SELECT 1 FROM be."Crabs" WHERE "CropBatchId" IS NULL) THEN
        RAISE EXCEPTION 'CropBatchId backfill failed';
      END IF;
      IF EXISTS (SELECT 1 FROM be."Crabs" WHERE "CrabLotId" IS NULL) THEN
        RAISE EXCEPTION 'CrabLotId backfill failed';
      END IF;
      IF EXISTS (SELECT 1 FROM be."FarmingAreas" WHERE "OwnerId" IS NULL) THEN
        RAISE EXCEPTION 'OwnerId backfill failed — seed at least one AppUser first';
      END IF;
    END $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    ALTER TABLE be."Crabs" ALTER COLUMN "CrabLotId" SET NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    ALTER TABLE be."Crabs" ALTER COLUMN "CropBatchId" SET NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    CREATE INDEX "IX_FarmingAreas_OwnerId" ON be."FarmingAreas" ("OwnerId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    CREATE INDEX "IX_Crabs_CropBatchId" ON be."Crabs" ("CropBatchId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    ALTER TABLE be."Crabs" ADD CONSTRAINT "FK_Crabs_CrabLots_CrabLotId" FOREIGN KEY ("CrabLotId") REFERENCES be."CrabLots" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    ALTER TABLE be."Crabs" ADD CONSTRAINT "FK_Crabs_CropBatches_CropBatchId" FOREIGN KEY ("CropBatchId") REFERENCES be."CropBatches" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    ALTER TABLE be."FarmingAreas" ADD CONSTRAINT "FK_FarmingAreas_AppUsers_OwnerId" FOREIGN KEY ("OwnerId") REFERENCES be."AppUsers" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719060829_HierarchyOwnerAndCropBatch') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260719060829_HierarchyOwnerAndCropBatch', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719074612_BoxStatusHistoryAndFarmingTracking') THEN
    CREATE TABLE be."BoxStatusHistories" (
        "Id" uuid NOT NULL,
        "BoxId" uuid NOT NULL,
        "OldStatus" text,
        "NewStatus" text NOT NULL,
        "OldIsOccupied" boolean,
        "NewIsOccupied" boolean NOT NULL,
        "ChangedAt" timestamp with time zone NOT NULL,
        "Reason" text,
        "ChangedByUserId" uuid,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_BoxStatusHistories" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_BoxStatusHistories_AppUsers_ChangedByUserId" FOREIGN KEY ("ChangedByUserId") REFERENCES be."AppUsers" ("Id"),
        CONSTRAINT "FK_BoxStatusHistories_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719074612_BoxStatusHistoryAndFarmingTracking') THEN
    CREATE INDEX "IX_BoxStatusHistories_BoxId" ON be."BoxStatusHistories" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719074612_BoxStatusHistoryAndFarmingTracking') THEN
    CREATE INDEX "IX_BoxStatusHistories_ChangedByUserId" ON be."BoxStatusHistories" ("ChangedByUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719074612_BoxStatusHistoryAndFarmingTracking') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260719074612_BoxStatusHistoryAndFarmingTracking', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719085339_DeviceTypeAndNotifyChannels') THEN
    ALTER TABLE be."Devices" ADD "DeviceType" text NOT NULL DEFAULT 'esp32';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260719085339_DeviceTypeAndNotifyChannels') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260719085339_DeviceTypeAndNotifyChannels', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260721135806_AddInitialQuantityToCropBatch') THEN
    ALTER TABLE be."CropBatches" ADD "InitialQuantity" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260721135806_AddInitialQuantityToCropBatch') THEN
    CREATE TABLE be."CrabMortalityRecords" (
        "Id" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "MortalityDate" timestamp with time zone NOT NULL,
        "Cause" integer NOT NULL,
        "Notes" text,
        "RecordedBy" uuid NOT NULL,
        "RecorderId" uuid,
        "CropBatchId" uuid,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CrabMortalityRecords" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CrabMortalityRecords_AppUsers_RecorderId" FOREIGN KEY ("RecorderId") REFERENCES be."AppUsers" ("Id"),
        CONSTRAINT "FK_CrabMortalityRecords_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_CrabMortalityRecords_CropBatches_CropBatchId" FOREIGN KEY ("CropBatchId") REFERENCES be."CropBatches" ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260721135806_AddInitialQuantityToCropBatch') THEN
    CREATE INDEX "IX_CrabMortalityRecords_CrabId" ON be."CrabMortalityRecords" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260721135806_AddInitialQuantityToCropBatch') THEN
    CREATE INDEX "IX_CrabMortalityRecords_CropBatchId" ON be."CrabMortalityRecords" ("CropBatchId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260721135806_AddInitialQuantityToCropBatch') THEN
    CREATE INDEX "IX_CrabMortalityRecords_RecorderId" ON be."CrabMortalityRecords" ("RecorderId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260721135806_AddInitialQuantityToCropBatch') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260721135806_AddInitialQuantityToCropBatch', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722080121_UserPushTokens') THEN
    CREATE TABLE be."UserPushTokens" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "Token" text NOT NULL,
        "Platform" text NOT NULL,
        "DeviceId" text,
        "IsActive" boolean NOT NULL,
        "LastSeenAt" timestamp with time zone NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_UserPushTokens" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_UserPushTokens_AppUsers_UserId" FOREIGN KEY ("UserId") REFERENCES be."AppUsers" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722080121_UserPushTokens') THEN
    CREATE UNIQUE INDEX "IX_UserPushTokens_UserId_Token" ON be."UserPushTokens" ("UserId", "Token");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722080121_UserPushTokens') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260722080121_UserPushTokens', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."CrabMortalityRecords" DROP CONSTRAINT "FK_CrabMortalityRecords_CropBatches_CropBatchId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."Crabs" DROP CONSTRAINT "FK_Crabs_Boxes_BoxId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."Crabs" DROP CONSTRAINT "FK_Crabs_CropBatches_CropBatchId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    DROP TABLE be."CropBatches";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    DROP INDEX be."IX_Crabs_CropBatchId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    DROP INDEX be."IX_CrabMortalityRecords_CropBatchId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."HarvestVouchers" DROP COLUMN "CropBatchId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."Crabs" DROP COLUMN "CropBatchId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."Crabs" DROP COLUMN "IsAlive";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."CrabMortalityRecords" DROP COLUMN "CropBatchId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    UPDATE be."Crabs" SET "MoltingStage" = '' WHERE "MoltingStage" IS NULL;
    ALTER TABLE be."Crabs" ALTER COLUMN "MoltingStage" SET NOT NULL;
    ALTER TABLE be."Crabs" ALTER COLUMN "MoltingStage" SET DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."Crabs" ALTER COLUMN "BoxId" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."Crabs" ADD "Status" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."Crabs" ADD "StockedAt" timestamp with time zone NOT NULL DEFAULT TIMESTAMPTZ '-infinity';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    ALTER TABLE be."Crabs" ADD CONSTRAINT "FK_Crabs_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722105920_UpdateCrabSchema') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260722105920_UpdateCrabSchema', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722112617_FixMoltingStageNullable') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260722112617_FixMoltingStageNullable', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722164013_AddBoxIdToHarvestLine') THEN
    ALTER TABLE be."HarvestLines" ADD "BoxId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722164013_AddBoxIdToHarvestLine') THEN
    CREATE INDEX "IX_HarvestLines_BoxId" ON be."HarvestLines" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722164013_AddBoxIdToHarvestLine') THEN
    ALTER TABLE be."HarvestLines" ADD CONSTRAINT "FK_HarvestLines_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260722164013_AddBoxIdToHarvestLine') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260722164013_AddBoxIdToHarvestLine', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."Inspections" ADD "BoxId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."Inspections" ADD "MoltingStatus" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."Inspections" ADD "HealthStatus" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."Inspections" ADD "WeightGram" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."Inspections" ADD "RelatedMediaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."Inspections" ADD "PhotoUrlsJson" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."Inspections" ADD "OperatorName" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."Inspections" ADD "AiAgreement" boolean;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."AiDetections" ADD "BoxId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."AiDetections" ADD "MediaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    ALTER TABLE be."AiDetections" ADD "Status" text NOT NULL DEFAULT 'pending';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    CREATE TABLE be."FarmOperations" (
        "Id" uuid NOT NULL,
        "Type" text NOT NULL,
        "BoxIdsJson" text NOT NULL,
        "Quantity" numeric,
        "Unit" text,
        "Notes" text NOT NULL,
        "PhotoUrlsJson" text NOT NULL,
        "Timestamp" timestamp with time zone NOT NULL,
        "OperatorId" uuid NOT NULL,
        "OperatorName" text NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FarmOperations" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724110000_BoxesMobileApis') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260724110000_BoxesMobileApis', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724120000_UserProfileFields') THEN
    ALTER TABLE be."AppUsers" ADD "Phone" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724120000_UserProfileFields') THEN
    ALTER TABLE be."AppUsers" ADD "EmployeeId" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724120000_UserProfileFields') THEN
    ALTER TABLE be."AppUsers" ADD "AvatarUrl" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724120000_UserProfileFields') THEN
    ALTER TABLE be."AppUsers" ADD "NotificationPrefsJson" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260724120000_UserProfileFields') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260724120000_UserProfileFields', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260902120000_CrabImageUrls') THEN
    ALTER TABLE be."Crabs" ADD "ImageUrlsJson" text NOT NULL DEFAULT '[]';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260902120000_CrabImageUrls') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260902120000_CrabImageUrls', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905105214_RasComponentsAndWaterFlows') THEN
    ALTER TABLE be."WaterSystems"
    ADD COLUMN IF NOT EXISTS "Status" character varying(32) NOT NULL DEFAULT 'active',
    ADD COLUMN IF NOT EXISTS "FlowStatus" character varying(32) NULL,
    ADD COLUMN IF NOT EXISTS "Description" text NULL;

    ALTER TABLE be."Sensors"
    ADD COLUMN IF NOT EXISTS "RasComponentId" uuid NULL;

    CREATE TABLE IF NOT EXISTS be."RasComponents" (
        "Id" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NULL,
        "WaterSystemId" uuid NOT NULL,
        "Code" character varying(64) NOT NULL,
        "Name" character varying(128) NOT NULL,
        "Type" character varying(32) NOT NULL,
        "Status" character varying(32) NOT NULL,
        "Position" integer NOT NULL,
        "Capacity" numeric(12,2) NULL,
        "Description" text NULL,
        "NodeType" text NULL,
        "IconKey" text NULL,
        "RelayDeviceId" uuid NULL,
        "RelayChannel" text NULL,
        "ParamDefaultsJson" text NULL,
        "HasRelay" boolean NOT NULL,
        "IsOn" boolean NOT NULL,
        "ControlMode" text NULL,
        CONSTRAINT "PK_RasComponents" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_RasComponents_WaterSystems_WaterSystemId"
            FOREIGN KEY ("WaterSystemId") REFERENCES be."WaterSystems" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RasComponents_Devices_RelayDeviceId"
            FOREIGN KEY ("RelayDeviceId") REFERENCES be."Devices" ("Id") ON DELETE SET NULL
    );

    CREATE INDEX IF NOT EXISTS "IX_RasComponents_WaterSystemId_Position"
        ON be."RasComponents" ("WaterSystemId", "Position");
    CREATE INDEX IF NOT EXISTS "IX_RasComponents_RelayDeviceId"
        ON be."RasComponents" ("RelayDeviceId");

    CREATE TABLE IF NOT EXISTS be."WaterFlows" (
        "Id" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NULL,
        "WaterSystemId" uuid NOT NULL,
        "FromComponentId" uuid NOT NULL,
        "ToComponentId" uuid NOT NULL,
        "FlowRate" numeric(12,2) NULL,
        "Status" character varying(32) NOT NULL,
        "SortOrder" integer NOT NULL,
        CONSTRAINT "PK_WaterFlows" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_WaterFlows_WaterSystems_WaterSystemId"
            FOREIGN KEY ("WaterSystemId") REFERENCES be."WaterSystems" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_WaterFlows_RasComponents_FromComponentId"
            FOREIGN KEY ("FromComponentId") REFERENCES be."RasComponents" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_WaterFlows_RasComponents_ToComponentId"
            FOREIGN KEY ("ToComponentId") REFERENCES be."RasComponents" ("Id") ON DELETE RESTRICT
    );

    CREATE INDEX IF NOT EXISTS "IX_WaterFlows_WaterSystemId" ON be."WaterFlows" ("WaterSystemId");
    CREATE INDEX IF NOT EXISTS "IX_WaterFlows_FromComponentId" ON be."WaterFlows" ("FromComponentId");
    CREATE INDEX IF NOT EXISTS "IX_WaterFlows_ToComponentId" ON be."WaterFlows" ("ToComponentId");

    CREATE INDEX IF NOT EXISTS "IX_Sensors_RasComponentId" ON be."Sensors" ("RasComponentId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905105214_RasComponentsAndWaterFlows') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260905105214_RasComponentsAndWaterFlows', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905120000_FarmingAreaProfile') THEN
    ALTER TABLE be."FarmingAreas" ADD "Code" character varying(32) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905120000_FarmingAreaProfile') THEN
    ALTER TABLE be."FarmingAreas" ADD "Address" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905120000_FarmingAreaProfile') THEN
    ALTER TABLE be."FarmingAreas" ADD "Region" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905120000_FarmingAreaProfile') THEN
    ALTER TABLE be."FarmingAreas" ADD "AreaSquareMeters" numeric(12,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905120000_FarmingAreaProfile') THEN
    ALTER TABLE be."FarmingAreas" ADD "EstablishedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905120000_FarmingAreaProfile') THEN
    ALTER TABLE be."FarmingAreas" ADD "AvatarUrl" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905120000_FarmingAreaProfile') THEN
    ALTER TABLE be."FarmingAreas" ADD "Status" text NOT NULL DEFAULT 'Active';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905120000_FarmingAreaProfile') THEN
    UPDATE be."FarmingAreas"
    SET
        "Address" = CASE
            WHEN "Address" IS NULL OR btrim("Address") = '' THEN 'Chưa cập nhật'
            ELSE "Address"
        END,
        "Status" = CASE WHEN "IsActive" THEN 'Active' ELSE 'Closed' END
    WHERE "Code" IS NULL OR btrim("Code") = '';

    WITH numbered AS (
        SELECT "Id", ROW_NUMBER() OVER (ORDER BY "CreatedAt", "Id") AS n
        FROM be."FarmingAreas"
        WHERE "Code" IS NULL OR btrim("Code") = ''
    )
    UPDATE be."FarmingAreas" a
    SET "Code" = 'FARM-' || LPAD(numbered.n::text, 3, '0')
    FROM numbered
    WHERE a."Id" = numbered."Id";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905120000_FarmingAreaProfile') THEN
    CREATE UNIQUE INDEX "IX_FarmingAreas_Code" ON be."FarmingAreas" ("Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905120000_FarmingAreaProfile') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260905120000_FarmingAreaProfile', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905130000_FarmingAreaKhuLocation') THEN
    ALTER TABLE be."FarmingAreas"
    ADD COLUMN IF NOT EXISTS "Location" character varying(256);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905130000_FarmingAreaKhuLocation') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260905130000_FarmingAreaKhuLocation', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905140000_FarmingRowKhuFields') THEN
    ALTER TABLE be."FarmingRows"
    ADD COLUMN IF NOT EXISTS "Code" character varying(32) NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS "Location" character varying(256) NULL,
    ADD COLUMN IF NOT EXISTS "Description" text NULL,
    ADD COLUMN IF NOT EXISTS "Status" text NOT NULL DEFAULT 'Active',
    ADD COLUMN IF NOT EXISTS "SortOrder" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905140000_FarmingRowKhuFields') THEN
    -- Existing rows may have the default empty code. Keep those rows
    -- valid while enforcing uniqueness for actual row codes.
    CREATE UNIQUE INDEX IF NOT EXISTS "IX_FarmingRows_Code"
    ON be."FarmingRows" ("Code")
    WHERE "Code" <> '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905140000_FarmingRowKhuFields') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260905140000_FarmingRowKhuFields', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "Code" character varying(32) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "QrCode" character varying(48);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "CrabType" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "Gender" text NOT NULL DEFAULT 'Unknown';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "InitialWeightGram" numeric(10,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "CarapaceWidthMm" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "InitialCondition" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "Notes" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "Condition" text NOT NULL DEFAULT 'Normal';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "AiPrediction" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."Crabs" ADD "AiConfidence" numeric(5,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    ALTER TABLE be."QrCodes" ADD "CrabId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    CREATE TABLE be."CrabStatusHistories" (
        "Id" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "OldCondition" text,
        "NewCondition" text NOT NULL,
        "OldStatus" text,
        "NewStatus" text NOT NULL,
        "ChangedAt" timestamp with time zone NOT NULL,
        "Source" text NOT NULL,
        "Reason" text,
        "ChangedByUserId" uuid,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CrabStatusHistories" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    CREATE TABLE be."CrabWeightHistories" (
        "Id" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "WeightGram" numeric(10,2) NOT NULL,
        "MeasuredAt" timestamp with time zone NOT NULL,
        "Source" text NOT NULL,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CrabWeightHistories" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    CREATE TABLE be."CrabAiAnalyses" (
        "Id" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "BoxId" uuid,
        "Prediction" text NOT NULL,
        "Confidence" numeric(5,2) NOT NULL,
        "ActivityLevel" text,
        "AnomalyNote" text,
        "MediaUrl" text,
        "ModelVersion" text,
        "AnalyzedAt" timestamp with time zone NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CrabAiAnalyses" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    CREATE TABLE be."CrabHarvestHistories" (
        "Id" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "HarvestLineId" uuid,
        "HarvestedAt" timestamp with time zone NOT NULL,
        "WeightGram" numeric(10,2),
        "Grade" text,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CrabHarvestHistories" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    CREATE INDEX "IX_CrabStatusHistories_CrabId" ON be."CrabStatusHistories" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    CREATE INDEX "IX_CrabWeightHistories_CrabId" ON be."CrabWeightHistories" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    CREATE INDEX "IX_CrabAiAnalyses_CrabId" ON be."CrabAiAnalyses" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    CREATE INDEX "IX_CrabHarvestHistories_CrabId" ON be."CrabHarvestHistories" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    CREATE INDEX "IX_QrCodes_CrabId" ON be."QrCodes" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    CREATE UNIQUE INDEX "IX_Crabs_Code" ON be."Crabs" ("Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905170000_CrabOwnerProfile') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260905170000_CrabOwnerProfile', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905180000_CrabCarapaceLength') THEN
    ALTER TABLE be."Crabs"
    ADD COLUMN IF NOT EXISTS "CarapaceLengthMm" numeric(8,2) NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905180000_CrabCarapaceLength') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260905180000_CrabCarapaceLength', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905190000_CrabLotInbound') THEN
    ALTER TABLE be."CrabLots"
    ADD COLUMN IF NOT EXISTS "Name" character varying(128) NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS "TotalWeightKg" numeric(12,3) NULL,
    ADD COLUMN IF NOT EXISTS "WeightMinGram" numeric(10,2) NULL,
    ADD COLUMN IF NOT EXISTS "WeightMaxGram" numeric(10,2) NULL,
    ADD COLUMN IF NOT EXISTS "UnitPriceVndPerKg" numeric(14,2) NULL,
    ADD COLUMN IF NOT EXISTS "CrabCostVnd" numeric(14,2) NULL,
    ADD COLUMN IF NOT EXISTS "ShippingCostVnd" numeric(14,2) NULL,
    ADD COLUMN IF NOT EXISTS "OtherCostVnd" numeric(14,2) NULL,
    ADD COLUMN IF NOT EXISTS "TotalCostVnd" numeric(14,2) NULL,
    ADD COLUMN IF NOT EXISTS "Condition" character varying(16) NOT NULL DEFAULT 'Good',
    ADD COLUMN IF NOT EXISTS "DeadOnArrival" integer NOT NULL DEFAULT 0;

    UPDATE be."CrabLots"
    SET "Name" = "LotCode"
    WHERE btrim("Name") = '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905190000_CrabLotInbound') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260905190000_CrabLotInbound', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905200000_CrabLotWorkflowStatus') THEN
    ALTER TABLE be."CrabLots"
    ADD COLUMN IF NOT EXISTS "Status" character varying(16) NOT NULL DEFAULT 'Pending';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260905200000_CrabLotWorkflowStatus') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260905200000_CrabLotWorkflowStatus', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260919080000_FarmMapLayout') THEN
    ALTER TABLE be."FarmingAreas"
    ADD COLUMN IF NOT EXISTS "MapImageUrl" text NULL,
    ADD COLUMN IF NOT EXISTS "MapX1" numeric(7,4) NULL,
    ADD COLUMN IF NOT EXISTS "MapY1" numeric(7,4) NULL,
    ADD COLUMN IF NOT EXISTS "MapX2" numeric(7,4) NULL,
    ADD COLUMN IF NOT EXISTS "MapY2" numeric(7,4) NULL;

    ALTER TABLE be."FarmingRows"
    ADD COLUMN IF NOT EXISTS "MapX" numeric(7,4) NULL,
    ADD COLUMN IF NOT EXISTS "MapY" numeric(7,4) NULL;

    ALTER TABLE be."Boxes"
    ADD COLUMN IF NOT EXISTS "MapX" numeric(7,4) NULL,
    ADD COLUMN IF NOT EXISTS "MapY" numeric(7,4) NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260919080000_FarmMapLayout') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260919080000_FarmMapLayout', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260919120000_CameraAndSensorRowBinding') THEN
    ALTER TABLE be."Devices"
    ADD COLUMN IF NOT EXISTS "FarmingRowId" uuid NULL,
    ADD COLUMN IF NOT EXISTS "StreamUrl" text NULL,
    ADD COLUMN IF NOT EXISTS "SnapshotUrl" text NULL,
    ADD COLUMN IF NOT EXISTS "Resolution" character varying(32) NULL;

    CREATE INDEX IF NOT EXISTS "IX_Devices_FarmingRowId" ON be."Devices" ("FarmingRowId");

    ALTER TABLE be."Sensors"
    ADD COLUMN IF NOT EXISTS "FarmingRowId" uuid NULL;

    CREATE INDEX IF NOT EXISTS "IX_Sensors_FarmingRowId" ON be."Sensors" ("FarmingRowId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260919120000_CameraAndSensorRowBinding') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260919120000_CameraAndSensorRowBinding', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260922060701_OfflineSyncInbox') THEN
    CREATE TABLE IF NOT EXISTS be."SyncInboxItems" (
        "Id" uuid NOT NULL,
        "IdempotencyKey" character varying(128) NOT NULL,
        "EntityType" character varying(64) NOT NULL,
        "EntityId" character varying(128) NOT NULL,
        "OperationType" character varying(128) NOT NULL,
        "BaseVersion" integer NULL,
        "ClientUpdatedAt" timestamp with time zone NULL,
        "PayloadJson" jsonb NOT NULL,
        "Status" character varying(32) NOT NULL,
        "ErrorMessage" text NULL,
        "ReceivedAt" timestamp with time zone NOT NULL,
        "ProcessedAt" timestamp with time zone NULL,
        CONSTRAINT "PK_SyncInboxItems" PRIMARY KEY ("Id")
    );
    CREATE UNIQUE INDEX IF NOT EXISTS "IX_SyncInboxItems_IdempotencyKey"
        ON be."SyncInboxItems" ("IdempotencyKey");
    CREATE INDEX IF NOT EXISTS "IX_SyncInboxItems_Status_ReceivedAt"
        ON be."SyncInboxItems" ("Status", "ReceivedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260922060701_OfflineSyncInbox') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260922060701_OfflineSyncInbox', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924100000_DeviceControllerMetaFields') THEN
    ALTER TABLE be."Devices"
    ADD COLUMN IF NOT EXISTS "InstallationLocation" character varying(200) NULL,
    ADD COLUMN IF NOT EXISTS "Notes" character varying(500) NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924100000_DeviceControllerMetaFields') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260924100000_DeviceControllerMetaFields', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrders" ADD "DeliveryStatus" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrders" ADD "DiscountAmount" numeric NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrders" ADD "FarmingAreaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrders" ADD "PaidAmount" numeric NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrders" ADD "PaymentMethod" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrders" ADD "PaymentStatus" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrders" ADD "SellerName" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrders" ADD "ShippingFee" numeric NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrders" ADD "SubtotalAmount" numeric NOT NULL DEFAULT 0.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrderLines" ADD "CrabCode" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrderLines" ADD "CrabId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrderLines" ADD "CrabType" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrderLines" ADD "Quantity" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."SalesOrderLines" ADD "WeightGram" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."RasComponents" ADD "LastCommandAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."RasComponents" ADD "RunStartedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestVouchers" ADD "FarmingAreaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestVouchers" ADD "PerformedByName" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestVouchers" ADD "PhotoUrlsJson" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestLines" ADD "AreaName" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestLines" ADD "BoxCode" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestLines" ADD "ConditionLabel" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestLines" ADD "CrabCode" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestLines" ADD "LotCode" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestLines" ADD "PhotoUrlsJson" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestLines" ADD "Result" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."HarvestLines" ADD "RowName" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."FarmOperations" ADD "Appetite" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."FarmOperations" ADD "Condition" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."FarmOperations" ADD "CrabIdsJson" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."FarmOperations" ADD "FoodType" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."FarmOperations" ADD "LocationLabel" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    ALTER TABLE be."FarmOperations" ADD "Source" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    CREATE TABLE be."FeedingEvents" (
        "Id" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "BoxId" uuid,
        "FedAt" timestamp with time zone NOT NULL,
        "FoodType" text,
        "InitialFoodGram" numeric,
        "EstimatedConsumedPercent" numeric,
        "EstimatedConsumedGram" numeric,
        "ConsumptionLevel" text,
        "Confidence" numeric,
        "MeasurementStatus" text NOT NULL,
        "Notes" text,
        "CreatedBy" uuid,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FeedingEvents" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    CREATE TABLE be."ObservationEvents" (
        "Id" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "BoxId" uuid,
        "FeedingEventId" uuid,
        "ObservedAt" timestamp with time zone NOT NULL,
        "DurationSeconds" integer,
        "ObservationType" text NOT NULL,
        "VideoMediaId" uuid,
        "ProcessingStatus" text NOT NULL,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_ObservationEvents" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    CREATE TABLE be."ScheduledFarmTasks" (
        "Id" uuid NOT NULL,
        "OwnerId" uuid NOT NULL,
        "FarmingAreaId" uuid,
        "Title" text NOT NULL,
        "Description" text,
        "RecurrenceType" text NOT NULL,
        "DaysOfWeekJson" text NOT NULL,
        "StartDate" timestamp with time zone NOT NULL,
        "EndDate" timestamp with time zone,
        "ReminderMinuteOfDay" integer NOT NULL,
        "IsEnabled" boolean NOT NULL,
        "NextRunAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_ScheduledFarmTasks" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    CREATE TABLE be."TrainingLabels" (
        "Id" uuid NOT NULL,
        "FeedingEventId" uuid,
        "ObservationEventId" uuid,
        "Ate" boolean,
        "ConsumptionLevel" text,
        "MovementLevel" text,
        "ActualWeightGram" numeric,
        "LabelSource" text NOT NULL,
        "LabeledBy" uuid,
        "LabeledAt" timestamp with time zone NOT NULL,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_TrainingLabels" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    CREATE TABLE be."WaterAnalysisRuns" (
        "Id" uuid NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "Status" character varying(32) NOT NULL,
        "CurrentStep" integer NOT NULL,
        "StartedAt" timestamp with time zone NOT NULL,
        "LastStepAt" timestamp with time zone NOT NULL,
        "CompletedAt" timestamp with time zone,
        "Ph" numeric,
        "Nh3" numeric,
        "No2" numeric,
        "No3" numeric,
        "ImageUrl" text,
        "Error" text,
        "Source" character varying(64) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_WaterAnalysisRuns" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_WaterAnalysisRuns_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    CREATE INDEX "IX_SalesOrders_FarmingAreaId" ON be."SalesOrders" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    CREATE INDEX "IX_HarvestVouchers_FarmingAreaId" ON be."HarvestVouchers" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    CREATE INDEX "IX_WaterAnalysisRuns_FarmingAreaId_StartedAt" ON be."WaterAnalysisRuns" ("FarmingAreaId", "StartedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260924164600_TrainingDataEvents') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260924164600_TrainingDataEvents', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."MoltingRecords" ADD "CameraId" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."MoltingRecords" ADD "CompletedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."MoltingRecords" ADD "PhotoUrlsJson" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."MoltingRecords" ADD "ShellLengthAfterMm" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."MoltingRecords" ADD "ShellLengthBeforeMm" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."MoltingRecords" ADD "ShellWidthAfterMm" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."MoltingRecords" ADD "ShellWidthBeforeMm" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."MoltingRecords" ADD "StartedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."MoltingRecords" ADD "WeightBeforeGram" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."FarmOperations" ADD "ActivityAfter" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."FarmOperations" ADD "ActivityBefore" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."FarmOperations" ADD "CameraId" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."FarmOperations" ADD "EatenQuantity" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."FarmOperations" ADD "FeedingDurationMinutes" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."FarmingAreas" ADD "Latitude" double precision;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."FarmingAreas" ADD "Longitude" double precision;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."CrabWeightHistories" ADD "CarapaceLengthMm" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."CrabWeightHistories" ADD "CarapaceWidthMm" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."CrabWeightHistories" ADD "PhotoUrlsJson" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."CrabWeightHistories" ADD "RecordedByName" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    ALTER TABLE be."CrabLots" ADD "ImageUrlsJson" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    CREATE TABLE be."EdgeCommands" (
        "Id" uuid NOT NULL,
        "DeviceCode" text NOT NULL,
        "Command" text NOT NULL,
        "Channel" text,
        "Status" text NOT NULL,
        "DeliveredAt" timestamp with time zone,
        "AcknowledgedAt" timestamp with time zone,
        "ResultMessage" text,
        "CorrelationId" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_EdgeCommands" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    CREATE INDEX "IX_EdgeCommands_DeviceCode_Status_CreatedAt" ON be."EdgeCommands" ("DeviceCode", "Status", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20260926075139_EdgeCommands') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260926075139_EdgeCommands', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "Analyte" character varying(16);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "CameraId" character varying(64);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "Confidence" numeric;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "ControllerId" character varying(64);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "HardwareJson" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "Notes" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "PerformedBy" character varying(128);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "SampleLocation" character varying(128);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "SampleSource" character varying(32);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "StepLogJson" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "TestCode" character varying(32);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."Alerts" ADD "IncidentId" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."Alerts" ADD "LastOccurredAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."Alerts" ADD "OccurrenceCount" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."Alerts" ADD "ProcessingBy" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."Alerts" ADD "ProcessingStartedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."Alerts" ADD "ResolutionAction" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."Alerts" ADD "ResolutionNote" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."Alerts" ADD "ResolutionReason" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."Alerts" ADD "ResolvedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    ALTER TABLE be."Alerts" ADD "ResolvedBy" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    CREATE TABLE be."FrozenCrabItems" (
        "Id" uuid NOT NULL,
        "FrozenLotId" uuid NOT NULL,
        "HarvestLineId" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "BarcodeValue" character varying(40) NOT NULL,
        "LotCode" character varying(64) NOT NULL,
        "CrabCode" character varying(64) NOT NULL,
        "HarvestVoucherCode" character varying(64),
        "HarvestDate" timestamp with time zone NOT NULL,
        "FrozenDate" timestamp with time zone NOT NULL,
        "ExpiryDate" timestamp with time zone NOT NULL,
        "WeightGram" numeric(10,2) NOT NULL,
        "Grade" character varying(1) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FrozenCrabItems" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FrozenCrabItems_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FrozenCrabItems_FrozenLots_FrozenLotId" FOREIGN KEY ("FrozenLotId") REFERENCES be."FrozenLots" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FrozenCrabItems_HarvestLines_HarvestLineId" FOREIGN KEY ("HarvestLineId") REFERENCES be."HarvestLines" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    CREATE UNIQUE INDEX "IX_FrozenCrabItems_BarcodeValue" ON be."FrozenCrabItems" ("BarcodeValue");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    CREATE INDEX "IX_FrozenCrabItems_CrabId" ON be."FrozenCrabItems" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    CREATE INDEX "IX_FrozenCrabItems_FrozenLotId" ON be."FrozenCrabItems" ("FrozenLotId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    CREATE UNIQUE INDEX "IX_FrozenCrabItems_HarvestLineId" ON be."FrozenCrabItems" ("HarvestLineId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261003105028_AddFrozenCrabItems') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261003105028_AddFrozenCrabItems', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261007084724_RepairMissingFrozenCrabItems') THEN
    CREATE TABLE IF NOT EXISTS be."FrozenCrabItems" (
        "Id" uuid NOT NULL,
        "FrozenLotId" uuid NOT NULL,
        "HarvestLineId" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "BarcodeValue" character varying(40) NOT NULL,
        "LotCode" character varying(64) NOT NULL,
        "CrabCode" character varying(64) NOT NULL,
        "HarvestVoucherCode" character varying(64) NULL,
        "HarvestDate" timestamp with time zone NOT NULL,
        "FrozenDate" timestamp with time zone NOT NULL,
        "ExpiryDate" timestamp with time zone NOT NULL,
        "WeightGram" numeric(10,2) NOT NULL,
        "Grade" character varying(1) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NULL,
        CONSTRAINT "PK_FrozenCrabItems" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FrozenCrabItems_Crabs_CrabId"
            FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FrozenCrabItems_FrozenLots_FrozenLotId"
            FOREIGN KEY ("FrozenLotId") REFERENCES be."FrozenLots" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FrozenCrabItems_HarvestLines_HarvestLineId"
            FOREIGN KEY ("HarvestLineId") REFERENCES be."HarvestLines" ("Id") ON DELETE RESTRICT
    );
    CREATE UNIQUE INDEX IF NOT EXISTS "IX_FrozenCrabItems_BarcodeValue"
        ON be."FrozenCrabItems" ("BarcodeValue");
    CREATE INDEX IF NOT EXISTS "IX_FrozenCrabItems_CrabId"
        ON be."FrozenCrabItems" ("CrabId");
    CREATE INDEX IF NOT EXISTS "IX_FrozenCrabItems_FrozenLotId"
        ON be."FrozenCrabItems" ("FrozenLotId");
    CREATE UNIQUE INDEX IF NOT EXISTS "IX_FrozenCrabItems_HarvestLineId"
        ON be."FrozenCrabItems" ("HarvestLineId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261007084724_RepairMissingFrozenCrabItems') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261007084724_RepairMissingFrozenCrabItems', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    ALTER TABLE be."Devices" ADD "CredentialHash" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    ALTER TABLE be."Devices" ADD "EdgeState" text NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    ALTER TABLE be."Devices" ADD "KioskId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    ALTER TABLE be."Devices" ADD "PendingSecret" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    ALTER TABLE be."AppUsers" ADD "LastLoginIp" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    ALTER TABLE be."AppUsers" ADD "LastUserAgent" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE TABLE be."AiManagedServices" (
        "Id" uuid NOT NULL,
        "Name" text NOT NULL,
        "ModelName" text NOT NULL,
        "Version" text NOT NULL,
        "PreviousVersion" text,
        "Status" text NOT NULL,
        "DeviceLabel" text,
        "ConfidenceThreshold" numeric(5,2) NOT NULL,
        "FrameSamplingFps" numeric(6,2) NOT NULL,
        "BatchSize" integer NOT NULL,
        "DetectionClassesJson" text NOT NULL,
        "StartedAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_AiManagedServices" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE TABLE be."BackupScheduleSettings" (
        "Id" uuid NOT NULL,
        "Enabled" boolean NOT NULL,
        "Frequency" text NOT NULL,
        "BackupTime" text NOT NULL,
        "RetentionDays" integer NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_BackupScheduleSettings" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE TABLE be."CameraRecordingSettings" (
        "Id" uuid NOT NULL,
        "DeviceId" uuid NOT NULL,
        "Mode" text NOT NULL,
        "RetentionDays" integer NOT NULL,
        "VideoQuality" text,
        "Fps" integer,
        "MaxStorageGb" integer,
        "WeeklyScheduleJson" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CameraRecordingSettings" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CameraRecordingSettings_Devices_DeviceId" FOREIGN KEY ("DeviceId") REFERENCES be."Devices" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE TABLE be."FarmKiosks" (
        "Id" uuid NOT NULL,
        "Code" text NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "Name" text,
        "Status" text NOT NULL,
        "LastSeenAt" timestamp with time zone,
        "LanIp" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FarmKiosks" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FarmKiosks_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE TABLE be."SecurityPolicySettings" (
        "Id" uuid NOT NULL,
        "SessionDays" integer NOT NULL,
        "FailedLoginAlertThreshold" integer NOT NULL,
        "RequireConfirmRestore" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_SecurityPolicySettings" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE TABLE be."ServiceApiKeys" (
        "Id" uuid NOT NULL,
        "Name" text NOT NULL,
        "Prefix" text NOT NULL,
        "KeyHash" text NOT NULL,
        "LastUsedAt" timestamp with time zone,
        "RevokedAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_ServiceApiKeys" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE TABLE be."SystemDeployments" (
        "Id" uuid NOT NULL,
        "Component" text NOT NULL,
        "Version" text NOT NULL,
        "Environment" text NOT NULL,
        "Status" text NOT NULL,
        "DeployedBy" text,
        "DeployedByUserId" uuid,
        "DeployedAt" timestamp with time zone NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_SystemDeployments" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE TABLE be."KioskCredentials" (
        "Id" uuid NOT NULL,
        "KioskId" uuid NOT NULL,
        "SecretHash" text NOT NULL,
        "RevokedAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_KioskCredentials" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_KioskCredentials_FarmKiosks_KioskId" FOREIGN KEY ("KioskId") REFERENCES be."FarmKiosks" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE TABLE be."KioskProvisioningCodes" (
        "Id" uuid NOT NULL,
        "KioskId" uuid NOT NULL,
        "Code" text NOT NULL,
        "ExpiresAt" timestamp with time zone NOT NULL,
        "UsedAt" timestamp with time zone,
        "RevokedAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_KioskProvisioningCodes" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_KioskProvisioningCodes_FarmKiosks_KioskId" FOREIGN KEY ("KioskId") REFERENCES be."FarmKiosks" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE UNIQUE INDEX "IX_CameraRecordingSettings_DeviceId" ON be."CameraRecordingSettings" ("DeviceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE UNIQUE INDEX "IX_FarmKiosks_Code" ON be."FarmKiosks" ("Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE INDEX "IX_FarmKiosks_FarmingAreaId" ON be."FarmKiosks" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE INDEX "IX_KioskCredentials_KioskId" ON be."KioskCredentials" ("KioskId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE INDEX "IX_KioskProvisioningCodes_Code" ON be."KioskProvisioningCodes" ("Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE INDEX "IX_KioskProvisioningCodes_KioskId" ON be."KioskProvisioningCodes" ("KioskId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    CREATE INDEX "IX_ServiceApiKeys_Prefix" ON be."ServiceApiKeys" ("Prefix");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014082355_SystemPlatform') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261014082355_SystemPlatform', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014083000_SystemPlatformEnsure') THEN
    ALTER TABLE be."Devices"
    ADD COLUMN IF NOT EXISTS "CredentialHash" text NULL,
    ADD COLUMN IF NOT EXISTS "EdgeState" text NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS "KioskId" uuid NULL,
    ADD COLUMN IF NOT EXISTS "PendingSecret" text NULL;

    ALTER TABLE be."AppUsers"
    ADD COLUMN IF NOT EXISTS "LastLoginIp" text NULL,
    ADD COLUMN IF NOT EXISTS "LastUserAgent" text NULL;

    CREATE TABLE IF NOT EXISTS be."AiManagedServices" (
        "Id" uuid NOT NULL,
        "Name" text NOT NULL,
        "ModelName" text NOT NULL,
        "Version" text NOT NULL,
        "PreviousVersion" text NULL,
        "Status" text NOT NULL,
        "DeviceLabel" text NULL,
        "ConfidenceThreshold" numeric(5,2) NOT NULL,
        "FrameSamplingFps" numeric(6,2) NOT NULL,
        "BatchSize" integer NOT NULL,
        "DetectionClassesJson" text NOT NULL,
        "StartedAt" timestamp with time zone NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NULL,
        CONSTRAINT "PK_AiManagedServices" PRIMARY KEY ("Id")
    );

    CREATE TABLE IF NOT EXISTS be."BackupScheduleSettings" (
        "Id" uuid NOT NULL,
        "Enabled" boolean NOT NULL,
        "Frequency" text NOT NULL,
        "BackupTime" text NOT NULL,
        "RetentionDays" integer NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NULL,
        CONSTRAINT "PK_BackupScheduleSettings" PRIMARY KEY ("Id")
    );

    CREATE TABLE IF NOT EXISTS be."CameraRecordingSettings" (
        "Id" uuid NOT NULL,
        "DeviceId" uuid NOT NULL,
        "Mode" text NOT NULL,
        "RetentionDays" integer NOT NULL,
        "VideoQuality" text NULL,
        "Fps" integer NULL,
        "MaxStorageGb" integer NULL,
        "WeeklyScheduleJson" text NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NULL,
        CONSTRAINT "PK_CameraRecordingSettings" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CameraRecordingSettings_Devices_DeviceId"
            FOREIGN KEY ("DeviceId") REFERENCES be."Devices" ("Id") ON DELETE CASCADE
    );

    CREATE UNIQUE INDEX IF NOT EXISTS "IX_CameraRecordingSettings_DeviceId"
    ON be."CameraRecordingSettings" ("DeviceId");

    CREATE TABLE IF NOT EXISTS be."SecurityPolicySettings" (
        "Id" uuid NOT NULL,
        "SessionDays" integer NOT NULL,
        "FailedLoginAlertThreshold" integer NOT NULL,
        "RequireConfirmRestore" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NULL,
        CONSTRAINT "PK_SecurityPolicySettings" PRIMARY KEY ("Id")
    );

    CREATE TABLE IF NOT EXISTS be."ServiceApiKeys" (
        "Id" uuid NOT NULL,
        "Name" text NOT NULL,
        "Prefix" text NOT NULL,
        "KeyHash" text NOT NULL,
        "LastUsedAt" timestamp with time zone NULL,
        "RevokedAt" timestamp with time zone NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NULL,
        CONSTRAINT "PK_ServiceApiKeys" PRIMARY KEY ("Id")
    );

    CREATE INDEX IF NOT EXISTS "IX_ServiceApiKeys_Prefix"
    ON be."ServiceApiKeys" ("Prefix");

    CREATE TABLE IF NOT EXISTS be."SystemDeployments" (
        "Id" uuid NOT NULL,
        "Component" text NOT NULL,
        "Version" text NOT NULL,
        "Environment" text NOT NULL,
        "Status" text NOT NULL,
        "DeployedBy" text NULL,
        "DeployedByUserId" uuid NULL,
        "DeployedAt" timestamp with time zone NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NULL,
        CONSTRAINT "PK_SystemDeployments" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261014083000_SystemPlatformEnsure') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261014083000_SystemPlatformEnsure', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020074222_AddNotificationRules') THEN
    DROP INDEX be."IX_Notifications_UserId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020074222_AddNotificationRules') THEN
    ALTER TABLE be."Notifications" ADD "TypeCode" character varying(64);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020074222_AddNotificationRules') THEN
    CREATE TABLE be."NotificationRules" (
        "Id" uuid NOT NULL,
        "TypeCode" character varying(64) NOT NULL,
        "DisplayName" character varying(128) NOT NULL,
        "IsEnabled" boolean NOT NULL,
        "MinSeverity" character varying(16),
        "RecipientRoles" character varying(256) NOT NULL,
        "ScopeByArea" boolean NOT NULL,
        "ChannelCodes" character varying(128) NOT NULL,
        "TitleTemplate" character varying(256),
        "BodyTemplate" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_NotificationRules" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020074222_AddNotificationRules') THEN
    CREATE INDEX "IX_Notifications_UserId_TypeCode" ON be."Notifications" ("UserId", "TypeCode");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020074222_AddNotificationRules') THEN
    CREATE UNIQUE INDEX "IX_NotificationRules_TypeCode" ON be."NotificationRules" ("TypeCode");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020074222_AddNotificationRules') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261020074222_AddNotificationRules', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020121204_AddMortalityWeightSnapshot') THEN
    ALTER TABLE be."CrabMortalityRecords" ADD "BoxId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020121204_AddMortalityWeightSnapshot') THEN
    ALTER TABLE be."CrabMortalityRecords" ADD "CarapaceLengthMm" numeric(10,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020121204_AddMortalityWeightSnapshot') THEN
    ALTER TABLE be."CrabMortalityRecords" ADD "CarapaceWidthMm" numeric(10,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020121204_AddMortalityWeightSnapshot') THEN
    ALTER TABLE be."CrabMortalityRecords" ADD "WeightGram" numeric(10,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020121204_AddMortalityWeightSnapshot') THEN
    CREATE INDEX "IX_CrabMortalityRecords_BoxId" ON be."CrabMortalityRecords" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020121204_AddMortalityWeightSnapshot') THEN
    ALTER TABLE be."CrabMortalityRecords" ADD CONSTRAINT "FK_CrabMortalityRecords_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261020121204_AddMortalityWeightSnapshot') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261020121204_AddMortalityWeightSnapshot', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261027094005_UseFarmingAreasForUserAssignments') THEN
    ALTER TABLE be."AppUsers" ADD "FarmingAreaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261027094005_UseFarmingAreasForUserAssignments') THEN
    CREATE TABLE be."FarmingAreaAdministrators" (
        "UserId" uuid NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        CONSTRAINT "PK_FarmingAreaAdministrators" PRIMARY KEY ("UserId", "FarmingAreaId"),
        CONSTRAINT "FK_FarmingAreaAdministrators_AppUsers_UserId" FOREIGN KEY ("UserId") REFERENCES be."AppUsers" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_FarmingAreaAdministrators_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261027094005_UseFarmingAreasForUserAssignments') THEN
    CREATE INDEX "IX_AppUsers_FarmingAreaId" ON be."AppUsers" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261027094005_UseFarmingAreasForUserAssignments') THEN
    CREATE INDEX "IX_FarmingAreaAdministrators_FarmingAreaId" ON be."FarmingAreaAdministrators" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261027094005_UseFarmingAreasForUserAssignments') THEN
    INSERT INTO be."FarmingAreaAdministrators" ("UserId", "FarmingAreaId")
    SELECT area."OwnerId", area."Id"
    FROM be."FarmingAreas" AS area
    INNER JOIN be."AppUsers" AS admin ON admin."Id" = area."OwnerId"
    WHERE admin."Role" IN ('FarmAdministrator', 'FarmOwner')
    ON CONFLICT ("UserId", "FarmingAreaId") DO NOTHING;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261027094005_UseFarmingAreasForUserAssignments') THEN
    ALTER TABLE be."AppUsers" ADD CONSTRAINT "FK_AppUsers_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261027094005_UseFarmingAreasForUserAssignments') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261027094005_UseFarmingAreasForUserAssignments', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261029040803_AddEmployeeIdSequenceObjects') THEN
    CREATE SEQUENCE be.employee_id_sequence START WITH 1 INCREMENT BY 1 NO MINVALUE NO MAXVALUE NO CYCLE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261029040803_AddEmployeeIdSequenceObjects') THEN
    SELECT setval(
        'be.employee_id_sequence'::regclass,
        COALESCE(
            MAX(substring("EmployeeId" from '^EMP-([0-9]+)$')::bigint),
            0
        ) + 1,
        false
        )
    FROM be."AppUsers";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261029040803_AddEmployeeIdSequenceObjects') THEN
    CREATE UNIQUE INDEX "IX_AppUsers_EmployeeId" ON be."AppUsers" ("EmployeeId") WHERE "EmployeeId" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261029040803_AddEmployeeIdSequenceObjects') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261029040803_AddEmployeeIdSequenceObjects', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    ALTER TABLE be."AppUsers" DROP CONSTRAINT "FK_AppUsers_FarmingAreas_FarmingAreaId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    DROP INDEX be."IX_AppUsers_EmployeeId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    DROP INDEX be."IX_AppUsers_FarmingAreaId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    DROP SEQUENCE be.employee_id_sequence;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    ALTER TABLE be."AppUsers" RENAME COLUMN "EmployeeId" TO "UserCode";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE SEQUENCE be.user_code_fad_seq START WITH 1 INCREMENT BY 1 NO MINVALUE NO MAXVALUE NO CYCLE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE SEQUENCE be.user_code_fmn_seq START WITH 1 INCREMENT BY 1 NO MINVALUE NO MAXVALUE NO CYCLE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE SEQUENCE be.user_code_fst_seq START WITH 1 INCREMENT BY 1 NO MINVALUE NO MAXVALUE NO CYCLE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE SEQUENCE be.user_code_sad_seq START WITH 1 INCREMENT BY 1 NO MINVALUE NO MAXVALUE NO CYCLE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE TABLE be."FarmManagerAssignments" (
        "Id" uuid NOT NULL,
        "ManagerUserId" uuid NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "AssignedByUserId" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FarmManagerAssignments" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FarmManagerAssignments_AppUsers_AssignedByUserId" FOREIGN KEY ("AssignedByUserId") REFERENCES be."AppUsers" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FarmManagerAssignments_AppUsers_ManagerUserId" FOREIGN KEY ("ManagerUserId") REFERENCES be."AppUsers" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_FarmManagerAssignments_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE TABLE be."FarmStaffAssignments" (
        "Id" uuid NOT NULL,
        "StaffUserId" uuid NOT NULL,
        "ManagerUserId" uuid NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "AssignedByUserId" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FarmStaffAssignments" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FarmStaffAssignments_AppUsers_AssignedByUserId" FOREIGN KEY ("AssignedByUserId") REFERENCES be."AppUsers" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FarmStaffAssignments_AppUsers_ManagerUserId" FOREIGN KEY ("ManagerUserId") REFERENCES be."AppUsers" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FarmStaffAssignments_AppUsers_StaffUserId" FOREIGN KEY ("StaffUserId") REFERENCES be."AppUsers" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_FarmStaffAssignments_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE UNIQUE INDEX "IX_AppUsers_UserCode" ON be."AppUsers" ("UserCode") WHERE "UserCode" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE INDEX "IX_FarmManagerAssignments_AssignedByUserId" ON be."FarmManagerAssignments" ("AssignedByUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE INDEX "IX_FarmManagerAssignments_FarmingAreaId" ON be."FarmManagerAssignments" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE UNIQUE INDEX "IX_FarmManagerAssignments_ManagerUserId" ON be."FarmManagerAssignments" ("ManagerUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE INDEX "IX_FarmStaffAssignments_AssignedByUserId" ON be."FarmStaffAssignments" ("AssignedByUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE INDEX "IX_FarmStaffAssignments_FarmingAreaId" ON be."FarmStaffAssignments" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE INDEX "IX_FarmStaffAssignments_ManagerUserId" ON be."FarmStaffAssignments" ("ManagerUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    CREATE UNIQUE INDEX "IX_FarmStaffAssignments_StaffUserId" ON be."FarmStaffAssignments" ("StaffUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    INSERT INTO be."FarmManagerAssignments"
        ("Id", "ManagerUserId", "FarmingAreaId", "AssignedByUserId", "CreatedAt")
    SELECT gen_random_uuid(), u."Id", u."FarmingAreaId", area."OwnerId", NOW()
    FROM be."AppUsers" AS u
    INNER JOIN be."FarmingAreas" AS area ON area."Id" = u."FarmingAreaId"
    WHERE u."Role" = 'FarmManager'
      AND u."FarmingAreaId" IS NOT NULL;

    INSERT INTO be."FarmStaffAssignments"
        ("Id", "StaffUserId", "ManagerUserId", "FarmingAreaId", "AssignedByUserId", "CreatedAt")
    SELECT gen_random_uuid(), staff."Id", mgr."ManagerUserId", staff."FarmingAreaId", area."OwnerId", NOW()
    FROM be."AppUsers" AS staff
    INNER JOIN LATERAL (
        SELECT assignment."ManagerUserId"
        FROM be."FarmManagerAssignments" AS assignment
        WHERE assignment."FarmingAreaId" = staff."FarmingAreaId"
        ORDER BY assignment."CreatedAt"
        LIMIT 1
    ) AS mgr ON TRUE
    INNER JOIN be."FarmingAreas" AS area ON area."Id" = staff."FarmingAreaId"
    WHERE staff."Role" IN ('FarmStaff', 'Staff')
      AND staff."FarmingAreaId" IS NOT NULL;

    WITH ranked AS (
        SELECT "Id", ROW_NUMBER() OVER (ORDER BY "CreatedAt", "Id") AS n
        FROM be."AppUsers"
        WHERE "Role" IN ('SystemAdministrator', 'SystemAdmin')
    )
    UPDATE be."AppUsers" AS u
    SET "UserCode" = 'SAD-' || LPAD(ranked.n::text, 5, '0')
    FROM ranked
    WHERE u."Id" = ranked."Id";

    WITH ranked AS (
        SELECT "Id", ROW_NUMBER() OVER (ORDER BY "CreatedAt", "Id") AS n
        FROM be."AppUsers"
        WHERE "Role" IN ('FarmAdministrator', 'FarmOwner')
    )
    UPDATE be."AppUsers" AS u
    SET "UserCode" = 'FAD-' || LPAD(ranked.n::text, 5, '0')
    FROM ranked
    WHERE u."Id" = ranked."Id";

    WITH ranked AS (
        SELECT "Id", ROW_NUMBER() OVER (ORDER BY "CreatedAt", "Id") AS n
        FROM be."AppUsers"
        WHERE "Role" = 'FarmManager'
    )
    UPDATE be."AppUsers" AS u
    SET "UserCode" = 'FMN-' || LPAD(ranked.n::text, 5, '0')
    FROM ranked
    WHERE u."Id" = ranked."Id";

    WITH ranked AS (
        SELECT "Id", ROW_NUMBER() OVER (ORDER BY "CreatedAt", "Id") AS n
        FROM be."AppUsers"
        WHERE "Role" IN ('FarmStaff', 'Staff')
    )
    UPDATE be."AppUsers" AS u
    SET "UserCode" = 'FST-' || LPAD(ranked.n::text, 5, '0')
    FROM ranked
    WHERE u."Id" = ranked."Id";

    DO $$
    BEGIN
        PERFORM setval('be.user_code_sad_seq', COALESCE((SELECT MAX(substring("UserCode" FROM '^SAD-([0-9]+)$')::bigint) FROM be."AppUsers"), 0) + 1, false);
        PERFORM setval('be.user_code_fad_seq', COALESCE((SELECT MAX(substring("UserCode" FROM '^FAD-([0-9]+)$')::bigint) FROM be."AppUsers"), 0) + 1, false);
        PERFORM setval('be.user_code_fmn_seq', COALESCE((SELECT MAX(substring("UserCode" FROM '^FMN-([0-9]+)$')::bigint) FROM be."AppUsers"), 0) + 1, false);
        PERFORM setval('be.user_code_fst_seq', COALESCE((SELECT MAX(substring("UserCode" FROM '^FST-([0-9]+)$')::bigint) FROM be."AppUsers"), 0) + 1, false);
    END $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    ALTER TABLE be."AppUsers" DROP COLUMN "FarmingAreaId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111082623_SplitUserAssignmentsAndUserCode') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111082623_SplitUserAssignmentsAndUserCode', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111085052_OneFarmAdministratorPerArea') THEN
    DELETE FROM be."FarmingAreaAdministrators" AS extra
    USING (
        SELECT link."UserId",
               link."FarmingAreaId",
               ROW_NUMBER() OVER (
                   PARTITION BY link."FarmingAreaId"
                   ORDER BY CASE WHEN link."UserId" = area."OwnerId" THEN 0 ELSE 1 END,
                            link."UserId"
               ) AS rn
        FROM be."FarmingAreaAdministrators" AS link
        INNER JOIN be."FarmingAreas" AS area ON area."Id" = link."FarmingAreaId"
    ) AS ranked
    WHERE extra."UserId" = ranked."UserId"
      AND extra."FarmingAreaId" = ranked."FarmingAreaId"
      AND ranked.rn > 1;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111085052_OneFarmAdministratorPerArea') THEN
    DROP INDEX be."IX_FarmingAreaAdministrators_FarmingAreaId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111085052_OneFarmAdministratorPerArea') THEN
    CREATE UNIQUE INDEX "IX_FarmingAreaAdministrators_FarmingAreaId" ON be."FarmingAreaAdministrators" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111085052_OneFarmAdministratorPerArea') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111085052_OneFarmAdministratorPerArea', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111090045_DropFarmingAreaOwnerId') THEN
    INSERT INTO be."FarmingAreaAdministrators" ("UserId", "FarmingAreaId")
    SELECT area."OwnerId", area."Id"
    FROM be."FarmingAreas" AS area
    INNER JOIN be."AppUsers" AS admin ON admin."Id" = area."OwnerId"
    WHERE admin."Role" IN ('FarmAdministrator', 'FarmOwner')
      AND NOT EXISTS (
        SELECT 1
        FROM be."FarmingAreaAdministrators" AS link
        WHERE link."FarmingAreaId" = area."Id")
    ON CONFLICT DO NOTHING;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111090045_DropFarmingAreaOwnerId') THEN
    ALTER TABLE be."FarmingAreas" DROP CONSTRAINT "FK_FarmingAreas_AppUsers_OwnerId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111090045_DropFarmingAreaOwnerId') THEN
    DROP INDEX be."IX_FarmingAreas_OwnerId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111090045_DropFarmingAreaOwnerId') THEN
    ALTER TABLE be."FarmingAreas" DROP COLUMN "OwnerId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111090045_DropFarmingAreaOwnerId') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111090045_DropFarmingAreaOwnerId', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111123443_ScopeAlertThresholdByArea') THEN
    ALTER TABLE be."AlertThresholds" ADD "FarmingAreaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111123443_ScopeAlertThresholdByArea') THEN
    ALTER TABLE be."AlertThresholds" ADD "WaterSystemId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111123443_ScopeAlertThresholdByArea') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111123443_ScopeAlertThresholdByArea', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111123546_LinkAlertThresholdToArea') THEN
    CREATE INDEX "IX_AlertThresholds_FarmingAreaId" ON be."AlertThresholds" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111123546_LinkAlertThresholdToArea') THEN
    CREATE INDEX "IX_AlertThresholds_WaterSystemId" ON be."AlertThresholds" ("WaterSystemId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111123546_LinkAlertThresholdToArea') THEN
    ALTER TABLE be."AlertThresholds" ADD CONSTRAINT "FK_AlertThresholds_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111123546_LinkAlertThresholdToArea') THEN
    ALTER TABLE be."AlertThresholds" ADD CONSTRAINT "FK_AlertThresholds_WaterSystems_WaterSystemId" FOREIGN KEY ("WaterSystemId") REFERENCES be."WaterSystems" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111123546_LinkAlertThresholdToArea') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111123546_LinkAlertThresholdToArea', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111131459_RecordCrabLotAreasAndClose') THEN
    ALTER TABLE be."CrabLots" ADD "CloseDisposition" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111131459_RecordCrabLotAreasAndClose') THEN
    ALTER TABLE be."CrabLots" ADD "ClosedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111131459_RecordCrabLotAreasAndClose') THEN
    ALTER TABLE be."CrabLots" ADD "StockedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111131459_RecordCrabLotAreasAndClose') THEN
    ALTER TABLE be."CrabLots" ADD "UnmoltedCountAtClose" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111131459_RecordCrabLotAreasAndClose') THEN
    CREATE TABLE be."CrabLotAreas" (
        "Id" uuid NOT NULL,
        "CrabLotId" uuid NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CrabLotAreas" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CrabLotAreas_CrabLots_CrabLotId" FOREIGN KEY ("CrabLotId") REFERENCES be."CrabLots" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_CrabLotAreas_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111131459_RecordCrabLotAreasAndClose') THEN
    CREATE UNIQUE INDEX "IX_CrabLotAreas_CrabLotId_FarmingAreaId" ON be."CrabLotAreas" ("CrabLotId", "FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111131459_RecordCrabLotAreasAndClose') THEN
    CREATE INDEX "IX_CrabLotAreas_FarmingAreaId" ON be."CrabLotAreas" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111131459_RecordCrabLotAreasAndClose') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111131459_RecordCrabLotAreasAndClose', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132024_SplitHarvestApprovalAndExecution') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ApprovedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132024_SplitHarvestApprovalAndExecution') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ApprovedByUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132024_SplitHarvestApprovalAndExecution') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ConfirmedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132024_SplitHarvestApprovalAndExecution') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ConfirmedByUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132024_SplitHarvestApprovalAndExecution') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ExecutionCompletedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132024_SplitHarvestApprovalAndExecution') THEN
    ALTER TABLE be."HarvestVouchers" ADD "PerformedByUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132024_SplitHarvestApprovalAndExecution') THEN
    ALTER TABLE be."HarvestVouchers" ADD "RejectionReason" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132024_SplitHarvestApprovalAndExecution') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111132024_SplitHarvestApprovalAndExecution', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    ALTER TABLE be."FrozenLots" ADD "FarmingAreaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    UPDATE be."FrozenLots" AS lot
    SET "FarmingAreaId" = voucher."FarmingAreaId"
    FROM be."HarvestVouchers" AS voucher
    WHERE lot."HarvestVoucherId" = voucher."Id"
      AND voucher."FarmingAreaId" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    CREATE TABLE be."FrozenStorageTransactions" (
        "Id" uuid NOT NULL,
        "TransactionCode" character varying(32) NOT NULL,
        "FrozenLotId" uuid NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "Type" text NOT NULL,
        "Status" text NOT NULL,
        "RequestedQuantity" integer NOT NULL,
        "RequestedWeightKg" numeric(12,3) NOT NULL,
        "ActualQuantity" integer,
        "ActualWeightKg" numeric(12,3),
        "CreatedByUserId" uuid NOT NULL,
        "ApprovedByUserId" uuid,
        "ApprovedAt" timestamp with time zone,
        "RejectionReason" character varying(500),
        "PerformedByUserId" uuid,
        "PerformedAt" timestamp with time zone,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FrozenStorageTransactions" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FrozenStorageTransactions_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FrozenStorageTransactions_FrozenLots_FrozenLotId" FOREIGN KEY ("FrozenLotId") REFERENCES be."FrozenLots" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    CREATE TABLE be."FrozenInventoryAdjustments" (
        "Id" uuid NOT NULL,
        "FrozenLotId" uuid NOT NULL,
        "FrozenStorageTransactionId" uuid NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "QuantityDelta" integer NOT NULL,
        "WeightDeltaKg" numeric(12,3) NOT NULL,
        "QuantityBefore" integer NOT NULL,
        "QuantityAfter" integer NOT NULL,
        "WeightBeforeKg" numeric(12,3) NOT NULL,
        "WeightAfterKg" numeric(12,3) NOT NULL,
        "PerformedByUserId" uuid NOT NULL,
        "Reason" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FrozenInventoryAdjustments" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FrozenInventoryAdjustments_FrozenLots_FrozenLotId" FOREIGN KEY ("FrozenLotId") REFERENCES be."FrozenLots" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FrozenInventoryAdjustments_FrozenStorageTransactions_Frozen~" FOREIGN KEY ("FrozenStorageTransactionId") REFERENCES be."FrozenStorageTransactions" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    CREATE INDEX "IX_FrozenLots_FarmingAreaId" ON be."FrozenLots" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    CREATE INDEX "IX_FrozenInventoryAdjustments_FarmingAreaId_CreatedAt" ON be."FrozenInventoryAdjustments" ("FarmingAreaId", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    CREATE INDEX "IX_FrozenInventoryAdjustments_FrozenLotId" ON be."FrozenInventoryAdjustments" ("FrozenLotId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    CREATE UNIQUE INDEX "IX_FrozenInventoryAdjustments_FrozenStorageTransactionId" ON be."FrozenInventoryAdjustments" ("FrozenStorageTransactionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    CREATE INDEX "IX_FrozenStorageTransactions_FarmingAreaId_Status" ON be."FrozenStorageTransactions" ("FarmingAreaId", "Status");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    CREATE INDEX "IX_FrozenStorageTransactions_FrozenLotId" ON be."FrozenStorageTransactions" ("FrozenLotId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    CREATE UNIQUE INDEX "IX_FrozenStorageTransactions_TransactionCode" ON be."FrozenStorageTransactions" ("TransactionCode");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    ALTER TABLE be."FrozenLots" ADD CONSTRAINT "FK_FrozenLots_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111132819_SplitFrozenLotInventoryTransactions') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111132819_SplitFrozenLotInventoryTransactions', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111134118_ApproveProductQrAssignments') THEN
    ALTER TABLE be."QrCodes" ADD "ApprovalStatus" text NOT NULL DEFAULT 'Approved';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111134118_ApproveProductQrAssignments') THEN
    ALTER TABLE be."QrCodes" ADD "ApprovedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111134118_ApproveProductQrAssignments') THEN
    ALTER TABLE be."QrCodes" ADD "ApprovedByUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111134118_ApproveProductQrAssignments') THEN
    ALTER TABLE be."QrCodes" ADD "ProposedByUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111134118_ApproveProductQrAssignments') THEN
    ALTER TABLE be."QrCodes" ADD "RejectionReason" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111134118_ApproveProductQrAssignments') THEN
    CREATE INDEX "IX_QrCodes_ApprovalStatus_IsActive" ON be."QrCodes" ("ApprovalStatus", "IsActive");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111134118_ApproveProductQrAssignments') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111134118_ApproveProductQrAssignments', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111135142_AuditCrabEventCorrections') THEN
    ALTER TABLE be."MoltingRecords" ADD "IsVoided" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111135142_AuditCrabEventCorrections') THEN
    ALTER TABLE be."MoltingRecords" ADD "VoidReason" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111135142_AuditCrabEventCorrections') THEN
    ALTER TABLE be."MoltingRecords" ADD "VoidedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111135142_AuditCrabEventCorrections') THEN
    ALTER TABLE be."MoltingRecords" ADD "VoidedByUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111135142_AuditCrabEventCorrections') THEN
    CREATE TABLE be."CrabEventCorrections" (
        "Id" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "EventType" character varying(32) NOT NULL,
        "EventId" uuid NOT NULL,
        "Action" character varying(32) NOT NULL,
        "PreviousDataJson" text NOT NULL,
        "NewDataJson" text NOT NULL,
        "Reason" character varying(500) NOT NULL,
        "CorrectedByUserId" uuid NOT NULL,
        "CorrectedAt" timestamp with time zone NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CrabEventCorrections" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CrabEventCorrections_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111135142_AuditCrabEventCorrections') THEN
    CREATE INDEX "IX_CrabEventCorrections_CrabId" ON be."CrabEventCorrections" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111135142_AuditCrabEventCorrections') THEN
    CREATE INDEX "IX_CrabEventCorrections_EventType_EventId_CorrectedAt" ON be."CrabEventCorrections" ("EventType", "EventId", "CorrectedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111135142_AuditCrabEventCorrections') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111135142_AuditCrabEventCorrections', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151348_AddCrabLotCloseSnapshot') THEN
    ALTER TABLE be."CrabLots" ADD "AliveCountAtClose" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151348_AddCrabLotCloseSnapshot') THEN
    ALTER TABLE be."CrabLots" ADD "DeadCountAtClose" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151348_AddCrabLotCloseSnapshot') THEN
    ALTER TABLE be."CrabLots" ADD "HarvestedCountAtClose" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151348_AddCrabLotCloseSnapshot') THEN
    ALTER TABLE be."CrabLots" ADD "MoltedCountAtClose" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151348_AddCrabLotCloseSnapshot') THEN
    ALTER TABLE be."CrabLots" ADD "RegisteredCountAtClose" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151348_AddCrabLotCloseSnapshot') THEN
    ALTER TABLE be."CrabLots" ADD "UnstockedCountAtClose" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151348_AddCrabLotCloseSnapshot') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111151348_AddCrabLotCloseSnapshot', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151938_BackfillHistoricalCrabLotAreas') THEN
    CREATE TABLE be."CrabLotAreaReviewItems" (
        "Id" uuid NOT NULL,
        "CrabLotId" uuid NOT NULL,
        "Reason" character varying(256) NOT NULL,
        "ResolvedAt" timestamp with time zone,
        "ResolutionNotes" character varying(1000),
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CrabLotAreaReviewItems" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CrabLotAreaReviewItems_CrabLots_CrabLotId" FOREIGN KEY ("CrabLotId") REFERENCES be."CrabLots" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151938_BackfillHistoricalCrabLotAreas') THEN
    CREATE UNIQUE INDEX "IX_CrabLotAreaReviewItems_CrabLotId" ON be."CrabLotAreaReviewItems" ("CrabLotId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151938_BackfillHistoricalCrabLotAreas') THEN
    WITH "TrustedLotAreas" AS
    (
        SELECT c."CrabLotId", r."FarmingAreaId"
        FROM "be"."CrabBoxAllocations" a
        INNER JOIN "be"."Crabs" c ON c."Id" = a."CrabId"
        INNER JOIN "be"."Boxes" b ON b."Id" = a."BoxId"
        INNER JOIN "be"."FarmingRows" r ON r."Id" = b."FarmingRowId"

        UNION

        SELECT c."CrabLotId", r."FarmingAreaId"
        FROM "be"."Crabs" c
        INNER JOIN "be"."Boxes" b ON b."Id" = c."BoxId"
        INNER JOIN "be"."FarmingRows" r ON r."Id" = b."FarmingRowId"

        UNION

        SELECT c."CrabLotId", r."FarmingAreaId"
        FROM "be"."MoltingRecords" m
        INNER JOIN "be"."Crabs" c ON c."Id" = m."CrabId"
        INNER JOIN "be"."Boxes" b ON b."Id" = m."BoxId"
        INNER JOIN "be"."FarmingRows" r ON r."Id" = b."FarmingRowId"

        UNION

        SELECT c."CrabLotId", r."FarmingAreaId"
        FROM "be"."CrabMortalityRecords" m
        INNER JOIN "be"."Crabs" c ON c."Id" = m."CrabId"
        INNER JOIN "be"."Boxes" b ON b."Id" = m."BoxId"
        INNER JOIN "be"."FarmingRows" r ON r."Id" = b."FarmingRowId"

        UNION

        SELECT c."CrabLotId", r."FarmingAreaId"
        FROM "be"."HarvestLines" h
        INNER JOIN "be"."Crabs" c ON c."Id" = h."CrabId"
        INNER JOIN "be"."Boxes" b ON b."Id" = h."BoxId"
        INNER JOIN "be"."FarmingRows" r ON r."Id" = b."FarmingRowId"
    )
    INSERT INTO "be"."CrabLotAreas"
        ("Id", "CrabLotId", "FarmingAreaId", "CreatedAt", "UpdatedAt")
    SELECT
        md5(t."CrabLotId"::text || ':' || t."FarmingAreaId"::text)::uuid,
        t."CrabLotId",
        t."FarmingAreaId",
        CURRENT_TIMESTAMP,
        NULL
    FROM "TrustedLotAreas" t
    ON CONFLICT ("CrabLotId", "FarmingAreaId") DO NOTHING;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151938_BackfillHistoricalCrabLotAreas') THEN
    INSERT INTO "be"."CrabLotAreaReviewItems"
        ("Id", "CrabLotId", "Reason", "ResolvedAt",
         "ResolutionNotes", "CreatedAt", "UpdatedAt")
    SELECT
        md5('crab-lot-area-review:' || l."Id"::text)::uuid,
        l."Id",
        'Không tìm thấy khu từ hộp hiện tại hoặc lịch sử nghiệp vụ của cua.',
        NULL,
        NULL,
        CURRENT_TIMESTAMP,
        NULL
    FROM "be"."CrabLots" l
    WHERE NOT EXISTS
    (
        SELECT 1
        FROM "be"."CrabLotAreas" link
        WHERE link."CrabLotId" = l."Id"
    )
    ON CONFLICT ("CrabLotId") DO NOTHING;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111151938_BackfillHistoricalCrabLotAreas') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111151938_BackfillHistoricalCrabLotAreas', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    ALTER TABLE be."HarvestVouchers" ADD "AdjustmentReason" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    ALTER TABLE be."HarvestVouchers" ADD "AdjustmentRequestedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    ALTER TABLE be."HarvestVouchers" ADD "AdjustmentRequestedByUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ApprovalVersion" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ApprovedQuantity" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ConcurrencyVersion" bigint NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ExecutionShortfallCount" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ExecutionShortfallReason" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    CREATE TABLE be."HarvestApprovedLines" (
        "Id" uuid NOT NULL,
        "HarvestVoucherId" uuid NOT NULL,
        "ApprovalVersion" integer NOT NULL,
        "SourceHarvestLineId" uuid,
        "CrabId" uuid,
        "BoxId" uuid,
        "FarmingAreaId" uuid NOT NULL,
        "ApprovedByUserId" uuid NOT NULL,
        "ApprovedAt" timestamp with time zone NOT NULL,
        "CrabCode" text,
        "BoxCode" text,
        "LotCode" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_HarvestApprovedLines" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_HarvestApprovedLines_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id"),
        CONSTRAINT "FK_HarvestApprovedLines_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id"),
        CONSTRAINT "FK_HarvestApprovedLines_HarvestVouchers_HarvestVoucherId" FOREIGN KEY ("HarvestVoucherId") REFERENCES be."HarvestVouchers" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    CREATE INDEX "IX_HarvestApprovedLines_BoxId" ON be."HarvestApprovedLines" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    CREATE INDEX "IX_HarvestApprovedLines_CrabId" ON be."HarvestApprovedLines" ("CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    CREATE INDEX "IX_HarvestApprovedLines_HarvestVoucherId_ApprovalVersion" ON be."HarvestApprovedLines" ("HarvestVoucherId", "ApprovalVersion");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    CREATE UNIQUE INDEX "IX_HarvestApprovedLines_HarvestVoucherId_ApprovalVersion_CrabId" ON be."HarvestApprovedLines" ("HarvestVoucherId", "ApprovalVersion", "CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    INSERT INTO "be"."HarvestApprovedLines"
        ("Id", "HarvestVoucherId", "ApprovalVersion", "SourceHarvestLineId",
         "CrabId", "BoxId", "FarmingAreaId", "ApprovedByUserId",
         "ApprovedAt", "CrabCode", "BoxCode", "LotCode",
         "CreatedAt", "UpdatedAt")
    SELECT
        md5('harvest-approved:' || line."Id"::text)::uuid,
        voucher."Id",
        1,
        line."Id",
        line."CrabId",
        line."BoxId",
        voucher."FarmingAreaId",
        COALESCE(voucher."ApprovedByUserId", voucher."CreatedBy"),
        COALESCE(voucher."ApprovedAt", voucher."UpdatedAt", voucher."CreatedAt"),
        line."CrabCode",
        line."BoxCode",
        line."LotCode",
        CURRENT_TIMESTAMP,
        NULL
    FROM "be"."HarvestVouchers" voucher
    INNER JOIN "be"."HarvestLines" line
        ON line."HarvestVoucherId" = voucher."Id"
    WHERE voucher."Status" IN ('Approved', 'InProgress', 'Completed')
      AND voucher."FarmingAreaId" IS NOT NULL
    ON CONFLICT
        ("HarvestVoucherId", "ApprovalVersion", "CrabId")
        DO NOTHING;

    UPDATE "be"."HarvestVouchers" voucher
    SET "ApprovalVersion" = 1,
        "ApprovedQuantity" =
        (
            SELECT COUNT(*)::integer
            FROM "be"."HarvestApprovedLines" approved
            WHERE approved."HarvestVoucherId" = voucher."Id"
              AND approved."ApprovalVersion" = 1
        )
    WHERE voucher."Status" IN ('Approved', 'InProgress', 'Completed')
      AND EXISTS
        (
            SELECT 1
            FROM "be"."HarvestApprovedLines" approved
            WHERE approved."HarvestVoucherId" = voucher."Id"
              AND approved."ApprovalVersion" = 1
        );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153003_ProtectApprovedHarvestScope') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111153003_ProtectApprovedHarvestScope', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153655_EnforceApprovedFrozenStorageExecution') THEN
    ALTER TABLE be."FrozenStorageTransactions" ADD "ApprovedQuantity" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153655_EnforceApprovedFrozenStorageExecution') THEN
    ALTER TABLE be."FrozenStorageTransactions" ADD "ApprovedWeightKg" numeric(12,3);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153655_EnforceApprovedFrozenStorageExecution') THEN
    ALTER TABLE be."FrozenStorageTransactions" ADD "ConcurrencyVersion" bigint NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153655_EnforceApprovedFrozenStorageExecution') THEN
    ALTER TABLE be."FrozenStorageTransactions" ADD "QuantityVariance" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153655_EnforceApprovedFrozenStorageExecution') THEN
    ALTER TABLE be."FrozenStorageTransactions" ADD "VarianceReason" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153655_EnforceApprovedFrozenStorageExecution') THEN
    ALTER TABLE be."FrozenStorageTransactions" ADD "WeightVarianceKg" numeric(12,3);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153655_EnforceApprovedFrozenStorageExecution') THEN
    ALTER TABLE be."FrozenLots" ADD "ConcurrencyVersion" bigint NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153655_EnforceApprovedFrozenStorageExecution') THEN
    UPDATE be."FrozenStorageTransactions"
    SET "ApprovedQuantity" = "RequestedQuantity",
        "ApprovedWeightKg" = "RequestedWeightKg"
    WHERE "Status" IN ('Approved', 'Completed');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111153655_EnforceApprovedFrozenStorageExecution') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111153655_EnforceApprovedFrozenStorageExecution', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111171458_EnableMultiAreaFarmManagers') THEN
    DROP INDEX be."IX_FarmManagerAssignments_ManagerUserId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111171458_EnableMultiAreaFarmManagers') THEN
    CREATE UNIQUE INDEX "IX_FarmManagerAssignments_ManagerUserId_FarmingAreaId" ON be."FarmManagerAssignments" ("ManagerUserId", "FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111171458_EnableMultiAreaFarmManagers') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111171458_EnableMultiAreaFarmManagers', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111173213_ReviewLegacyProductQrApprovals') THEN
    ALTER TABLE be."QrCodes" ADD "DecisionReason" character varying(500);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111173213_ReviewLegacyProductQrApprovals') THEN
    UPDATE be."QrCodes"
    SET "ApprovalStatus" = 'Pending'
    WHERE "EntityType" IN ('frozen_lot', 'harvest_voucher')
      AND "ApprovalStatus" = 'Approved'
      AND ("ApprovedByUserId" IS NULL OR "ApprovedAt" IS NULL);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111173213_ReviewLegacyProductQrApprovals') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111173213_ReviewLegacyProductQrApprovals', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111173703_AddFrozenInventoryOpeningBalances') THEN
    CREATE TABLE be."FrozenInventoryOpeningBalances" (
        "Id" uuid NOT NULL,
        "FrozenLotId" uuid NOT NULL,
        "FarmingAreaId" uuid,
        "OpeningQuantity" integer NOT NULL,
        "OpeningWeightKg" numeric(12,3) NOT NULL,
        "OpeningDate" timestamp with time zone NOT NULL,
        "Source" character varying(128) NOT NULL,
        "VerificationStatus" text NOT NULL,
        "VerifiedByUserId" uuid,
        "VerifiedAt" timestamp with time zone,
        "VerificationNote" character varying(500),
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_FrozenInventoryOpeningBalances" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FrozenInventoryOpeningBalances_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FrozenInventoryOpeningBalances_FrozenLots_FrozenLotId" FOREIGN KEY ("FrozenLotId") REFERENCES be."FrozenLots" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111173703_AddFrozenInventoryOpeningBalances') THEN
    CREATE INDEX "IX_FrozenInventoryOpeningBalances_FarmingAreaId_VerificationSt~" ON be."FrozenInventoryOpeningBalances" ("FarmingAreaId", "VerificationStatus");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111173703_AddFrozenInventoryOpeningBalances') THEN
    CREATE UNIQUE INDEX "IX_FrozenInventoryOpeningBalances_FrozenLotId" ON be."FrozenInventoryOpeningBalances" ("FrozenLotId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111173703_AddFrozenInventoryOpeningBalances') THEN
    LOCK TABLE be."FrozenLots" IN SHARE ROW EXCLUSIVE MODE;
    LOCK TABLE be."FrozenInventoryAdjustments" IN SHARE ROW EXCLUSIVE MODE;

    WITH movements AS (
        SELECT
            adjustment."FrozenLotId",
            COALESCE(SUM(adjustment."QuantityDelta"), 0)::integer AS quantity_delta,
            COALESCE(SUM(adjustment."WeightDeltaKg"), 0)::numeric(12,3) AS weight_delta
        FROM be."FrozenInventoryAdjustments" AS adjustment
        GROUP BY adjustment."FrozenLotId"
    ),
    reconstructed AS (
        SELECT
            lot."Id" AS frozen_lot_id,
            lot."FarmingAreaId" AS farming_area_id,
            lot."Quantity" - COALESCE(movements.quantity_delta, 0) AS opening_quantity,
            ROUND(
                lot."WeightKg" - COALESCE(movements.weight_delta, 0),
                3) AS opening_weight,
            lot."Quantity" AS current_quantity,
            lot."WeightKg" AS current_weight
        FROM be."FrozenLots" AS lot
        LEFT JOIN movements ON movements."FrozenLotId" = lot."Id"
    )
    INSERT INTO be."FrozenInventoryOpeningBalances" (
        "Id",
        "FrozenLotId",
        "FarmingAreaId",
        "OpeningQuantity",
        "OpeningWeightKg",
        "OpeningDate",
        "Source",
        "VerificationStatus",
        "VerifiedByUserId",
        "VerifiedAt",
        "VerificationNote",
        "CreatedAt",
        "UpdatedAt")
    SELECT
        md5(reconstructed.frozen_lot_id::text || ':frozen-opening-balance')::uuid,
        reconstructed.frozen_lot_id,
        reconstructed.farming_area_id,
        reconstructed.opening_quantity,
        reconstructed.opening_weight,
        TIMESTAMPTZ '2026-11-11 13:28:19+00',
        'LegacyFrozenLotReconciliation',
        CASE
            WHEN reconstructed.farming_area_id IS NULL
              OR reconstructed.opening_quantity < 0
              OR reconstructed.opening_weight < 0
              OR ((reconstructed.opening_quantity = 0)
                  <> (reconstructed.opening_weight = 0))
            THEN 'NeedsReview'
            ELSE 'PendingReview'
        END,
        NULL,
        NULL,
        CASE
            WHEN reconstructed.farming_area_id IS NULL
            THEN 'Missing FarmingAreaId'
            WHEN reconstructed.opening_quantity < 0
              OR reconstructed.opening_weight < 0
            THEN 'Reconstructed opening balance is negative'
            WHEN ((reconstructed.opening_quantity = 0)
                  <> (reconstructed.opening_weight = 0))
            THEN 'Opening quantity and weight have inconsistent zero values'
            ELSE NULL
        END,
        transaction_timestamp(),
        NULL
    FROM reconstructed
    ON CONFLICT ("FrozenLotId") DO NOTHING;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111173703_AddFrozenInventoryOpeningBalances') THEN
    CREATE OR REPLACE FUNCTION be.prevent_verified_frozen_opening_balance_change()
    RETURNS trigger
    LANGUAGE plpgsql
    AS $$
    BEGIN
        IF OLD."VerificationStatus" = 'Verified' THEN
            RAISE EXCEPTION
                'Verified frozen inventory opening balances are immutable';
        END IF;
        RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
    END;
    $$;

    CREATE TRIGGER "TR_FrozenOpeningBalance_Immutable"
    BEFORE UPDATE OR DELETE
    ON be."FrozenInventoryOpeningBalances"
    FOR EACH ROW
    EXECUTE FUNCTION be.prevent_verified_frozen_opening_balance_change();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111173703_AddFrozenInventoryOpeningBalances') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111173703_AddFrozenInventoryOpeningBalances', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111180047_AddUserTokenVersion') THEN
    ALTER TABLE be."AppUsers" ADD "TokenVersion" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111180047_AddUserTokenVersion') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111180047_AddUserTokenVersion', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "AwaitingEvent" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "CleaningConfirmedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "ExecutionMode" text NOT NULL DEFAULT 'simulation';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "ResultRecordedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."WaterAnalysisRuns" ADD "StepDeadlineAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."EdgeCommands" ADD "AttemptCount" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."EdgeCommands" ADD "ConcurrencyVersion" bigint NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."EdgeCommands" ADD "FailedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."EdgeCommands" ADD "LastAttemptAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."EdgeCommands" ADD "LeaseExpiresAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."EdgeCommands" ADD "LeaseHolder" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    ALTER TABLE be."EdgeCommands" ADD "RequestedByUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    CREATE UNIQUE INDEX "IX_EdgeCommands_DeviceCode_CorrelationId" ON be."EdgeCommands" ("DeviceCode", "CorrelationId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111190850_Phase2EdgeHardwareSafety') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111190850_Phase2EdgeHardwareSafety', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111191954_Phase3DataIntegrity') THEN
    ALTER TABLE be."SalesOrderLines" ADD "ReleasedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111191954_Phase3DataIntegrity') THEN
    ALTER TABLE be."CrabLots" ADD "ConcurrencyVersion" bigint NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111191954_Phase3DataIntegrity') THEN
    UPDATE be."SalesOrderLines" line
    SET "ReleasedAt" = COALESCE(line."UpdatedAt", line."CreatedAt", NOW())
    FROM be."SalesOrders" orders
    WHERE orders."Id" = line."SalesOrderId"
      AND orders."Status" = 'Cancelled'
      AND line."ReleasedAt" IS NULL;

    ALTER TABLE be."CrabLots"
      ADD CONSTRAINT "CK_CrabLots_Quantity_Positive"
      CHECK ("Quantity" > 0) NOT VALID;
    ALTER TABLE be."CrabLots"
      ADD CONSTRAINT "CK_CrabLots_DeadOnArrival_Range"
      CHECK ("DeadOnArrival" >= 0 AND "DeadOnArrival" <= "Quantity") NOT VALID;

    CREATE OR REPLACE FUNCTION be.enforce_crab_lot_registration()
    RETURNS trigger
    LANGUAGE plpgsql
    AS $$
    DECLARE
        lot_record be."CrabLots"%ROWTYPE;
        registered_count integer;
        adding integer;
    BEGIN
        SELECT * INTO lot_record
        FROM be."CrabLots"
        WHERE "Id" = NEW."CrabLotId"
        FOR UPDATE;
        IF NOT FOUND THEN
            RAISE EXCEPTION 'CrabLot not found';
        END IF;
        IF lot_record."ClosedAt" IS NOT NULL THEN
            RAISE EXCEPTION 'Crab lot is closed';
        END IF;
        IF lower(trim(lot_record."Status")) IN ('cancelled', 'canceled') THEN
            RAISE EXCEPTION 'Crab lot is cancelled';
        END IF;
        SELECT COUNT(*) INTO registered_count
        FROM be."Crabs"
        WHERE "CrabLotId" = NEW."CrabLotId"
          AND (TG_OP = 'INSERT' OR "Id" <> NEW."Id");
        adding := 1;
        IF registered_count + adding >
           lot_record."Quantity" - lot_record."DeadOnArrival" THEN
            RAISE EXCEPTION 'Crab lot capacity exceeded';
        END IF;
        RETURN NEW;
    END;
    $$;

    CREATE TRIGGER "TR_Crabs_EnforceLotRegistration"
    BEFORE INSERT OR UPDATE OF "CrabLotId" ON be."Crabs"
    FOR EACH ROW EXECUTE FUNCTION be.enforce_crab_lot_registration();

    CREATE OR REPLACE FUNCTION be.enforce_crab_lot_update()
    RETURNS trigger
    LANGUAGE plpgsql
    AS $$
    DECLARE registered_count integer;
    BEGIN
        SELECT COUNT(*) INTO registered_count
        FROM be."Crabs"
        WHERE "CrabLotId" = NEW."Id";
        IF NEW."Quantity" < registered_count + NEW."DeadOnArrival" THEN
            RAISE EXCEPTION
              'Quantity cannot be lower than registered crabs plus DeadOnArrival';
        END IF;
        IF NEW."ClosedAt" IS NOT NULL
           AND OLD."ClosedAt" IS NULL
           AND NEW."RegisteredCountAtClose" IS DISTINCT FROM registered_count THEN
            RAISE EXCEPTION
              'Close snapshot is stale; retry after concurrent registration';
        END IF;
        RETURN NEW;
    END;
    $$;

    CREATE TRIGGER "TR_CrabLots_EnforceQuantity"
    BEFORE UPDATE OF "Quantity", "DeadOnArrival", "ClosedAt" ON be."CrabLots"
    FOR EACH ROW EXECUTE FUNCTION be.enforce_crab_lot_update();

    CREATE OR REPLACE FUNCTION be.enforce_one_live_crab_per_box()
    RETURNS trigger
    LANGUAGE plpgsql
    AS $$
    BEGIN
        IF NEW."BoxId" IS NULL
           OR NEW."Status" NOT IN (0, 1, 3) THEN
            RETURN NEW;
        END IF;
        PERFORM 1 FROM be."Boxes"
        WHERE "Id" = NEW."BoxId"
        FOR UPDATE;
        IF EXISTS (
            SELECT 1 FROM be."Crabs"
            WHERE "BoxId" = NEW."BoxId"
              AND "Status" IN (0, 1, 3)
              AND "Id" <> NEW."Id"
        ) THEN
            RAISE EXCEPTION 'Box already contains a live crab';
        END IF;
        RETURN NEW;
    END;
    $$;

    CREATE TRIGGER "TR_Crabs_OneLivePerBox"
    BEFORE INSERT OR UPDATE OF "BoxId", "Status" ON be."Crabs"
    FOR EACH ROW EXECUTE FUNCTION be.enforce_one_live_crab_per_box();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111191954_Phase3DataIntegrity') THEN
    DO $migration$
    DECLARE
        existing_index oid := to_regclass('be."IX_SalesOrderLines_CrabId"');
        is_legacy boolean;
    BEGIN
        IF EXISTS (
            SELECT 1
            FROM be."SalesOrderLines"
            WHERE "CrabId" IS NOT NULL AND "ReleasedAt" IS NULL
            GROUP BY "CrabId"
            HAVING COUNT(*) > 1
        ) THEN
            RAISE EXCEPTION 'Phase3DataIntegrity: duplicate active sales lines require reconciliation before creating the unique CrabId index';
        END IF;

        IF existing_index IS NOT NULL THEN
            SELECT i.indrelid = 'be."SalesOrderLines"'::regclass
                   AND c.relkind = 'i'
                   AND am.amname = 'btree'
                   AND i.indisvalid AND i.indisready
                   AND NOT i.indisunique AND NOT i.indisprimary
                   AND NOT i.indisexclusion
                   AND i.indnatts = 1 AND i.indnkeyatts = 1
                   AND i.indexprs IS NULL AND i.indpred IS NULL
                   AND i.indkey[0] = a.attnum
                   AND NOT EXISTS (
                       SELECT 1 FROM pg_constraint k
                       WHERE k.conindid = existing_index
                   )
            INTO is_legacy
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indexrelid
            JOIN pg_am am ON am.oid = c.relam
            JOIN pg_attribute a ON a.attrelid = i.indrelid
                                AND a.attname = 'CrabId'
                                AND NOT a.attisdropped
            WHERE i.indexrelid = existing_index;

            IF NOT COALESCE(is_legacy, false) THEN
                RAISE EXCEPTION 'Phase3DataIntegrity: existing IX_SalesOrderLines_CrabId is not the expected legacy index; inspect its definition before migration';
            END IF;

            DROP INDEX be."IX_SalesOrderLines_CrabId";
        END IF;
    END
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111191954_Phase3DataIntegrity') THEN
    CREATE UNIQUE INDEX "IX_SalesOrderLines_CrabId" ON be."SalesOrderLines" ("CrabId") WHERE "CrabId" IS NOT NULL AND "ReleasedAt" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111191954_Phase3DataIntegrity') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111191954_Phase3DataIntegrity', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    DROP INDEX be."IX_WaterMeasurements_SensorId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    DROP INDEX be."IX_FrozenInventoryAdjustments_FrozenLotId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    CREATE INDEX "IX_WaterMeasurements_SensorId_MeasuredAt" ON be."WaterMeasurements" ("SensorId", "MeasuredAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    CREATE INDEX "IX_TrainingLabels_FeedingEventId" ON be."TrainingLabels" ("FeedingEventId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    CREATE INDEX "IX_TrainingLabels_ObservationEventId" ON be."TrainingLabels" ("ObservationEventId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    ALTER TABLE "be"."TrainingLabels"
    ADD CONSTRAINT "CK_TrainingLabels_ExactlyOneSource"
    CHECK (("FeedingEventId" IS NULL) <> ("ObservationEventId" IS NULL))
    NOT VALID;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    CREATE INDEX "IX_ObservationEvents_BoxId" ON be."ObservationEvents" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    CREATE INDEX "IX_ObservationEvents_CrabId_ObservedAt" ON be."ObservationEvents" ("CrabId", "ObservedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    CREATE INDEX "IX_ObservationEvents_FeedingEventId" ON be."ObservationEvents" ("FeedingEventId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    CREATE INDEX "IX_FrozenInventoryAdjustments_FrozenLotId_CreatedAt" ON be."FrozenInventoryAdjustments" ("FrozenLotId", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    CREATE INDEX "IX_FeedingEvents_BoxId" ON be."FeedingEvents" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    CREATE INDEX "IX_FeedingEvents_CrabId_FedAt" ON be."FeedingEvents" ("CrabId", "FedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    ALTER TABLE "be"."FeedingEvents"
    ADD CONSTRAINT "FK_FeedingEvents_Boxes_BoxId"
    FOREIGN KEY ("BoxId") REFERENCES "be"."Boxes" ("Id")
    ON DELETE RESTRICT NOT VALID;
    ALTER TABLE "be"."FeedingEvents"
    ADD CONSTRAINT "FK_FeedingEvents_Crabs_CrabId"
    FOREIGN KEY ("CrabId") REFERENCES "be"."Crabs" ("Id")
    ON DELETE RESTRICT NOT VALID;
    ALTER TABLE "be"."ObservationEvents"
    ADD CONSTRAINT "FK_ObservationEvents_Boxes_BoxId"
    FOREIGN KEY ("BoxId") REFERENCES "be"."Boxes" ("Id")
    ON DELETE RESTRICT NOT VALID;
    ALTER TABLE "be"."ObservationEvents"
    ADD CONSTRAINT "FK_ObservationEvents_Crabs_CrabId"
    FOREIGN KEY ("CrabId") REFERENCES "be"."Crabs" ("Id")
    ON DELETE RESTRICT NOT VALID;
    ALTER TABLE "be"."ObservationEvents"
    ADD CONSTRAINT "FK_ObservationEvents_FeedingEvents_FeedingEventId"
    FOREIGN KEY ("FeedingEventId") REFERENCES "be"."FeedingEvents" ("Id")
    ON DELETE RESTRICT NOT VALID;
    ALTER TABLE "be"."TrainingLabels"
    ADD CONSTRAINT "FK_TrainingLabels_FeedingEvents_FeedingEventId"
    FOREIGN KEY ("FeedingEventId") REFERENCES "be"."FeedingEvents" ("Id")
    ON DELETE RESTRICT NOT VALID;
    ALTER TABLE "be"."TrainingLabels"
    ADD CONSTRAINT "FK_TrainingLabels_ObservationEvents_ObservationEventId"
    FOREIGN KEY ("ObservationEventId") REFERENCES "be"."ObservationEvents" ("Id")
    ON DELETE RESTRICT NOT VALID;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261111193922_Phase4ReportingBusinessCorrectness') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261111193922_Phase4ReportingBusinessCorrectness', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112012203_AddEdgeCommandRequestSource') THEN
    ALTER TABLE be."EdgeCommands" ADD "RequestSource" text NOT NULL DEFAULT 'legacy';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112012203_AddEdgeCommandRequestSource') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112012203_AddEdgeCommandRequestSource', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112025840_ScopeSyncIdempotencyByActor') THEN
    DROP INDEX be."IX_SyncInboxItems_IdempotencyKey";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112025840_ScopeSyncIdempotencyByActor') THEN
    ALTER TABLE be."SyncInboxItems" ADD "ActorUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112025840_ScopeSyncIdempotencyByActor') THEN
    ALTER TABLE be."SyncInboxItems" ADD "RequestHash" character varying(64) NOT NULL DEFAULT '';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112025840_ScopeSyncIdempotencyByActor') THEN
    CREATE UNIQUE INDEX "IX_SyncInboxItems_ActorUserId_IdempotencyKey" ON be."SyncInboxItems" ("ActorUserId", "IdempotencyKey") WHERE "ActorUserId" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112025840_ScopeSyncIdempotencyByActor') THEN
    CREATE UNIQUE INDEX "IX_SyncInboxItems_IdempotencyKey" ON be."SyncInboxItems" ("IdempotencyKey") WHERE "ActorUserId" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112025840_ScopeSyncIdempotencyByActor') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112025840_ScopeSyncIdempotencyByActor', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041236_HashRefreshTokensAndConcurrency') THEN
    ALTER TABLE be."AppUsers" ADD "RefreshTokenHash" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041236_HashRefreshTokensAndConcurrency') THEN
    ALTER TABLE be."AppUsers" ADD "RefreshTokenVersion" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041236_HashRefreshTokensAndConcurrency') THEN
    CREATE UNIQUE INDEX "IX_AppUsers_RefreshTokenHash" ON be."AppUsers" ("RefreshTokenHash") WHERE "RefreshTokenHash" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041236_HashRefreshTokensAndConcurrency') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112041236_HashRefreshTokensAndConcurrency', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041324_PreventConcurrentWaterAnalysisRuns') THEN
    DO $$
    BEGIN
        IF EXISTS (
            SELECT 1
            FROM be."WaterAnalysisRuns"
            WHERE "Status" IN ('running', 'stopping')
            GROUP BY "FarmingAreaId"
            HAVING COUNT(*) > 1
        ) THEN
            RAISE EXCEPTION
                'Duplicate active WaterAnalysisRuns require reviewed recovery before migration';
        END IF;
    END $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041324_PreventConcurrentWaterAnalysisRuns') THEN
    CREATE UNIQUE INDEX "IX_WaterAnalysisRuns_FarmingAreaId" ON be."WaterAnalysisRuns" ("FarmingAreaId") WHERE "Status" IN ('running', 'stopping');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041324_PreventConcurrentWaterAnalysisRuns') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112041324_PreventConcurrentWaterAnalysisRuns', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041612_HardenEdgeCommandDelivery') THEN
    ALTER TABLE be."EdgeCommands" ADD "DeliveryAttemptId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041612_HardenEdgeCommandDelivery') THEN
    ALTER TABLE be."EdgeCommands" ADD "ExpiresAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041612_HardenEdgeCommandDelivery') THEN
    UPDATE be."EdgeCommands"
    SET "ExpiresAt" = COALESCE("CreatedAt", now()) + interval '5 minutes'
    WHERE "ExpiresAt" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041612_HardenEdgeCommandDelivery') THEN
    ALTER TABLE be."EdgeCommands" ALTER COLUMN "ExpiresAt" SET NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112041612_HardenEdgeCommandDelivery') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112041612_HardenEdgeCommandDelivery', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112050000_TrackRasRelayObservation') THEN
    ALTER TABLE be."RasComponents" ADD "LastReportedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112050000_TrackRasRelayObservation') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112050000_TrackRasRelayObservation', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112081944_AddAlertIncidentIdentity') THEN
    ALTER TABLE be."Alerts" ADD "FarmingAreaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112081944_AddAlertIncidentIdentity') THEN
    ALTER TABLE be."Alerts" ADD "IncidentType" character varying(64);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112081944_AddAlertIncidentIdentity') THEN
    ALTER TABLE be."Alerts" ADD "SourceId" character varying(128);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112081944_AddAlertIncidentIdentity') THEN
    ALTER TABLE be."Alerts" ADD "SourceType" character varying(64);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112081944_AddAlertIncidentIdentity') THEN
    CREATE INDEX "IX_Alerts_FarmingAreaId" ON be."Alerts" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112081944_AddAlertIncidentIdentity') THEN
    CREATE UNIQUE INDEX "IX_Alerts_FarmingAreaId_SourceType_SourceId_IncidentType" ON be."Alerts" ("FarmingAreaId", "SourceType", "SourceId", "IncidentType") WHERE "SourceType" IS NOT NULL AND "SourceId" IS NOT NULL AND "IncidentType" IS NOT NULL AND "Status" IN ('Active', 'Acknowledged', 'InProgress');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112081944_AddAlertIncidentIdentity') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112081944_AddAlertIncidentIdentity', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    DO $$
    BEGIN
        IF EXISTS (
            SELECT 1 FROM be."FarmStaffAssignments" s
            LEFT JOIN be."FarmManagerAssignments" m
              ON m."ManagerUserId" = s."ManagerUserId"
             AND m."FarmingAreaId" = s."FarmingAreaId"
            WHERE m."Id" IS NULL
        ) THEN
            RAISE EXCEPTION 'Legacy staff assignments lack matching manager-area assignment; review before migration.';
        END IF;
    END $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    DROP INDEX be."IX_FarmManagerAssignments_ManagerUserId_FarmingAreaId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    ALTER TABLE be."FarmManagerAssignments" ADD CONSTRAINT "AK_FarmManagerAssignments_ManagerUserId_FarmingAreaId" UNIQUE ("ManagerUserId", "FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    CREATE INDEX "IX_FarmStaffAssignments_ManagerUserId_FarmingAreaId" ON be."FarmStaffAssignments" ("ManagerUserId", "FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    ALTER TABLE be."FarmStaffAssignments" ADD CONSTRAINT "FK_StaffAssignment_ManagerArea" FOREIGN KEY ("ManagerUserId", "FarmingAreaId") REFERENCES be."FarmManagerAssignments" ("ManagerUserId", "FarmingAreaId") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    ALTER TABLE be."NotificationRules" ADD "FarmingAreaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    DROP INDEX be."IX_NotificationRules_TypeCode";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    CREATE UNIQUE INDEX "IX_NotificationRules_TypeCode" ON be."NotificationRules" ("TypeCode") WHERE "FarmingAreaId" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    CREATE UNIQUE INDEX "IX_NotificationRules_FarmingAreaId_TypeCode" ON be."NotificationRules" ("FarmingAreaId", "TypeCode") WHERE "FarmingAreaId" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    ALTER TABLE be."NotificationRules" ADD CONSTRAINT "FK_NotificationRules_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    ALTER TABLE be."EdgeCommands" ADD "CommandSequence" bigint NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    ALTER TABLE be."EdgeCommands" ADD "SupersededAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    ALTER TABLE be."EdgeCommands" ADD "SupersededByCommandId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    CREATE SEQUENCE be.edge_command_sequence AS bigint;
    WITH ordered AS (
        SELECT "Id", row_number() OVER (ORDER BY "CreatedAt", "Id") AS seq
        FROM be."EdgeCommands"
    )
    UPDATE be."EdgeCommands" c SET "CommandSequence" = ordered.seq
    FROM ordered WHERE c."Id" = ordered."Id";
    SELECT setval('be.edge_command_sequence',
        COALESCE((SELECT max("CommandSequence") FROM be."EdgeCommands"), 0) + 1, false);

    -- Legacy in-flight commands have no firmware ordering guarantee.
    -- Preserve the audit record but never replay them after protocol cutover.
    UPDATE be."EdgeCommands"
    SET "Status" = 'superseded', "SupersededAt" = now(),
        "ResultMessage" = 'Protocol 2 cutover: reissue desired state after firmware upgrade.',
        "LeaseExpiresAt" = NULL, "DeliveryAttemptId" = NULL,
        "ConcurrencyVersion" = "ConcurrencyVersion" + 1
    WHERE "Status" IN ('pending', 'delivered');

    CREATE FUNCTION be.assign_edge_command_sequence() RETURNS trigger LANGUAGE plpgsql AS $$
    BEGIN
        -- Serialize command inserts for the same device. Sequence allocation
        -- and invalidation of prior leases commit with the new command.
        PERFORM pg_advisory_xact_lock(hashtextextended(NEW."DeviceCode", 0));
        NEW."CommandSequence" := nextval('be.edge_command_sequence');
        UPDATE be."EdgeCommands" c
        SET "Status" = 'superseded', "SupersededAt" = now(),
            "SupersededByCommandId" = NEW."Id",
            "ResultMessage" = 'Superseded by a newer command.',
            "LeaseExpiresAt" = NULL, "DeliveryAttemptId" = NULL,
            "ConcurrencyVersion" = c."ConcurrencyVersion" + 1
        WHERE c."DeviceCode" = NEW."DeviceCode"
          AND c."Status" IN ('pending', 'delivered')
          AND (NEW."Command" = 'alloff'
               OR (c."Command" <> 'alloff' AND c."Channel" = NEW."Channel"));
        RETURN NEW;
    END $$;
    CREATE TRIGGER trg_edge_command_sequence
        BEFORE INSERT ON be."EdgeCommands"
        FOR EACH ROW EXECUTE FUNCTION be.assign_edge_command_sequence();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    CREATE UNIQUE INDEX "IX_EdgeCommands_CommandSequence" ON be."EdgeCommands" ("CommandSequence");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112090500_EnforceAreaAndEdgeOrdering') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112090500_EnforceAreaAndEdgeOrdering', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112110000_ScopeCustomersToArea') THEN
    ALTER TABLE be."Customers" ADD "FarmingAreaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112110000_ScopeCustomersToArea') THEN
    UPDATE be."Customers" c SET "FarmingAreaId" = ownership.area_id
    FROM (
        SELECT o."CustomerId", (array_agg(DISTINCT o."FarmingAreaId"))[1] AS area_id
        FROM be."SalesOrders" o
        LEFT JOIN be."FarmingAreas" a ON a."Id" = o."FarmingAreaId"
        GROUP BY o."CustomerId"
        HAVING count(DISTINCT o."FarmingAreaId") = 1
            AND count(*) = count(a."Id")
    ) ownership
    WHERE c."Id" = ownership."CustomerId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112110000_ScopeCustomersToArea') THEN
    CREATE INDEX "IX_Customers_FarmingAreaId" ON be."Customers" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112110000_ScopeCustomersToArea') THEN
    ALTER TABLE be."Customers" ADD CONSTRAINT "FK_Customers_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112110000_ScopeCustomersToArea') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112110000_ScopeCustomersToArea', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112120000_TrackFrozenItemsAndSensorReplay') THEN
    ALTER TABLE be."FrozenCrabItems" ADD "StockState" character varying(16) NOT NULL DEFAULT 'Unverified';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112120000_TrackFrozenItemsAndSensorReplay') THEN
    ALTER TABLE be."FrozenCrabItems" ADD "DispatchedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112120000_TrackFrozenItemsAndSensorReplay') THEN
    ALTER TABLE be."FrozenCrabItems" ADD "OutboundTransactionId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112120000_TrackFrozenItemsAndSensorReplay') THEN
    CREATE INDEX "IX_FrozenCrabItems_OutboundTransactionId" ON be."FrozenCrabItems" ("OutboundTransactionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112120000_TrackFrozenItemsAndSensorReplay') THEN
    ALTER TABLE be."FrozenCrabItems" ADD CONSTRAINT "FK_FrozenCrabItems_OutboundTransaction" FOREIGN KEY ("OutboundTransactionId") REFERENCES be."FrozenStorageTransactions" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112120000_TrackFrozenItemsAndSensorReplay') THEN
    UPDATE be."FrozenCrabItems" item SET "StockState" = 'Available'
    FROM be."FrozenLots" lot
    WHERE item."FrozenLotId" = lot."Id"
      AND lot."Quantity" > 0
      AND lot."FarmingAreaId" IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM be."FrozenInventoryAdjustments" a
        WHERE a."FrozenLotId" = lot."Id" AND a."QuantityDelta" < 0)
      AND (SELECT count(*) FROM be."FrozenCrabItems" i WHERE i."FrozenLotId" = lot."Id") = lot."Quantity"
      AND (SELECT round(sum(i."WeightGram") / 1000, 3) FROM be."FrozenCrabItems" i WHERE i."FrozenLotId" = lot."Id") = lot."WeightKg";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112120000_TrackFrozenItemsAndSensorReplay') THEN
    ALTER TABLE be."WaterMeasurements" ADD "EdgeEventKey" character varying(64);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112120000_TrackFrozenItemsAndSensorReplay') THEN
    CREATE UNIQUE INDEX "IX_WaterMeasurements_SensorId_EdgeEventKey" ON be."WaterMeasurements" ("SensorId", "EdgeEventKey") WHERE "EdgeEventKey" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112120000_TrackFrozenItemsAndSensorReplay') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112120000_TrackFrozenItemsAndSensorReplay', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112130000_ScopeFarmSettingsToArea') THEN
    ALTER TABLE be."FarmSettings" ADD "FarmingAreaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112130000_ScopeFarmSettingsToArea') THEN
    CREATE UNIQUE INDEX "IX_FarmSettings_FarmingAreaId_Key" ON be."FarmSettings" ("FarmingAreaId", "Key") WHERE "FarmingAreaId" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112130000_ScopeFarmSettingsToArea') THEN
    ALTER TABLE be."FarmSettings" ADD CONSTRAINT "FK_FarmSettings_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112130000_ScopeFarmSettingsToArea') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112130000_ScopeFarmSettingsToArea', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112140000_TrackScheduledBackupRuns') THEN
    ALTER TABLE be."BackupScheduleSettings" ADD "LastAttemptSlotUtc" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112140000_TrackScheduledBackupRuns') THEN
    ALTER TABLE be."BackupScheduleSettings" ADD "LastCompletedAtUtc" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112140000_TrackScheduledBackupRuns') THEN
    ALTER TABLE be."BackupScheduleSettings" ADD "LastResult" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112140000_TrackScheduledBackupRuns') THEN
    ALTER TABLE be."BackupScheduleSettings" ADD "LastBackupFile" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112140000_TrackScheduledBackupRuns') THEN
    UPDATE be."BackupScheduleSettings" SET "Enabled" = false WHERE "Enabled" = true;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112140000_TrackScheduledBackupRuns') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112140000_TrackScheduledBackupRuns', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112150000_IsolateActivePushTokens') THEN
    UPDATE be."UserPushTokens" t SET "IsActive" = false
    WHERE t."IsActive" = true AND t."Token" IN (
        SELECT "Token" FROM be."UserPushTokens" WHERE "IsActive" = true
        GROUP BY "Token" HAVING count(*) > 1);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112150000_IsolateActivePushTokens') THEN
    CREATE UNIQUE INDEX "IX_UserPushTokens_Token" ON be."UserPushTokens" ("Token") WHERE "IsActive" = true;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112150000_IsolateActivePushTokens') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112150000_IsolateActivePushTokens', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112160000_ProtectFarmStateConcurrency') THEN
    ALTER TABLE be."Boxes" ADD "ConcurrencyVersion" bigint NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112160000_ProtectFarmStateConcurrency') THEN
    ALTER TABLE be."Crabs" ADD "ConcurrencyVersion" bigint NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112160000_ProtectFarmStateConcurrency') THEN
    CREATE FUNCTION be.bump_farm_state_version() RETURNS trigger LANGUAGE plpgsql AS $$
    BEGIN
        NEW."ConcurrencyVersion" := OLD."ConcurrencyVersion" + 1;
        RETURN NEW;
    END;
    $$;
    CREATE TRIGGER trg_boxes_state_version BEFORE UPDATE ON be."Boxes"
        FOR EACH ROW EXECUTE FUNCTION be.bump_farm_state_version();
    CREATE TRIGGER trg_crabs_state_version BEFORE UPDATE ON be."Crabs"
        FOR EACH ROW EXECUTE FUNCTION be.bump_farm_state_version();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261112160000_ProtectFarmStateConcurrency') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261112160000_ProtectFarmStateConcurrency', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    ALTER TABLE be."Devices" ADD "CapabilityVersion" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    ALTER TABLE be."Devices" ADD "CapabilityHash" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    ALTER TABLE be."Devices" ADD "HardwareModel" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    CREATE TABLE be."ControllerPorts" (
        "Id" uuid NOT NULL,
        "DeviceId" uuid NOT NULL,
        "PortCode" character varying(64) NOT NULL,
        "PortType" character varying(32) NOT NULL,
        "Channel" integer,
        "Gpio" integer NOT NULL,
        "SecondaryGpio" integer,
        "ActiveLevel" character varying(8),
        "SensorCode" character varying(128),
        "ConfigVersion" integer NOT NULL,
        "IsPresent" boolean NOT NULL,
        "ReportedOn" boolean,
        "CommissioningStatus" character varying(16) NOT NULL,
        "LastReportedAt" timestamp with time zone NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_ControllerPorts" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_ControllerPorts_Devices_DeviceId" FOREIGN KEY ("DeviceId") REFERENCES be."Devices" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    CREATE UNIQUE INDEX "IX_ControllerPorts_DeviceId_PortCode" ON be."ControllerPorts" ("DeviceId", "PortCode");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    ALTER TABLE be."RasComponents" ADD "ControllerPortId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    CREATE UNIQUE INDEX "IX_RasComponents_ControllerPortId" ON be."RasComponents" ("ControllerPortId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    ALTER TABLE be."RasComponents" ADD CONSTRAINT "FK_RasComponents_ControllerPorts_ControllerPortId" FOREIGN KEY ("ControllerPortId") REFERENCES be."ControllerPorts" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    ALTER TABLE be."Sensors" ADD "ControllerPortId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    CREATE UNIQUE INDEX "IX_Sensors_ControllerPortId" ON be."Sensors" ("ControllerPortId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    ALTER TABLE be."Sensors" ADD CONSTRAINT "FK_Sensors_ControllerPorts_ControllerPortId" FOREIGN KEY ("ControllerPortId") REFERENCES be."ControllerPorts" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113120000_DiscoverControllerPorts') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261113120000_DiscoverControllerPorts', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113123000_RepairAlertIncidentIdText') THEN
    DO $incident_id$
    BEGIN
        IF EXISTS (
            SELECT 1 FROM information_schema.columns
            WHERE table_schema = 'be' AND table_name = 'Alerts'
              AND column_name = 'IncidentId' AND data_type = 'character varying'
        ) THEN
            ALTER TABLE be."Alerts" ALTER COLUMN "IncidentId" TYPE text;
        END IF;
    END
    $incident_id$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113123000_RepairAlertIncidentIdText') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261113123000_RepairAlertIncidentIdText', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113143100_EdgeCommandInventoryRevision') THEN
    ALTER TABLE be."EdgeCommands" ADD "InventoryRevision" bigint;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113143100_EdgeCommandInventoryRevision') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261113143100_EdgeCommandInventoryRevision', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113190000_SensorManagement') THEN
    ALTER TABLE be."Sensors" ADD COLUMN "Name" text, ADD COLUMN "InstallationLocation" text,
        ADD COLUMN "FarmingAreaId" uuid CONSTRAINT "FK_Sensors_FarmingAreas_FarmingAreaId" REFERENCES be."FarmingAreas"("Id") ON DELETE RESTRICT,
        ADD COLUMN "SamplingIntervalSeconds" integer, ADD COLUMN "DisconnectTimeoutSeconds" integer,
        ADD COLUMN "SourceType" text, ADD COLUMN "BusPortId" uuid CONSTRAINT "FK_Sensors_ControllerPorts_BusPortId" REFERENCES be."ControllerPorts"("Id") ON DELETE RESTRICT,
        ADD COLUMN "BusAddress" text, ADD COLUMN "BusRegister" text,
        ADD COLUMN "ConfigurationVersion" integer NOT NULL DEFAULT 0,
        ADD COLUMN "AppliedConfigurationVersion" integer, ADD COLUMN "LastConfigurationAppliedAt" timestamptz;
    CREATE INDEX "IX_Sensors_FarmingAreaId" ON be."Sensors" ("FarmingAreaId");
    CREATE UNIQUE INDEX "IX_Sensors_BusPortId_BusAddress_BusRegister" ON be."Sensors" ("BusPortId","BusAddress","BusRegister");
    ALTER TABLE be."WaterMeasurements" ADD COLUMN "ReceivedAt" timestamptz, ADD COLUMN "DataQuality" text;
    CREATE TABLE be."SensorCalibrations" (
        "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz,
        "SensorId" uuid NOT NULL CONSTRAINT "FK_SensorCalibrations_Sensors_SensorId" REFERENCES be."Sensors"("Id") ON DELETE RESTRICT,
        "ActorId" uuid NOT NULL, "PerformedAt" timestamptz NOT NULL,
        "ReferenceValue" numeric NOT NULL, "ObservedValue" numeric NOT NULL,
        "Unit" text NOT NULL, "Method" text NOT NULL, "Result" text NOT NULL, "Note" text
    );
    CREATE INDEX "IX_SensorCalibrations_SensorId_PerformedAt" ON be."SensorCalibrations" ("SensorId","PerformedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113190000_SensorManagement') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261113190000_SensorManagement', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113191000_SensorDiagnosticRuns') THEN
    CREATE TABLE be."SensorDiagnosticRuns" (
        "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz,
        "SensorId" uuid NOT NULL CONSTRAINT "FK_SensorDiagnosticRuns_Sensors_SensorId" REFERENCES be."Sensors"("Id") ON DELETE RESTRICT,
        "DeviceId" uuid NOT NULL, "RequestedBy" uuid NOT NULL, "ConfigurationVersion" integer NOT NULL,
        "Status" text NOT NULL, "ExpiresAt" timestamptz NOT NULL, "CompletedAt" timestamptz, "MeasuredAt" timestamptz,
        "Value" numeric, "Unit" text, "ResultMessage" text
    );
    CREATE UNIQUE INDEX "IX_SensorDiagnosticRuns_SensorId" ON be."SensorDiagnosticRuns" ("SensorId") WHERE "Status" = 'Pending';
    CREATE INDEX "IX_SensorDiagnosticRuns_SensorId_CreatedAt" ON be."SensorDiagnosticRuns" ("SensorId","CreatedAt");
    CREATE INDEX "IX_SensorDiagnosticRuns_DeviceId_Status_ExpiresAt" ON be."SensorDiagnosticRuns" ("DeviceId","Status","ExpiresAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113191000_SensorDiagnosticRuns') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261113191000_SensorDiagnosticRuns', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113192000_SensorCodeUniqueness') THEN
    DO $$ BEGIN
        IF EXISTS (SELECT 1 FROM be."Sensors" GROUP BY "SensorCode" HAVING count(*) > 1) THEN
            RAISE EXCEPTION 'Duplicate SensorCode values exist; reconcile sensor ownership before applying uniqueness migration.';
        END IF;
    END $$;
    CREATE UNIQUE INDEX "IX_Sensors_SensorCode" ON be."Sensors" ("SensorCode");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261113192000_SensorCodeUniqueness') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261113192000_SensorCodeUniqueness', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114113000_ControllerHistory') THEN
    CREATE TABLE be."ControllerEvents" (
        "Id" uuid NOT NULL,
        "DeviceId" uuid NOT NULL,
        "EventKey" character varying(64) NOT NULL,
        "Kind" character varying(24) NOT NULL,
        "InventoryRevision" integer NOT NULL,
        "Summary" character varying(300) NOT NULL,
        "DetailsJson" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_ControllerEvents" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_ControllerEvents_Devices_DeviceId" FOREIGN KEY ("DeviceId") REFERENCES be."Devices" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114113000_ControllerHistory') THEN
    CREATE UNIQUE INDEX "IX_ControllerEvents_DeviceId_EventKey" ON be."ControllerEvents" ("DeviceId", "EventKey");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114113000_ControllerHistory') THEN
    CREATE INDEX "IX_ControllerEvents_DeviceId_Kind_CreatedAt" ON be."ControllerEvents" ("DeviceId", "Kind", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114113000_ControllerHistory') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261114113000_ControllerHistory', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114193000_CameraSchedules') THEN
    CREATE TABLE be."CameraSchedules" ("Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
    "Name" text NOT NULL,
    "Mode" text NOT NULL,
    "Enabled" boolean NOT NULL,
    "Timezone" text NOT NULL,
    "RetentionDays" integer NOT NULL,
    "VideoQuality" text NULL,
    "Fps" integer NULL,
    "MaxStorageGb" integer NULL,
    "Version" integer NOT NULL,
    "Deleted" boolean NOT NULL);

    CREATE TABLE be."CameraScheduleAssignments" ("Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
    "ScheduleId" uuid NOT NULL,
    "DeviceId" uuid NOT NULL,
    FOREIGN KEY ("ScheduleId") REFERENCES be."CameraSchedules" ("Id") ON DELETE CASCADE,
    FOREIGN KEY ("DeviceId") REFERENCES be."Devices" ("Id") ON DELETE RESTRICT);
    CREATE UNIQUE INDEX "IX_CameraScheduleAssignments_DeviceId" ON be."CameraScheduleAssignments" ("DeviceId");
    CREATE INDEX "IX_CameraScheduleAssignments_ScheduleId" ON be."CameraScheduleAssignments" ("ScheduleId");
    CREATE TABLE be."CameraScheduleSlots" ("Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
    "ScheduleId" uuid NOT NULL,
    "Day" integer NOT NULL,
    "StartMinute" integer NOT NULL,
    "EndMinute" integer NOT NULL,
    FOREIGN KEY ("ScheduleId") REFERENCES be."CameraSchedules" ("Id") ON DELETE CASCADE);
    CREATE INDEX "IX_CameraScheduleSlots_ScheduleId" ON be."CameraScheduleSlots" ("ScheduleId");
    CREATE TABLE be."CameraRecordingExecutions" ("Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
    "ScheduleId" uuid NOT NULL,
    "DeviceId" uuid NOT NULL,
    "ScheduleVersion" integer NOT NULL,
    "Status" text NOT NULL,
    "StartedAt" timestamp with time zone NOT NULL,
    "LastHeartbeatAt" timestamp with time zone NOT NULL,
    "EndedAt" timestamp with time zone NULL,
    "Error" text NULL,
    "MediaAssetId" uuid NULL,
    FOREIGN KEY ("ScheduleId") REFERENCES be."CameraSchedules" ("Id") ON DELETE RESTRICT,
    FOREIGN KEY ("DeviceId") REFERENCES be."Devices" ("Id") ON DELETE RESTRICT,
    FOREIGN KEY ("MediaAssetId") REFERENCES be."MediaAssets" ("Id") ON DELETE SET NULL);
    CREATE INDEX "IX_CameraRecordingExecutions_ScheduleId" ON be."CameraRecordingExecutions" ("ScheduleId");
    CREATE INDEX "IX_CameraRecordingExecutions_DeviceId" ON be."CameraRecordingExecutions" ("DeviceId");
    CREATE INDEX "IX_CameraRecordingExecutions_MediaAssetId" ON be."CameraRecordingExecutions" ("MediaAssetId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114193000_CameraSchedules') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261114193000_CameraSchedules', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114194000_CameraScheduleIntegrity') THEN
    CREATE UNIQUE INDEX "IX_CameraRecordingExecutions_ActiveDevice" ON be."CameraRecordingExecutions" ("DeviceId") WHERE "Status" = 'Recording';
    ALTER TABLE be."CameraScheduleSlots" ADD CONSTRAINT "CK_CameraScheduleSlots_Range" CHECK ("Day" BETWEEN 1 AND 7 AND "StartMinute" >= 0 AND "EndMinute" <= 1440 AND "StartMinute" < "EndMinute");
    ALTER TABLE be."CameraSchedules" ADD CONSTRAINT "CK_CameraSchedules_Config" CHECK ("Mode" IN ('Continuous','Scheduled') AND "Version" >= 1 AND "RetentionDays" BETWEEN 1 AND 3650 AND ("Fps" IS NULL OR "Fps" BETWEEN 1 AND 120) AND ("MaxStorageGb" IS NULL OR "MaxStorageGb" >= 1));
    ALTER TABLE be."CameraRecordingExecutions" ADD CONSTRAINT "CK_CameraRecordingExecutions_Status" CHECK ("Status" IN ('Recording','Completed','Failed','Stopped') AND ("Status" = 'Recording') = ("EndedAt" IS NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114194000_CameraScheduleIntegrity') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261114194000_CameraScheduleIntegrity', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114200000_CameraRecordingPolicies') THEN
    ALTER TABLE be."CameraSchedules" ADD COLUMN "AutoDeleteExpired" boolean NOT NULL DEFAULT false;
    ALTER TABLE be."CameraRecordingExecutions" DROP CONSTRAINT "CK_CameraRecordingExecutions_Status";
    ALTER TABLE be."CameraRecordingExecutions" ADD CONSTRAINT "CK_CameraRecordingExecutions_Status" CHECK ("Status" IN ('Recording','Uploading','Completed','Failed','Stopped') AND ("Status" = 'Recording') = ("EndedAt" IS NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114200000_CameraRecordingPolicies') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261114200000_CameraRecordingPolicies', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114201000_CameraRecordingAgents') THEN
    CREATE TABLE be."CameraRecordingAgents" (
     "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
     "DeviceId" uuid NOT NULL REFERENCES be."Devices"("Id") ON DELETE RESTRICT,
     "KioskId" uuid NULL REFERENCES be."FarmKiosks"("Id") ON DELETE SET NULL,
     "Enabled" boolean NOT NULL, "Version" integer NOT NULL CHECK ("Version">0),
     "LastSeenAt" timestamptz NULL, "WorkerVersion" varchar(80) NULL,
     "PendingClips" integer NOT NULL CHECK ("PendingClips" BETWEEN 0 AND 1000));
    CREATE UNIQUE INDEX "IX_CameraRecordingAgents_DeviceId" ON be."CameraRecordingAgents"("DeviceId");
    CREATE INDEX "IX_CameraRecordingAgents_KioskId" ON be."CameraRecordingAgents"("KioskId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261114201000_CameraRecordingAgents') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261114201000_CameraRecordingAgents', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115103000_DeviceMonitoringHistory') THEN
    CREATE TABLE be."DeviceConnectionEvents" ("Id" uuid PRIMARY KEY,"CreatedAt" timestamptz NOT NULL,"UpdatedAt" timestamptz NULL,
    "SourceType" text NOT NULL,"SourceId" uuid NOT NULL,"FarmingAreaId" uuid NULL,"PreviousStatus" text NULL,"NewStatus" text NOT NULL,
    "ReasonCode" text NOT NULL,"OccurredAt" timestamptz NOT NULL,"LastSeenAt" timestamptz NULL);
    CREATE INDEX "IX_DeviceConnectionEvents_SourceType_SourceId_OccurredAt" ON be."DeviceConnectionEvents"("SourceType","SourceId","OccurredAt");
    CREATE INDEX "IX_DeviceConnectionEvents_OccurredAt" ON be."DeviceConnectionEvents"("OccurredAt");
    CREATE TABLE be."DeviceMonitoringStates" ("Id" uuid PRIMARY KEY,"CreatedAt" timestamptz NOT NULL,"UpdatedAt" timestamptz NULL,
    "SourceType" text NOT NULL,"SourceId" uuid NOT NULL,"FarmingAreaId" uuid NULL,"Status" text NOT NULL,"ObservedAt" timestamptz NOT NULL);
    CREATE UNIQUE INDEX "IX_DeviceMonitoringStates_SourceType_SourceId" ON be."DeviceMonitoringStates"("SourceType","SourceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115103000_DeviceMonitoringHistory') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261115103000_DeviceMonitoringHistory', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115170000_DeviceMonitoringPolicies') THEN
    CREATE TABLE be."DeviceMonitoringPolicies" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "SourceType" text NOT NULL, "SourceId" uuid NOT NULL, "TimeoutSeconds" integer NOT NULL,
      "Version" integer NOT NULL, "UpdatedBy" uuid NOT NULL,
      CONSTRAINT "CK_DeviceMonitoringPolicies_Type" CHECK ("SourceType" IN ('camera','controller','kiosk','agent')),
      CONSTRAINT "CK_DeviceMonitoringPolicies_Timeout" CHECK ("TimeoutSeconds" BETWEEN 30 AND 86400)
    );
    CREATE UNIQUE INDEX "IX_DeviceMonitoringPolicies_SourceType_SourceId"
      ON be."DeviceMonitoringPolicies"("SourceType","SourceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115170000_DeviceMonitoringPolicies') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261115170000_DeviceMonitoringPolicies', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_DeviceMonitoringAvailability') THEN
    ALTER TABLE be."DeviceConnectionEvents" ADD COLUMN "PreviousObservedAt" timestamptz NULL;
    CREATE INDEX "IX_DeviceConnectionEvents_FarmingAreaId_OccurredAt"
        ON be."DeviceConnectionEvents"("FarmingAreaId","OccurredAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115180000_DeviceMonitoringAvailability') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261115180000_DeviceMonitoringAvailability', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115190000_DeviceMonitoringHealth') THEN
    ALTER TABLE be."DeviceMonitoringPolicies" ADD COLUMN "IsInherited" boolean NOT NULL DEFAULT false;
    ALTER TABLE be."DeviceMonitoringStates" ADD COLUMN "HealthStatus" text NULL, ADD COLUMN "HealthReason" text NULL, ADD COLUMN "AgentStatus" text NULL;
    CREATE TABLE be."DeviceHealthEvents" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "SourceType" text NOT NULL, "SourceId" uuid NOT NULL, "FarmingAreaId" uuid NULL,
      "OccurredAt" timestamptz NOT NULL, "PreviousHealth" text NULL, "HealthStatus" text NOT NULL,
      "ReasonCode" text NULL, "AgentStatus" text NULL
    );
    CREATE INDEX "IX_DeviceHealthEvents_SourceType_SourceId_OccurredAt" ON be."DeviceHealthEvents"("SourceType","SourceId","OccurredAt");
    CREATE INDEX "IX_DeviceHealthEvents_OccurredAt" ON be."DeviceHealthEvents"("OccurredAt");
    CREATE TABLE be."MonitoringWorkerStates" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "WorkerName" text NOT NULL, "LastSucceededAt" timestamptz NOT NULL, "DeviceCount" integer NOT NULL
    );
    CREATE UNIQUE INDEX "IX_MonitoringWorkerStates_WorkerName" ON be."MonitoringWorkerStates"("WorkerName");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115190000_DeviceMonitoringHealth') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261115190000_DeviceMonitoringHealth', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115200000_DeviceMonitoringEdgeEvidence') THEN
    ALTER TABLE be."FarmKiosks" ADD COLUMN "MetricsReportedAt" timestamptz NULL,
      ADD COLUMN "ProcessCpuPercent" double precision NULL, ADD COLUMN "ProcessMemoryBytes" bigint NULL,
      ADD COLUMN "DiskTotalBytes" bigint NULL, ADD COLUMN "DiskFreeBytes" bigint NULL, ADD COLUMN "SoftwareVersion" text NULL,
      ADD COLUMN "EdgeSyncedAt" timestamptz NULL, ADD COLUMN "RecordingCheckedAt" timestamptz NULL, ADD COLUMN "UploadCheckedAt" timestamptz NULL;
    ALTER TABLE be."CameraRecordingAgents" ADD COLUMN "StreamProbeStatus" text NULL,
      ADD COLUMN "StreamProbedAt" timestamptz NULL, ADD COLUMN "LastFrameObservedAt" timestamptz NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115200000_DeviceMonitoringEdgeEvidence') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261115200000_DeviceMonitoringEdgeEvidence', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115210000_DeviceMonitoringMaintenanceControllerHealth') THEN
    ALTER TABLE be."Devices" ADD COLUMN "ControllerCommandStorageReady" boolean NULL,
      ADD COLUMN "ControllerSensorReadSupported" boolean NULL, ADD COLUMN "ControllerRssiDbm" integer NULL,
      ADD COLUMN "ControllerFreeHeapBytes" bigint NULL, ADD COLUMN "ControllerUptimeSeconds" bigint NULL,
      ADD COLUMN "ControllerHealthAt" timestamptz NULL;
    CREATE TABLE be."DeviceMaintenanceWindows" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "SourceType" text NOT NULL, "SourceId" uuid NOT NULL, "StartsAt" timestamptz NOT NULL,
      "EndsAt" timestamptz NOT NULL, "Reason" text NOT NULL, "CreatedBy" uuid NOT NULL,
      "CancelledAt" timestamptz NULL, "CancelledBy" uuid NULL,
      CONSTRAINT "CK_DeviceMaintenanceWindows_Time" CHECK ("EndsAt">"StartsAt")
    );
    CREATE INDEX "IX_DeviceMaintenanceWindows_SourceType_SourceId_StartsAt" ON be."DeviceMaintenanceWindows"("SourceType","SourceId","StartsAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115210000_DeviceMonitoringMaintenanceControllerHealth') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261115210000_DeviceMonitoringMaintenanceControllerHealth', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115220000_AiRuntimeManagement') THEN
    ALTER TABLE be."AiManagedServices" ADD COLUMN "IsEnabled" boolean NOT NULL DEFAULT true,
      ADD COLUMN "LastHeartbeatAt" timestamptz NULL, ADD COLUMN "ReportedState" text NULL,
      ADD COLUMN "ReportedVersion" text NULL, ADD COLUMN "CommandId" uuid NULL,
      ADD COLUMN "RequestedVersion" text NULL, ADD COLUMN "CommandRequestedAt" timestamptz NULL,
      ADD COLUMN "CommandError" text NULL;
    ALTER TABLE be."AiDetections" ADD COLUMN "AiServiceId" uuid NULL, ADD COLUMN "InferenceJobId" uuid NULL, ADD COLUMN "FarmingAreaId" uuid NULL;
    CREATE INDEX "IX_AiDetections_AiServiceId" ON be."AiDetections"("AiServiceId");
    CREATE UNIQUE INDEX "IX_AiDetections_InferenceJobId" ON be."AiDetections"("InferenceJobId");
    CREATE TABLE be."AiModelVersions" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "AiServiceId" uuid NOT NULL REFERENCES be."AiManagedServices"("Id") ON DELETE RESTRICT,
      "Version" text NOT NULL, "ArtifactName" text NOT NULL, "Sha256" text NOT NULL);
    CREATE UNIQUE INDEX "IX_AiModelVersions_AiServiceId_Version" ON be."AiModelVersions"("AiServiceId","Version");
    CREATE TABLE be."AiCameraAssignments" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "AiServiceId" uuid NOT NULL REFERENCES be."AiManagedServices"("Id") ON DELETE RESTRICT,
      "DeviceId" uuid NOT NULL REFERENCES be."Devices"("Id") ON DELETE CASCADE);
    CREATE UNIQUE INDEX "IX_AiCameraAssignments_AiServiceId_DeviceId" ON be."AiCameraAssignments"("AiServiceId","DeviceId");
    CREATE INDEX "IX_AiCameraAssignments_DeviceId" ON be."AiCameraAssignments"("DeviceId");
    CREATE TABLE be."AiInferenceJobs" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "AiServiceId" uuid NOT NULL REFERENCES be."AiManagedServices"("Id") ON DELETE RESTRICT,
      "ModelVersionId" uuid NOT NULL REFERENCES be."AiModelVersions"("Id") ON DELETE RESTRICT,
      "MediaId" uuid NOT NULL, "DeviceId" uuid NOT NULL, "BoxId" uuid NOT NULL, "CrabId" uuid NULL,
      "FarmingAreaId" uuid NOT NULL, "ModelVersion" text NOT NULL,
      "ConfidenceThreshold" numeric NOT NULL, "FrameSamplingFps" numeric NOT NULL,
      "DetectionClassesJson" text NOT NULL, "Status" text NOT NULL,
      "Attempts" integer NOT NULL, "LeaseId" uuid NULL, "LeaseUntil" timestamptz NULL,
      "CompletedAt" timestamptz NULL, "Error" text NULL, "DurationMs" bigint NULL);
    CREATE UNIQUE INDEX "IX_AiInferenceJobs_AiServiceId_MediaId_ModelVersionId" ON be."AiInferenceJobs"("AiServiceId","MediaId","ModelVersionId");
    CREATE INDEX "IX_AiInferenceJobs_ModelVersionId" ON be."AiInferenceJobs"("ModelVersionId");
    CREATE INDEX "IX_AiInferenceJobs_AiServiceId_Status_CreatedAt" ON be."AiInferenceJobs"("AiServiceId","Status","CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115220000_AiRuntimeManagement') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261115220000_AiRuntimeManagement', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115230000_WaterColorCalibration') THEN
    CREATE TABLE be."WaterColorCalibrations" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "FarmingAreaId" uuid NOT NULL REFERENCES be."FarmingAreas"("Id") ON DELETE RESTRICT,
      "CameraDeviceId" uuid NOT NULL REFERENCES be."Devices"("Id") ON DELETE RESTRICT,
      "Analyte" text NOT NULL, "KitName" text NOT NULL, "ReagentLot" text NOT NULL, "Unit" text NOT NULL,
      "ProtocolJson" text NOT NULL, "CurveJson" text NOT NULL, "ValidationJson" text NOT NULL,
      "ValidUntil" timestamptz NOT NULL, "RevokedAt" timestamptz NULL, "CreatedBy" uuid NOT NULL,
      CHECK (("Analyte" IN ('NO2','NO3') AND "Unit" = 'mg/L ' || "Analyte") OR ("Analyte"='NH3' AND "Unit" IN ('mg/L NH3','mg/L NH4','mg/L TAN-N')))
    );
    CREATE INDEX "IX_WaterColorCalibrations_FarmingAreaId_Analyte" ON be."WaterColorCalibrations"("FarmingAreaId","Analyte");
    CREATE INDEX "IX_WaterColorCalibrations_CameraDeviceId" ON be."WaterColorCalibrations"("CameraDeviceId");
    CREATE TABLE be."WaterAnalysisSchedules" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "FarmingAreaId" uuid NOT NULL REFERENCES be."FarmingAreas"("Id") ON DELETE RESTRICT,
      "TargetsJson" text NOT NULL, "SampleSource" text NOT NULL, "IntervalMinutes" integer NOT NULL,
      "Enabled" boolean NOT NULL, "NextRunAt" timestamptz NOT NULL, "LastAttemptAt" timestamptz NULL, "LastOutcome" text NULL);
    CREATE UNIQUE INDEX "IX_WaterAnalysisSchedules_FarmingAreaId" ON be."WaterAnalysisSchedules"("FarmingAreaId");
    CREATE TABLE be."WaterAnalysisBatches" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "FarmingAreaId" uuid NOT NULL REFERENCES be."FarmingAreas"("Id") ON DELETE RESTRICT,
      "Trigger" text NOT NULL, "Status" text NOT NULL, "TargetsJson" text NOT NULL, "SampleSource" text NOT NULL,
      "ScheduleId" uuid NULL, "ScheduledFor" timestamptz NULL, "RequestedBy" uuid NULL, "CompletedAt" timestamptz NULL);
    CREATE UNIQUE INDEX "IX_WaterAnalysisBatches_FarmingAreaId" ON be."WaterAnalysisBatches"("FarmingAreaId") WHERE "Status"='waiting_samples';
    ALTER TABLE be."WaterAnalysisRuns" ADD COLUMN "BatchId" uuid NULL REFERENCES be."WaterAnalysisBatches"("Id") ON DELETE RESTRICT,
      ADD COLUMN "MeasuredValue" numeric NULL, ADD COLUMN "MeasuredUnit" text NULL;
    CREATE UNIQUE INDEX "IX_WaterAnalysisRuns_BatchId_Analyte" ON be."WaterAnalysisRuns"("BatchId","Analyte");
    ALTER TABLE be."WaterAnalysisRuns" ADD COLUMN "CalibrationId" uuid NULL REFERENCES be."WaterColorCalibrations"("Id") ON DELETE RESTRICT,
      ADD COLUMN "SampleMediaId" uuid NULL REFERENCES be."MediaAssets"("Id") ON DELETE RESTRICT, ADD COLUMN "ColorEvidenceJson" text NULL;
    CREATE INDEX "IX_WaterAnalysisRuns_CalibrationId" ON be."WaterAnalysisRuns"("CalibrationId");
    CREATE UNIQUE INDEX "IX_WaterAnalysisRuns_SampleMediaId" ON be."WaterAnalysisRuns"("SampleMediaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115230000_WaterColorCalibration') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261115230000_WaterColorCalibration', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115231000_WaterAssayChannels') THEN
    CREATE TABLE be."WaterAssayChannels" (
        "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
        "BatchId" uuid NOT NULL REFERENCES be."WaterAnalysisBatches"("Id") ON DELETE RESTRICT,
        "CalibrationId" uuid NOT NULL REFERENCES be."WaterColorCalibrations"("Id") ON DELETE RESTRICT,
        "Analyte" text NOT NULL, "ProfileId" text NOT NULL, "ProfileJson" text NOT NULL, "ProtocolJson" text NOT NULL,
        "State" text NOT NULL, "StepIndex" integer NOT NULL, "StepStartedAt" timestamptz NOT NULL,
        "ReactionReadyAt" timestamptz NULL, "CapturedMediaId" uuid NULL REFERENCES be."MediaAssets"("Id") ON DELETE RESTRICT,
        "Failure" text NULL, "EventsJson" text NOT NULL);
    CREATE UNIQUE INDEX "IX_WaterAssayChannels_BatchId_Analyte" ON be."WaterAssayChannels"("BatchId","Analyte");
    CREATE INDEX "IX_WaterAssayChannels_CalibrationId" ON be."WaterAssayChannels"("CalibrationId");
    CREATE UNIQUE INDEX "IX_WaterAssayChannels_CapturedMediaId" ON be."WaterAssayChannels"("CapturedMediaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261115231000_WaterAssayChannels') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261115231000_WaterAssayChannels', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116000000_WaterAiExternalCalibration') THEN
    ALTER TABLE be."WaterColorCalibrations" ADD COLUMN "AiAlgorithm" text NULL,
      ADD COLUMN "AiCalibrationId" text NULL, ADD COLUMN "KitRevision" text NULL, ADD COLUMN "AiCalibrationToken" text NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116000000_WaterAiExternalCalibration') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261116000000_WaterAiExternalCalibration', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116010000_WaterCalibrationQualityChecks') THEN
    ALTER TABLE be."WaterColorCalibrations" ADD COLUMN "QualityCheckDueAt" timestamptz NULL;
    UPDATE be."WaterColorCalibrations" SET "QualityCheckDueAt"=LEAST("ValidUntil","CreatedAt"+interval '7 days') WHERE "AiAlgorithm" IS NOT NULL;
    ALTER TABLE be."WaterAnalysisRuns" ADD COLUMN "SampleSha256" varchar(64) NULL;
    CREATE UNIQUE INDEX "IX_WaterAnalysisRuns_FarmingAreaId_SampleSha256" ON be."WaterAnalysisRuns"("FarmingAreaId","SampleSha256");
    CREATE TABLE be."WaterCalibrationChecks" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "CalibrationId" uuid NOT NULL REFERENCES be."WaterColorCalibrations"("Id") ON DELETE RESTRICT,
      "MediaId" uuid NOT NULL REFERENCES be."MediaAssets"("Id") ON DELETE RESTRICT,
      "PerformedBy" uuid NOT NULL, "Status" text NOT NULL, "Unit" text NOT NULL,
      "Expected" numeric NOT NULL, "Estimated" numeric NOT NULL, "AbsoluteError" numeric NOT NULL,
      "MaxError" numeric NOT NULL, "ImageSha256" varchar(64) NOT NULL, "EvidenceJson" text NOT NULL);
    CREATE UNIQUE INDEX "IX_WaterCalibrationChecks_CalibrationId_ImageSha256" ON be."WaterCalibrationChecks"("CalibrationId","ImageSha256");
    CREATE UNIQUE INDEX "IX_WaterCalibrationChecks_MediaId" ON be."WaterCalibrationChecks"("MediaId");
    CREATE INDEX "IX_WaterCalibrationChecks_CalibrationId_CreatedAt" ON be."WaterCalibrationChecks"("CalibrationId","CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116010000_WaterCalibrationQualityChecks') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261116010000_WaterCalibrationQualityChecks', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116020000_WaterTrainingSamples') THEN
    CREATE TABLE be."WaterTrainingSamples" (
      "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
      "CalibrationId" uuid NOT NULL REFERENCES be."WaterColorCalibrations"("Id") ON DELETE RESTRICT,
      "FarmingAreaId" uuid NOT NULL REFERENCES be."FarmingAreas"("Id") ON DELETE RESTRICT,
      "MediaId" uuid NOT NULL REFERENCES be."MediaAssets"("Id") ON DELETE RESTRICT,
      "ImageSha256" varchar(64) NOT NULL, "PreparationId" text NOT NULL, "Split" text NOT NULL,
      "LabelSource" text NOT NULL, "ReferenceId" text NOT NULL, "Concentration" numeric NOT NULL,
      "ReactionSeconds" integer NOT NULL, "SalinityPpt" numeric NOT NULL, "ReviewedBy" uuid NOT NULL,
      "ReviewedAt" timestamptz NOT NULL, "WithdrawnAt" timestamptz NULL,
      CHECK ("Split" IN ('train','validation','test')),
      CHECK ("LabelSource" IN ('certified_standard','reference_lab')),
      CHECK ("Concentration">=0 AND "Concentration"<=10000));
    CREATE UNIQUE INDEX "IX_WaterTrainingSamples_FarmingAreaId_ImageSha256" ON be."WaterTrainingSamples"("FarmingAreaId","ImageSha256");
    CREATE UNIQUE INDEX "IX_WaterTrainingSamples_MediaId" ON be."WaterTrainingSamples"("MediaId");
    CREATE INDEX "IX_WaterTrainingSamples_CalibrationId_PreparationId" ON be."WaterTrainingSamples"("CalibrationId","PreparationId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116020000_WaterTrainingSamples') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261116020000_WaterTrainingSamples', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    DROP INDEX IF EXISTS be."IX_FarmStaffAssignments_ManagerUserId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    ALTER TABLE be."HarvestVouchers" ADD "HarvestAssignmentId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    ALTER TABLE be."HarvestVouchers" ADD "ReviewStatus" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    UPDATE be."HarvestVouchers" SET "ReviewStatus" = 'NotSubmitted' WHERE "ReviewStatus" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    ALTER TABLE be."HarvestVouchers" ALTER COLUMN "ReviewStatus" SET NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    ALTER TABLE be."HarvestLines" ADD "HarvestAssignmentLineId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE TABLE be."HarvestAssignments" (
        "Id" uuid NOT NULL,
        "AssignmentCode" character varying(40) NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "AssignedByUserId" uuid NOT NULL,
        "AssignedToUserId" uuid NOT NULL,
        "StartedAt" timestamp with time zone,
        "CompletedAt" timestamp with time zone,
        "Status" text NOT NULL,
        "Notes" text,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_HarvestAssignments" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_HarvestAssignments_AppUsers_AssignedByUserId" FOREIGN KEY ("AssignedByUserId") REFERENCES be."AppUsers" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_HarvestAssignments_AppUsers_AssignedToUserId" FOREIGN KEY ("AssignedToUserId") REFERENCES be."AppUsers" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_HarvestAssignments_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE TABLE be."HarvestAssignmentLines" (
        "Id" uuid NOT NULL,
        "HarvestAssignmentId" uuid NOT NULL,
        "CrabId" uuid NOT NULL,
        "CrabCode" text,
        "BoxId" uuid,
        "BoxCode" text,
        "Status" text NOT NULL,
        "CheckedAt" timestamp with time zone,
        "CheckedByUserId" uuid,
        "EligibilityReason" text,
        "HarvestedAt" timestamp with time zone,
        "Notes" text,
        "Outcome" text,
        "HarvestWeightGram" numeric,
        "HarvestGrade" text,
        "HarvestIsSoftshell" boolean,
        "HarvestConditionLabel" text,
        "HarvestNotes" text,
        "HarvestPhotoUrlsJson" text NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_HarvestAssignmentLines" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_HarvestAssignmentLines_AppUsers_CheckedByUserId" FOREIGN KEY ("CheckedByUserId") REFERENCES be."AppUsers" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_HarvestAssignmentLines_Crabs_CrabId" FOREIGN KEY ("CrabId") REFERENCES be."Crabs" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_HarvestAssignmentLines_HarvestAssignments_HarvestAssignment~" FOREIGN KEY ("HarvestAssignmentId") REFERENCES be."HarvestAssignments" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE INDEX "IX_HarvestVouchers_HarvestAssignmentId" ON be."HarvestVouchers" ("HarvestAssignmentId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE UNIQUE INDEX "IX_HarvestLines_HarvestAssignmentLineId" ON be."HarvestLines" ("HarvestAssignmentLineId") WHERE "HarvestAssignmentLineId" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE INDEX "IX_HarvestAssignmentLines_CheckedByUserId" ON be."HarvestAssignmentLines" ("CheckedByUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE UNIQUE INDEX "IX_HarvestAssignmentLines_CrabId" ON be."HarvestAssignmentLines" ("CrabId") WHERE "Status" IN ('Assigned', 'Eligible', 'InProgress');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE UNIQUE INDEX "IX_HarvestAssignmentLines_HarvestAssignmentId_CrabId" ON be."HarvestAssignmentLines" ("HarvestAssignmentId", "CrabId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE INDEX "IX_HarvestAssignments_AssignedByUserId" ON be."HarvestAssignments" ("AssignedByUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE INDEX "IX_HarvestAssignments_AssignedToUserId" ON be."HarvestAssignments" ("AssignedToUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE UNIQUE INDEX "IX_HarvestAssignments_AssignmentCode" ON be."HarvestAssignments" ("AssignmentCode");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    CREATE INDEX "IX_HarvestAssignments_FarmingAreaId_AssignedToUserId_Status" ON be."HarvestAssignments" ("FarmingAreaId", "AssignedToUserId", "Status");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    ALTER TABLE be."HarvestLines" ADD CONSTRAINT "FK_HarvestLines_HarvestAssignmentLines_HarvestAssignmentLineId" FOREIGN KEY ("HarvestAssignmentLineId") REFERENCES be."HarvestAssignmentLines" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    ALTER TABLE be."HarvestVouchers" ADD CONSTRAINT "FK_HarvestVouchers_HarvestAssignments_HarvestAssignmentId" FOREIGN KEY ("HarvestAssignmentId") REFERENCES be."HarvestAssignments" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261116070804_AddHarvestAssignmentLineResults') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261116070804_AddHarvestAssignmentLineResults', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261119055512_AddHarvestLineMoltMeasurements') THEN
    ALTER TABLE be."HarvestLines"
        ADD COLUMN IF NOT EXISTS "CarapaceLengthMm" numeric(8,2);
    ALTER TABLE be."HarvestLines"
        ADD COLUMN IF NOT EXISTS "CarapaceWidthMm" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261119055512_AddHarvestLineMoltMeasurements') THEN
    ALTER TABLE be."HarvestLines" ALTER COLUMN "CarapaceLengthMm" TYPE numeric(10,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261119055512_AddHarvestLineMoltMeasurements') THEN
    ALTER TABLE be."HarvestLines" ALTER COLUMN "CarapaceWidthMm" TYPE numeric(10,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261119055512_AddHarvestLineMoltMeasurements') THEN
    ALTER TABLE be."HarvestAssignmentLines" ADD "HarvestCarapaceLengthMm" numeric(10,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261119055512_AddHarvestLineMoltMeasurements') THEN
    ALTER TABLE be."HarvestAssignmentLines" ADD "HarvestCarapaceWidthMm" numeric(10,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261119055512_AddHarvestLineMoltMeasurements') THEN
    ALTER TABLE be."HarvestAssignmentLines" ADD "PendingHarvestedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261119055512_AddHarvestLineMoltMeasurements') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261119055512_AddHarvestLineMoltMeasurements', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261119080130_AddPendingMoltConfirmedToHarvestAssignmentLine') THEN
    ALTER TABLE be."HarvestAssignmentLines" ADD "PendingMoltConfirmed" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261119080130_AddPendingMoltConfirmedToHarvestAssignmentLine') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261119080130_AddPendingMoltConfirmedToHarvestAssignmentLine', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261125180000_AddMissingCrabLotSnapshot') THEN
    ALTER TABLE be."CrabLots" ADD "MissingCountAtClose" integer;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261125180000_AddMissingCrabLotSnapshot') THEN
    UPDATE be."CrabLots"
    SET "MissingCountAtClose" = "RegisteredCountAtClose" - "AliveCountAtClose"
        - "DeadCountAtClose" - "HarvestedCountAtClose"
    WHERE "ClosedAt" IS NOT NULL
      AND "RegisteredCountAtClose" >= 0 AND "AliveCountAtClose" >= 0
      AND "DeadCountAtClose" >= 0 AND "HarvestedCountAtClose" >= 0
      AND "RegisteredCountAtClose" >= "AliveCountAtClose" + "DeadCountAtClose" + "HarvestedCountAtClose";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261125180000_AddMissingCrabLotSnapshot') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261125180000_AddMissingCrabLotSnapshot', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261125233000_AddHarvestAssignmentReview') THEN
    ALTER TABLE be."HarvestAssignments" ADD "SubmittedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261125233000_AddHarvestAssignmentReview') THEN
    ALTER TABLE be."HarvestAssignments" ADD "SubmissionNotes" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261125233000_AddHarvestAssignmentReview') THEN
    ALTER TABLE be."HarvestAssignments" ADD "ReviewedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261125233000_AddHarvestAssignmentReview') THEN
    ALTER TABLE be."HarvestAssignments" ADD "ReviewedByUserId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261125233000_AddHarvestAssignmentReview') THEN
    ALTER TABLE be."HarvestAssignments" ADD "ReviewNotes" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261125233000_AddHarvestAssignmentReview') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261125233000_AddHarvestAssignmentReview', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126003000_AddHarvestAssignmentWorkflowAudit') THEN
    ALTER TABLE be."HarvestAssignments" ADD "WorkflowAuditJson" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126003000_AddHarvestAssignmentWorkflowAudit') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261126003000_AddHarvestAssignmentWorkflowAudit', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126090000_WaterBenchEvidence') THEN
    CREATE TABLE be."WaterBenchStations" (
        "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
        "KioskId" uuid NOT NULL REFERENCES be."FarmKiosks"("Id") ON DELETE RESTRICT,
        "MasterHardwareId" varchar(12) NOT NULL, "SlaveHardwareId" varchar(12) NOT NULL,
        "RevokedAt" timestamptz NULL,
        CONSTRAINT "CK_WaterBenchStation_Hardware" CHECK ("MasterHardwareId" ~ '^[0-9a-f]{12}$' AND "SlaveHardwareId" ~ '^[0-9a-f]{12}$' AND "MasterHardwareId" <> "SlaveHardwareId")
    );
    CREATE UNIQUE INDEX "IX_WaterBenchStations_KioskId" ON be."WaterBenchStations"("KioskId") WHERE "RevokedAt" IS NULL;
    CREATE UNIQUE INDEX "IX_WaterBenchStations_MasterHardwareId" ON be."WaterBenchStations"("MasterHardwareId") WHERE "RevokedAt" IS NULL;
    CREATE UNIQUE INDEX "IX_WaterBenchStations_SlaveHardwareId" ON be."WaterBenchStations"("SlaveHardwareId") WHERE "RevokedAt" IS NULL;
    CREATE TABLE be."WaterBenchEvidence" (
        "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
        "StationId" uuid NOT NULL REFERENCES be."WaterBenchStations"("Id") ON DELETE RESTRICT,
        "EventId" uuid NOT NULL, "ConnectionId" uuid NOT NULL, "Kind" varchar(32) NOT NULL,
        "BootId" varchar(16) NULL, "FirmwareBatchId" varchar(16) NULL, "FirmwareSessionId" varchar(18) NULL,
        "RequestId" uuid NULL, "CaptureId" integer NULL, "Analyte" varchar(3) NULL, "KioskReceivedAt" timestamptz NULL,
        "PayloadSha256" varchar(64) NOT NULL, "PayloadJson" text NOT NULL,
        CONSTRAINT "CK_WaterBenchEvidence_Identity" CHECK ("EventId" <> '00000000-0000-0000-0000-000000000000' AND "ConnectionId" <> '00000000-0000-0000-0000-000000000000'),
        CONSTRAINT "CK_WaterBenchEvidence_Correlation" CHECK (("BootId" IS NULL OR "BootId" ~ '^[0-9a-f]{16}$') AND ("FirmwareBatchId" IS NULL OR "FirmwareBatchId" ~ '^[0-9a-f]{16}$') AND ("FirmwareSessionId" IS NULL OR "FirmwareSessionId" ~ '^[0-9a-f]{16}(-[12])?$') AND ("CaptureId" IS NULL OR "CaptureId" BETWEEN 1 AND 65536) AND ("Analyte" IS NULL OR "Analyte" IN ('NO2','NO3','NH3'))),
        CONSTRAINT "CK_WaterBenchEvidence_Payload" CHECK ("PayloadSha256" ~ '^[0-9a-f]{64}$' AND octet_length("PayloadJson") BETWEEN 2 AND 65536 AND jsonb_typeof("PayloadJson"::jsonb) = 'object'),
        CONSTRAINT "CK_WaterBenchEvidence_Kind" CHECK ("Kind" IN ('inventory','connection_open','connection_closed','telemetry_observation','batch_start','batch_status','session','image_request','jpeg','sample_evidence','unassociated_sample_evidence','nh3_image_link','clean_status','operator_event','camera_error','clock_observation','command','command_outcome','schedule_slot'))
    );
    CREATE UNIQUE INDEX "IX_WaterBenchEvidence_StationId_EventId" ON be."WaterBenchEvidence"("StationId","EventId");
    CREATE INDEX "IX_WaterBenchEvidence_StationId_CreatedAt" ON be."WaterBenchEvidence"("StationId","CreatedAt");
    CREATE INDEX "IX_WaterBenchEvidence_Batch" ON be."WaterBenchEvidence"("StationId","ConnectionId","BootId","FirmwareBatchId");
    CREATE INDEX "IX_WaterBenchEvidence_StationId_RequestId" ON be."WaterBenchEvidence"("StationId","RequestId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126090000_WaterBenchEvidence') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261126090000_WaterBenchEvidence', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126100000_WaterBenchConfiguration') THEN
    ALTER TABLE be."WaterBenchStations"
        ADD COLUMN "ConfigurationVersion" integer NOT NULL DEFAULT 0,
        ADD COLUMN "ScheduleEnabled" boolean NOT NULL DEFAULT false,
        ADD COLUMN "DailyTimesJson" text NOT NULL DEFAULT '[]',
        ADD COLUMN "GraceMinutes" integer NOT NULL DEFAULT 5,
        ADD COLUMN "TargetsJson" text NOT NULL DEFAULT '[]',
        ADD COLUMN "SampleSource" varchar(32) NOT NULL DEFAULT '',
        ADD CONSTRAINT "CK_WaterBenchStation_Config" CHECK ("ConfigurationVersion" >= 0 AND "GraceMinutes" BETWEEN 1 AND 15 AND jsonb_typeof("DailyTimesJson"::jsonb) = 'array' AND jsonb_typeof("TargetsJson"::jsonb) = 'array');
    -- Internal constraint table, intentionally not an application entity.
    CREATE TABLE be."WaterBenchHardwareClaims" (
        "HardwareId" varchar(12) PRIMARY KEY,
        "StationId" uuid NOT NULL REFERENCES be."WaterBenchStations"("Id") ON DELETE RESTRICT
    );
    INSERT INTO be."WaterBenchHardwareClaims" ("HardwareId","StationId")
        SELECT "MasterHardwareId","Id" FROM be."WaterBenchStations" WHERE "RevokedAt" IS NULL
        UNION ALL SELECT "SlaveHardwareId","Id" FROM be."WaterBenchStations" WHERE "RevokedAt" IS NULL;
    CREATE FUNCTION be.water_bench_claim_hardware() RETURNS trigger LANGUAGE plpgsql AS $fn$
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
    END $fn$;
    CREATE TRIGGER water_bench_claim_hardware AFTER INSERT OR UPDATE ON be."WaterBenchStations"
        FOR EACH ROW EXECUTE FUNCTION be.water_bench_claim_hardware();
    CREATE FUNCTION be.water_bench_keep_area() RETURNS trigger LANGUAGE plpgsql AS $fn$
    BEGIN
      IF NEW."FarmingAreaId" IS DISTINCT FROM OLD."FarmingAreaId" AND EXISTS (
        SELECT 1 FROM be."WaterBenchStations" WHERE "KioskId"=OLD."Id") THEN
        RAISE EXCEPTION 'Kiosk with water bench history cannot move area' USING ERRCODE='23514';
      END IF;
      RETURN NEW;
    END $fn$;
    CREATE TRIGGER water_bench_keep_area BEFORE UPDATE OF "FarmingAreaId" ON be."FarmKiosks"
        FOR EACH ROW EXECUTE FUNCTION be.water_bench_keep_area();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126100000_WaterBenchConfiguration') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261126100000_WaterBenchConfiguration', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126110000_WaterBenchResultAssessments') THEN
    CREATE TABLE be."WaterBenchResultAssessments" (
        "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
        "SessionEvidenceId" uuid NOT NULL REFERENCES be."WaterBenchEvidence"("Id") ON DELETE RESTRICT,
        "RequestId" uuid NOT NULL, "AssessedBy" uuid NOT NULL, "Status" varchar(32) NOT NULL,
        "RequestHash" varchar(64) NOT NULL, "Reason" varchar(500) NOT NULL,
        "ImageEvidenceId" uuid NULL REFERENCES be."WaterBenchEvidence"("Id") ON DELETE RESTRICT,
        "MediaId" uuid NULL REFERENCES be."MediaAssets"("Id") ON DELETE RESTRICT,
        "CalibrationId" uuid NULL REFERENCES be."WaterColorCalibrations"("Id") ON DELETE RESTRICT,
        "CandidateValue" numeric NULL, "Unit" varchar(32) NULL, "HoldoutError" numeric NULL, "EvidenceJson" text NOT NULL,
        CONSTRAINT "CK_WaterBenchAssessment_Status" CHECK (("Status" = 'needs_retest' AND "CandidateValue" IS NULL AND "Unit" IS NULL AND "HoldoutError" IS NULL AND "MediaId" IS NULL AND "CalibrationId" IS NULL AND "ImageEvidenceId" IS NULL) OR ("Status" = 'estimate_review_required' AND "CandidateValue" BETWEEN 0 AND 10000 AND "CandidateValue" IS NOT NULL AND "Unit" IS NOT NULL AND "HoldoutError" BETWEEN 0 AND 1000 AND "HoldoutError" IS NOT NULL AND "MediaId" IS NOT NULL AND "CalibrationId" IS NOT NULL AND "ImageEvidenceId" IS NOT NULL)),
        CONSTRAINT "CK_WaterBenchAssessment_Hash" CHECK ("RequestHash" ~ '^[0-9a-f]{64}$' AND octet_length("EvidenceJson") BETWEEN 2 AND 65536 AND jsonb_typeof("EvidenceJson"::jsonb) = 'object')
    );
    CREATE UNIQUE INDEX "IX_WaterBenchResultAssessments_SessionEvidenceId" ON be."WaterBenchResultAssessments"("SessionEvidenceId");
    CREATE UNIQUE INDEX "IX_WaterBenchResultAssessments_ImageEvidenceId" ON be."WaterBenchResultAssessments"("ImageEvidenceId");
    CREATE UNIQUE INDEX "IX_WaterBenchResultAssessments_MediaId" ON be."WaterBenchResultAssessments"("MediaId");
    CREATE INDEX "IX_WaterBenchResultAssessments_CalibrationId" ON be."WaterBenchResultAssessments"("CalibrationId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126110000_WaterBenchResultAssessments') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261126110000_WaterBenchResultAssessments', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126120000_RepairDeviceAreaSchema') THEN
    ALTER TABLE be."Devices"
      ADD COLUMN IF NOT EXISTS "Name" text NULL,
      ADD COLUMN IF NOT EXISTS "MacAddress" character varying(64) NULL,
      ADD COLUMN IF NOT EXISTS "IpAddress" character varying(64) NULL,
      ADD COLUMN IF NOT EXISTS "FarmingAreaId" uuid NULL;

    CREATE INDEX IF NOT EXISTS "IX_Devices_FarmingAreaId" ON be."Devices" ("FarmingAreaId");

    DO $repair$
    BEGIN
        IF EXISTS (
            SELECT 1 FROM be."Devices" d
            LEFT JOIN be."FarmingAreas" a ON a."Id"=d."FarmingAreaId"
            WHERE d."FarmingAreaId" IS NOT NULL AND a."Id" IS NULL
        ) THEN
            RAISE EXCEPTION 'Device area references require administrative review before migration';
        END IF;
        IF NOT EXISTS (
            SELECT 1 FROM pg_constraint
            WHERE conrelid='be."Devices"'::regclass AND conname='FK_Devices_FarmingAreas_FarmingAreaId'
        ) THEN
            ALTER TABLE be."Devices" ADD CONSTRAINT "FK_Devices_FarmingAreas_FarmingAreaId"
                FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE SET NULL;
        END IF;
        IF NOT EXISTS (
            SELECT 1 FROM pg_constraint c
            WHERE c.conrelid='be."Devices"'::regclass
              AND c.conname='FK_Devices_FarmingAreas_FarmingAreaId'
              AND c.contype='f' AND c.confrelid='be."FarmingAreas"'::regclass
              AND c.confdeltype='n'
              AND c.conkey=ARRAY[(SELECT attnum FROM pg_attribute WHERE attrelid=c.conrelid AND attname='FarmingAreaId')]::smallint[]
              AND c.confkey=ARRAY[(SELECT attnum FROM pg_attribute WHERE attrelid=c.confrelid AND attname='Id')]::smallint[]
        ) THEN
            RAISE EXCEPTION 'Existing device area constraint differs from the EF model; review before migration';
        END IF;
    END $repair$;
    ALTER TABLE be."Devices" VALIDATE CONSTRAINT "FK_Devices_FarmingAreas_FarmingAreaId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126120000_RepairDeviceAreaSchema') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261126120000_RepairDeviceAreaSchema', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126151539_AddFrozenLotInboundWorkflow') THEN
    ALTER TABLE be."FrozenLots" ADD "IsOpenForInbound" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126151539_AddFrozenLotInboundWorkflow') THEN
    ALTER TABLE be."FrozenCrabItems" ALTER COLUMN "Grade" TYPE character varying(3);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126151539_AddFrozenLotInboundWorkflow') THEN
    CREATE UNIQUE INDEX "IX_FrozenLots_OneOpenPerArea" ON be."FrozenLots" ("FarmingAreaId") WHERE "IsOpenForInbound" = TRUE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261126151539_AddFrozenLotInboundWorkflow') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261126151539_AddFrozenLotInboundWorkflow', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261127060000_WaterBenchAiAttempts') THEN
    CREATE TABLE be."WaterBenchAiAttempts" (
        "Id" uuid PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "UpdatedAt" timestamptz NULL,
        "SessionEvidenceId" uuid NOT NULL REFERENCES be."WaterBenchEvidence"("Id") ON DELETE RESTRICT,
        "RequestId" uuid NOT NULL, "RequestHash" varchar(64) NOT NULL,
        "Number" integer NOT NULL, "State" varchar(32) NOT NULL,
        "LeaseUntil" timestamptz NOT NULL, "RetryAfter" timestamptz NULL,
        CONSTRAINT "CK_WaterBenchAiAttempt_State" CHECK ("Number" BETWEEN 1 AND 3 AND "RequestHash" ~ '^[0-9a-f]{64}$' AND "State" IN ('running','retryable','retest_required','contract_blocked','succeeded'))
    );
    CREATE UNIQUE INDEX "IX_WaterBenchAiAttempts_SessionEvidenceId_Number" ON be."WaterBenchAiAttempts"("SessionEvidenceId","Number");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261127060000_WaterBenchAiAttempts') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261127060000_WaterBenchAiAttempts', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261127080000_WaterBenchRetryRequest') THEN
    ALTER TABLE be."WaterBenchAiAttempts" ADD "RequestJson" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261127080000_WaterBenchRetryRequest') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261127080000_WaterBenchRetryRequest', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261127100000_ScopedSensorHistory') THEN
    ALTER TABLE be."WaterMeasurements" ADD "ObservedAreaId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261127100000_ScopedSensorHistory') THEN
    ALTER TABLE be."WaterMeasurements" ADD "ObservedRowId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261127100000_ScopedSensorHistory') THEN
    ALTER TABLE be."WaterMeasurements" ADD "ObservedSensorType" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261127100000_ScopedSensorHistory') THEN
    CREATE INDEX "IX_WaterMeasurements_ObservedAreaId_SensorId_MeasuredAt" ON be."WaterMeasurements" ("ObservedAreaId", "SensorId", "MeasuredAt") WHERE "ObservedAreaId" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261127100000_ScopedSensorHistory') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261127100000_ScopedSensorHistory', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE TABLE be."CameraRails" (
        "Id" uuid NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "FarmingRowId" uuid,
        "ControllerDeviceId" uuid NOT NULL,
        "KioskId" uuid,
        "Code" character varying(40) NOT NULL,
        "TierCount" integer NOT NULL,
        "ColumnCount" integer NOT NULL,
        "IsHomed" boolean NOT NULL,
        "InError" boolean NOT NULL,
        "SchedulePaused" boolean NOT NULL,
        "MaxXmm" numeric(8,2) NOT NULL,
        "MaxZmm" numeric(8,2) NOT NULL,
        "CurrentKind" text,
        "CurrentBoxId" uuid,
        "CurrentPhase" text,
        "CurrentAttempts" integer NOT NULL,
        "CurrentGap" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CameraRails" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CameraRails_Devices_ControllerDeviceId" FOREIGN KEY ("ControllerDeviceId") REFERENCES be."Devices" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_CameraRails_FarmKiosks_KioskId" FOREIGN KEY ("KioskId") REFERENCES be."FarmKiosks" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_CameraRails_FarmingAreas_FarmingAreaId" FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_CameraRails_FarmingRows_FarmingRowId" FOREIGN KEY ("FarmingRowId") REFERENCES be."FarmingRows" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE TABLE be."RailBoxSlots" (
        "Id" uuid NOT NULL,
        "CameraRailId" uuid NOT NULL,
        "BoxId" uuid NOT NULL,
        "Tier" integer NOT NULL,
        "Column" integer NOT NULL,
        "Enabled" boolean NOT NULL,
        "Paused" boolean NOT NULL,
        "PauseReason" character varying(200),
        "StopXmm" numeric(8,2),
        "StopZmm" numeric(8,2),
        "StopStatus" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_RailBoxSlots" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_RailBoxSlots_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_RailBoxSlots_CameraRails_CameraRailId" FOREIGN KEY ("CameraRailId") REFERENCES be."CameraRails" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE TABLE be."RailCaptureRequests" (
        "Id" uuid NOT NULL,
        "CameraRailId" uuid NOT NULL,
        "BoxId" uuid NOT NULL,
        "RequestedAt" timestamp with time zone NOT NULL,
        "ExpiresAt" timestamp with time zone NOT NULL,
        "Status" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_RailCaptureRequests" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_RailCaptureRequests_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_RailCaptureRequests_CameraRails_CameraRailId" FOREIGN KEY ("CameraRailId") REFERENCES be."CameraRails" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE UNIQUE INDEX "IX_CameraRails_Code" ON be."CameraRails" ("Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE UNIQUE INDEX "IX_CameraRails_ControllerDeviceId" ON be."CameraRails" ("ControllerDeviceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE INDEX "IX_CameraRails_FarmingAreaId" ON be."CameraRails" ("FarmingAreaId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE UNIQUE INDEX "IX_CameraRails_FarmingRowId" ON be."CameraRails" ("FarmingRowId") WHERE "FarmingRowId" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE INDEX "IX_CameraRails_KioskId" ON be."CameraRails" ("KioskId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE INDEX "IX_RailBoxSlots_BoxId" ON be."RailBoxSlots" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE UNIQUE INDEX "IX_RailBoxSlots_CameraRailId_BoxId" ON be."RailBoxSlots" ("CameraRailId", "BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE UNIQUE INDEX "IX_RailBoxSlots_CameraRailId_Tier_Column" ON be."RailBoxSlots" ("CameraRailId", "Tier", "Column");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE INDEX "IX_RailCaptureRequests_BoxId" ON be."RailCaptureRequests" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    CREATE INDEX "IX_RailCaptureRequests_CameraRailId_Status" ON be."RailCaptureRequests" ("CameraRailId", "Status");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128094530_AddCameraRails') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261128094530_AddCameraRails', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101141_AddRailCaptureSettings') THEN
    ALTER TABLE be."CameraRails" ADD "SettleMs" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101141_AddRailCaptureSettings') THEN
    ALTER TABLE be."CameraRails" ADD "SpeedMmPerSec" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101141_AddRailCaptureSettings') THEN
    ALTER TABLE be."CameraRails" ADD "UseIrLamp" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101141_AddRailCaptureSettings') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261128101141_AddRailCaptureSettings', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101754_AddRailSchedulesAndRuns') THEN
    CREATE TABLE be."RailCaptureRuns" (
        "Id" uuid NOT NULL,
        "CameraRailId" uuid NOT NULL,
        "BoxId" uuid,
        "Kind" character varying(20) NOT NULL,
        "Phase" character varying(20) NOT NULL,
        "Attempts" integer NOT NULL,
        "Gap" boolean NOT NULL,
        "StartedAt" timestamp with time zone NOT NULL,
        "FinishedAt" timestamp with time zone,
        "MediaAssetId" uuid,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_RailCaptureRuns" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_RailCaptureRuns_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_RailCaptureRuns_CameraRails_CameraRailId" FOREIGN KEY ("CameraRailId") REFERENCES be."CameraRails" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RailCaptureRuns_MediaAssets_MediaAssetId" FOREIGN KEY ("MediaAssetId") REFERENCES be."MediaAssets" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101754_AddRailSchedulesAndRuns') THEN
    CREATE TABLE be."RailCaptureSchedules" (
        "Id" uuid NOT NULL,
        "CameraRailId" uuid NOT NULL,
        "MinuteOfDay" integer NOT NULL,
        "Days" character varying(7) NOT NULL,
        "Enabled" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_RailCaptureSchedules" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_RailCaptureSchedules_CameraRails_CameraRailId" FOREIGN KEY ("CameraRailId") REFERENCES be."CameraRails" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101754_AddRailSchedulesAndRuns') THEN
    CREATE INDEX "IX_RailCaptureRuns_BoxId" ON be."RailCaptureRuns" ("BoxId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101754_AddRailSchedulesAndRuns') THEN
    CREATE INDEX "IX_RailCaptureRuns_CameraRailId_FinishedAt" ON be."RailCaptureRuns" ("CameraRailId", "FinishedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101754_AddRailSchedulesAndRuns') THEN
    CREATE INDEX "IX_RailCaptureRuns_MediaAssetId" ON be."RailCaptureRuns" ("MediaAssetId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101754_AddRailSchedulesAndRuns') THEN
    CREATE INDEX "IX_RailCaptureSchedules_CameraRailId" ON be."RailCaptureSchedules" ("CameraRailId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128101754_AddRailSchedulesAndRuns') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261128101754_AddRailSchedulesAndRuns', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128102936_AddRailRetryJogLease') THEN
    ALTER TABLE be."CameraRails" ADD "CaptureRetries" integer NOT NULL DEFAULT 2;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128102936_AddRailRetryJogLease') THEN
    ALTER TABLE be."CameraRails" ADD "CurrentLeasedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128102936_AddRailRetryJogLease') THEN
    ALTER TABLE be."CameraRails" ADD "JogAxis" character varying(1);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128102936_AddRailRetryJogLease') THEN
    ALTER TABLE be."CameraRails" ADD "JogDistanceMm" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261128102936_AddRailRetryJogLease') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261128102936_AddRailRetryJogLease', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129041004_LinkHarvestVoucherToFrozenStorageTransaction') THEN
    ALTER TABLE be."FrozenStorageTransactions" ADD "HarvestVoucherId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129041004_LinkHarvestVoucherToFrozenStorageTransaction') THEN
    CREATE INDEX "IX_FrozenStorageTransactions_HarvestVoucherId" ON be."FrozenStorageTransactions" ("HarvestVoucherId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129041004_LinkHarvestVoucherToFrozenStorageTransaction') THEN
    ALTER TABLE be."FrozenStorageTransactions" ADD CONSTRAINT "FK_FrozenStorageTransactions_HarvestVouchers_HarvestVoucherId" FOREIGN KEY ("HarvestVoucherId") REFERENCES be."HarvestVouchers" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129041004_LinkHarvestVoucherToFrozenStorageTransaction') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261129041004_LinkHarvestVoucherToFrozenStorageTransaction', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129051449_AddRailScheduleRound') THEN
    ALTER TABLE be."CameraRails" ADD "ScheduleRound" character varying(80);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129051449_AddRailScheduleRound') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261129051449_AddRailScheduleRound', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129060708_AddRailRoundClocks') THEN
    ALTER TABLE be."CameraRails" ADD "CurrentStoppedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129060708_AddRailRoundClocks') THEN
    ALTER TABLE be."CameraRails" ADD "LastHomedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129060708_AddRailRoundClocks') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261129060708_AddRailRoundClocks', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129131954_AddRailDeviceLink') THEN
    ALTER TABLE be."RailCaptureRuns" ADD "Reason" character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129131954_AddRailDeviceLink') THEN
    ALTER TABLE be."CameraRails" ADD "CameraDeviceId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129131954_AddRailDeviceLink') THEN
    ALTER TABLE be."CameraRails" ADD "PositionXmm" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129131954_AddRailDeviceLink') THEN
    ALTER TABLE be."CameraRails" ADD "PositionZmm" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129131954_AddRailDeviceLink') THEN
    CREATE INDEX "IX_CameraRails_CameraDeviceId" ON be."CameraRails" ("CameraDeviceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129131954_AddRailDeviceLink') THEN
    ALTER TABLE be."CameraRails" ADD CONSTRAINT "FK_CameraRails_Devices_CameraDeviceId" FOREIGN KEY ("CameraDeviceId") REFERENCES be."Devices" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129131954_AddRailDeviceLink') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261129131954_AddRailDeviceLink', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129171853_AddHarvestLineHarvestedAt') THEN
    ALTER TABLE be."HarvestLines"
        ADD COLUMN IF NOT EXISTS "HarvestedAt" timestamp with time zone NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261129171853_AddHarvestLineHarvestedAt') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261129171853_AddHarvestLineHarvestedAt', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130154905_AddRailSpeedPercentAndHandMode') THEN
    ALTER TABLE be."CameraRails" ADD "MotorsReleased" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130154905_AddRailSpeedPercentAndHandMode') THEN
    ALTER TABLE be."CameraRails" ADD "SpeedPercent" integer NOT NULL DEFAULT 20;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130154905_AddRailSpeedPercentAndHandMode') THEN
    UPDATE be."CameraRails" SET "SpeedPercent" = LEAST(100, GREATEST(1, "SpeedMmPerSec" / 2));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130154905_AddRailSpeedPercentAndHandMode') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261130154905_AddRailSpeedPercentAndHandMode', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130164019_AddRailEnabledAndAreaCode') THEN
    DROP INDEX be."IX_CameraRails_Code";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130164019_AddRailEnabledAndAreaCode') THEN
    DROP INDEX be."IX_CameraRails_FarmingAreaId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130164019_AddRailEnabledAndAreaCode') THEN
    ALTER TABLE be."CameraRails" ADD "IsEnabled" boolean NOT NULL DEFAULT TRUE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130164019_AddRailEnabledAndAreaCode') THEN
    CREATE UNIQUE INDEX "IX_CameraRails_FarmingAreaId_Code" ON be."CameraRails" ("FarmingAreaId", "Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130164019_AddRailEnabledAndAreaCode') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261130164019_AddRailEnabledAndAreaCode', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130171925_AddEmployeeFarmAdministratorOwnership') THEN
    ALTER TABLE be."FarmingAreaAdministrators" DROP CONSTRAINT "FK_FarmingAreaAdministrators_AppUsers_UserId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130171925_AddEmployeeFarmAdministratorOwnership') THEN
    ALTER TABLE be."AppUsers" ADD "OwningFarmAdministratorId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130171925_AddEmployeeFarmAdministratorOwnership') THEN
    CREATE INDEX "IX_AppUsers_OwningFarmAdministratorId" ON be."AppUsers" ("OwningFarmAdministratorId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130171925_AddEmployeeFarmAdministratorOwnership') THEN
    ALTER TABLE be."AppUsers" ADD CONSTRAINT "FK_AppUsers_AppUsers_OwningFarmAdministratorId" FOREIGN KEY ("OwningFarmAdministratorId") REFERENCES be."AppUsers" ("Id");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130171925_AddEmployeeFarmAdministratorOwnership') THEN
    ALTER TABLE be."FarmingAreaAdministrators" ADD CONSTRAINT "FK_FarmingAreaAdministrators_AppUsers_UserId" FOREIGN KEY ("UserId") REFERENCES be."AppUsers" ("Id");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261130171925_AddEmployeeFarmAdministratorOwnership') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261130171925_AddEmployeeFarmAdministratorOwnership', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201030640_AddBoxInspectionAssignments') THEN
    CREATE TABLE be."BoxInspectionAssignments" (
        "Id" uuid NOT NULL,
        "FarmingAreaId" uuid NOT NULL,
        "BoxId" uuid NOT NULL,
        "AssignedToUserId" uuid NOT NULL,
        "AssignedByUserId" uuid NOT NULL,
        "DueAt" timestamp with time zone NOT NULL,
        "Instructions" character varying(500) NOT NULL,
        "Status" character varying(20) NOT NULL,
        "AcceptedAt" timestamp with time zone,
        "CompletedAt" timestamp with time zone,
        "CompletedByUserId" uuid,
        "ResultNote" character varying(500),
        "CancelledAt" timestamp with time zone,
        "CancelledByUserId" uuid,
        "CancelReason" character varying(500),
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_BoxInspectionAssignments" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_BoxInspectionAssignments_Boxes_BoxId" FOREIGN KEY ("BoxId") REFERENCES be."Boxes" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201030640_AddBoxInspectionAssignments') THEN
    CREATE INDEX "IX_BoxInspectionAssignments_AssignedToUserId_Status" ON be."BoxInspectionAssignments" ("AssignedToUserId", "Status");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201030640_AddBoxInspectionAssignments') THEN
    CREATE UNIQUE INDEX "IX_BoxInspectionAssignments_BoxId_AssignedToUserId" ON be."BoxInspectionAssignments" ("BoxId", "AssignedToUserId") WHERE "Status" = 'Assigned';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201030640_AddBoxInspectionAssignments') THEN
    CREATE INDEX "IX_BoxInspectionAssignments_FarmingAreaId_Status" ON be."BoxInspectionAssignments" ("FarmingAreaId", "Status");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201030640_AddBoxInspectionAssignments') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261201030640_AddBoxInspectionAssignments', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201033533_AddRailMoveTarget') THEN
    ALTER TABLE be."CameraRails" ADD "TargetXmm" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201033533_AddRailMoveTarget') THEN
    ALTER TABLE be."CameraRails" ADD "TargetZmm" numeric(8,2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201033533_AddRailMoveTarget') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261201033533_AddRailMoveTarget', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201080439_AddPendingConditionAndMoltingStageToHarvestAssignmentLine') THEN
    ALTER TABLE be."HarvestAssignmentLines" ADD "PendingCondition" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201080439_AddPendingConditionAndMoltingStageToHarvestAssignmentLine') THEN
    ALTER TABLE be."HarvestAssignmentLines" ADD "PendingMoltingStage" character varying(32);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201080439_AddPendingConditionAndMoltingStageToHarvestAssignmentLine') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261201080439_AddPendingConditionAndMoltingStageToHarvestAssignmentLine', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201161718_ReconcileCrabLotInspectionSchema') THEN
    DO $migration$
    DECLARE
        assignment_table regclass;
        report_table regclass;
        schema_phase text;
        target_table regclass;
        expected record;
        actual record;
        actual_definition text;
        actual_count integer;
    BEGIN
        -- Serialize executions of this reconciliation.
        PERFORM pg_advisory_xact_lock(437190, 404);

        -- Fail instead of waiting indefinitely for DDL locks.
        PERFORM set_config('lock_timeout', '5s', true);

        -- Normalize object definitions independently
        -- of the caller's search path.
        PERFORM set_config('search_path', 'pg_catalog', true);

        assignment_table :=
            to_regclass('be."CrabLotInspectionAssignments"');

        report_table :=
            to_regclass('be."CrabLotInspectionReports"');

        IF (assignment_table IS NULL)
            <> (report_table IS NULL)
        THEN
            RAISE EXCEPTION
                'Partial inspection schema detected. Reconciliation aborted.';
        END IF;

        IF assignment_table IS NULL THEN

            --------------------------------------------------
            -- CLEAN DATABASE PATH
            --------------------------------------------------

            CREATE TABLE be."CrabLotInspectionAssignments"
            (
                "Id" uuid NOT NULL,
                "CrabLotId" uuid NOT NULL,
                "FarmingAreaId" uuid NULL,
                "AssignedByUserId" uuid NOT NULL,
                "InspectorUserId" uuid NOT NULL,
                "InspectionMode" character varying(32) NOT NULL,
                "Status" character varying(32) NOT NULL,
                "AssignedAt" timestamp with time zone NOT NULL,
                "Notes" character varying(1000) NULL,
                "ConcurrencyVersion" bigint NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,

                CONSTRAINT "PK_CrabLotInspectionAssignments"
                    PRIMARY KEY ("Id"),

                CONSTRAINT "CK_CrabLotInspectionAssignments_ModeArea"
                    CHECK
                    (
                        (
                            "InspectionMode" = 'SelfInspection'
                            AND "FarmingAreaId" IS NULL
                        )
                        OR
                        (
                            "InspectionMode" = 'StaffInspection'
                            AND "FarmingAreaId" IS NOT NULL
                        )
                    ),

                CONSTRAINT "CK_CrabLotInspectionAssignments_ModeInspector"
                    CHECK
                    (
                        (
                            "InspectionMode" = 'SelfInspection'
                            AND "AssignedByUserId" = "InspectorUserId"
                        )
                        OR
                        (
                            "InspectionMode" = 'StaffInspection'
                            AND "AssignedByUserId" <> "InspectorUserId"
                        )
                    ),

                CONSTRAINT "CK_CrabLotInspectionAssignments_SelfInspectionStatus"
                    CHECK
                    (
                        "InspectionMode" <> 'SelfInspection'
                        OR "Status" = 'Completed'
                    ),

                CONSTRAINT "FK_CrabLotInspectionAssignments_AppUsers_AssignedByUserId"
                    FOREIGN KEY ("AssignedByUserId")
                    REFERENCES be."AppUsers" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_CrabLotInspectionAssignments_AppUsers_InspectorUserId"
                    FOREIGN KEY ("InspectorUserId")
                    REFERENCES be."AppUsers" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_CrabLotInspectionAssignments_CrabLots_CrabLotId"
                    FOREIGN KEY ("CrabLotId")
                    REFERENCES be."CrabLots" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_CrabLotInspectionAssignments_FarmingAreas_FarmingAreaId"
                    FOREIGN KEY ("FarmingAreaId")
                    REFERENCES be."FarmingAreas" ("Id")
                    ON DELETE RESTRICT
            );

            CREATE TABLE be."CrabLotInspectionReports"
            (
                "Id" uuid NOT NULL,
                "InspectionAssignmentId" uuid NOT NULL,
                "InspectorUserId" uuid NOT NULL,
                "RevisionNumber" integer NOT NULL,
                "DeclaredQuantity" integer NOT NULL,
                "DeclaredDeadOnArrival" integer NOT NULL,
                "ActualQuantity" integer NOT NULL,
                "ActualDeadOnArrival" integer NOT NULL,
                "ConditionNotes" character varying(2000) NOT NULL,
                "Result" character varying(16) NOT NULL,
                "RejectionReason" character varying(2000) NULL,
                "EvidenceUrlsJson" text NOT NULL,
                "Status" character varying(32) NOT NULL,
                "InspectedAt" timestamp with time zone NOT NULL,
                "SubmittedAt" timestamp with time zone NOT NULL,
                "ReviewedByUserId" uuid NULL,
                "ReviewedAt" timestamp with time zone NULL,
                "ReviewNotes" character varying(2000) NULL,
                "ConcurrencyVersion" bigint NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,

                CONSTRAINT "PK_CrabLotInspectionReports"
                    PRIMARY KEY ("Id"),

                CONSTRAINT "CK_CrabLotInspectionReports_DeclaredQuantity"
                    CHECK
                    (
                        "DeclaredQuantity" > 0
                        AND "DeclaredDeadOnArrival" >= 0
                        AND "DeclaredDeadOnArrival" <= "DeclaredQuantity"
                    ),

                CONSTRAINT "CK_CrabLotInspectionReports_GoodQuantity"
                    CHECK
                    (
                        "Result" <> 'Good'
                        OR "ActualQuantity" > "ActualDeadOnArrival"
                    ),

                CONSTRAINT "CK_CrabLotInspectionReports_Quantity"
                    CHECK
                    (
                        "ActualQuantity" > 0
                        AND "ActualDeadOnArrival" >= 0
                        AND "ActualDeadOnArrival" <= "ActualQuantity"
                    ),

                CONSTRAINT "CK_CrabLotInspectionReports_RejectionReason"
                    CHECK
                    (
                        "Result" = 'Bad'
                        OR "RejectionReason" IS NULL
                    ),

                CONSTRAINT "CK_CrabLotInspectionReports_Result"
                    CHECK ("Result" IN ('Good', 'Bad')),

                CONSTRAINT "CK_CrabLotInspectionReports_ReviewState"
                    CHECK
                    (
                        (
                            "Status" = 'Submitted'
                            AND "ReviewedByUserId" IS NULL
                            AND "ReviewedAt" IS NULL
                        )
                        OR
                        (
                            "Status" IN ('Accepted', 'ChangesRequested')
                            AND "ReviewedByUserId" IS NOT NULL
                            AND "ReviewedAt" IS NOT NULL
                        )
                    ),

                CONSTRAINT "CK_CrabLotInspectionReports_Revision"
                    CHECK ("RevisionNumber" >= 1),

                CONSTRAINT "CK_CrabLotInspectionReports_Status"
                    CHECK
                    (
                        "Status" IN
                        (
                            'Submitted',
                            'Accepted',
                            'ChangesRequested'
                        )
                    ),

                CONSTRAINT "FK_CrabLotInspectionReports_AppUsers_InspectorUserId"
                    FOREIGN KEY ("InspectorUserId")
                    REFERENCES be."AppUsers" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_CrabLotInspectionReports_AppUsers_ReviewedByUserId"
                    FOREIGN KEY ("ReviewedByUserId")
                    REFERENCES be."AppUsers" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_CrabLotInspectionReports_CrabLotInspectionAssignments_Inspe~"
                    FOREIGN KEY ("InspectionAssignmentId")
                    REFERENCES be."CrabLotInspectionAssignments" ("Id")
                    ON DELETE RESTRICT
            );

            CREATE INDEX
                "IX_CrabLotInspectionAssignments_AssignedByUserId_Status"
            ON be."CrabLotInspectionAssignments"
                ("AssignedByUserId", "Status");

            CREATE UNIQUE INDEX
                "IX_CrabLotInspectionAssignments_CrabLotId"
            ON be."CrabLotInspectionAssignments"
                ("CrabLotId");

            CREATE INDEX
                "IX_CrabLotInspectionAssignments_FarmingAreaId"
            ON be."CrabLotInspectionAssignments"
                ("FarmingAreaId");

            CREATE INDEX
                "IX_CrabLotInspectionAssignments_InspectorUserId_Status"
            ON be."CrabLotInspectionAssignments"
                ("InspectorUserId", "Status");

            CREATE INDEX
                "IX_CrabLotInspectionReports_InspectorUserId_Status"
            ON be."CrabLotInspectionReports"
                ("InspectorUserId", "Status");

            CREATE INDEX
                "IX_CrabLotInspectionReports_ReviewedByUserId"
            ON be."CrabLotInspectionReports"
                ("ReviewedByUserId");

            CREATE UNIQUE INDEX
                "UX_CrabLotInspectionReports_AssignmentRevision"
            ON be."CrabLotInspectionReports"
                ("InspectionAssignmentId", "RevisionNumber");

            CREATE UNIQUE INDEX
                "UX_CrabLotInspectionReports_CurrentReport"
            ON be."CrabLotInspectionReports"
                ("InspectionAssignmentId")
            WHERE "Status" IN ('Submitted', 'Accepted');

            assignment_table :=
                'be."CrabLotInspectionAssignments"'::regclass;

            report_table :=
                'be."CrabLotInspectionReports"'::regclass;

            schema_phase := 'target';

        ELSE

            --------------------------------------------------
            -- HISTORICAL DATABASE PATH
            --------------------------------------------------

            IF EXISTS
            (
                SELECT 1
                FROM pg_class c
                WHERE c.oid IN
                (
                    assignment_table,
                    report_table
                )
                AND c.relkind <> 'r'
            )
            THEN
                RAISE EXCEPTION
                    'Inspection objects must be ordinary tables.';
            END IF;

            LOCK TABLE
                be."CrabLotInspectionAssignments",
                be."CrabLotInspectionReports"
            IN ACCESS EXCLUSIVE MODE;

            schema_phase := 'historical';

        END IF;

        ------------------------------------------------------
        -- COLUMN STRUCTURE VALIDATION
        ------------------------------------------------------

        FOR expected IN
            SELECT *
            FROM
            (
                VALUES
                ('assignment', 'Id', 'uuid', true),
                ('assignment', 'CrabLotId', 'uuid', true),
                ('assignment', 'FarmingAreaId', 'uuid',
                    schema_phase = 'historical'),
                ('assignment', 'AssignedByUserId', 'uuid', true),
                ('assignment', 'InspectorUserId', 'uuid', true),
                ('assignment', 'InspectionMode', 'character varying(32)', true),
                ('assignment', 'Status', 'character varying(32)', true),
                ('assignment', 'AssignedAt', 'timestamp with time zone', true),
                ('assignment', 'Notes', 'character varying(1000)', false),
                ('assignment', 'ConcurrencyVersion', 'bigint', true),
                ('assignment', 'CreatedAt', 'timestamp with time zone', true),
                ('assignment', 'UpdatedAt', 'timestamp with time zone', false),

                ('report', 'Id', 'uuid', true),
                ('report', 'InspectionAssignmentId', 'uuid', true),
                ('report', 'InspectorUserId', 'uuid', true),
                ('report', 'RevisionNumber', 'integer', true),
                ('report', 'DeclaredQuantity', 'integer', true),
                ('report', 'DeclaredDeadOnArrival', 'integer', true),
                ('report', 'ActualQuantity', 'integer', true),
                ('report', 'ActualDeadOnArrival', 'integer', true),
                ('report', 'ConditionNotes', 'character varying(2000)', true),
                ('report', 'Result', 'character varying(16)', true),
                ('report', 'RejectionReason', 'character varying(2000)', false),
                ('report', 'EvidenceUrlsJson', 'text', true),
                ('report', 'Status', 'character varying(32)', true),
                ('report', 'InspectedAt', 'timestamp with time zone', true),
                ('report', 'SubmittedAt', 'timestamp with time zone', true),
                ('report', 'ReviewedByUserId', 'uuid', false),
                ('report', 'ReviewedAt', 'timestamp with time zone', false),
                ('report', 'ReviewNotes', 'character varying(2000)', false),
                ('report', 'ConcurrencyVersion', 'bigint', true),
                ('report', 'CreatedAt', 'timestamp with time zone', true),
                ('report', 'UpdatedAt', 'timestamp with time zone', false)
            )
            AS v
            (
                table_kind,
                column_name,
                column_type,
                not_null
            )
        LOOP
            target_table :=
                CASE expected.table_kind
                    WHEN 'assignment' THEN assignment_table
                    ELSE report_table
                END;

            SELECT
                format_type(a.atttypid, a.atttypmod)
                    AS column_type,
                a.attnotnull AS not_null,
                a.atthasdef AS has_default,
                a.attidentity AS identity_kind,
                a.attgenerated AS generated_kind
            INTO actual
            FROM pg_attribute a
            WHERE a.attrelid = target_table
                AND a.attname = expected.column_name
                AND a.attnum > 0
                AND NOT a.attisdropped;

            IF NOT FOUND
                OR actual.column_type
                    IS DISTINCT FROM expected.column_type
                OR actual.not_null
                    IS DISTINCT FROM expected.not_null
                OR actual.has_default
                OR actual.identity_kind <> ''
                OR actual.generated_kind <> ''
            THEN
                RAISE EXCEPTION
                    'Unexpected column definition: %.%',
                    target_table,
                    expected.column_name;
            END IF;
        END LOOP;

        SELECT COUNT(*)
        INTO actual_count
        FROM pg_attribute
        WHERE attrelid = assignment_table
            AND attnum > 0
            AND NOT attisdropped;

        IF actual_count <> 12 THEN
            RAISE EXCEPTION
                'Unexpected inspection assignment column count.';
        END IF;

        SELECT COUNT(*)
        INTO actual_count
        FROM pg_attribute
        WHERE attrelid = report_table
            AND attnum > 0
            AND NOT attisdropped;

        IF actual_count <> 21 THEN
            RAISE EXCEPTION
                'Unexpected inspection report column count.';
        END IF;

        ------------------------------------------------------
        -- PRIMARY AND FOREIGN KEY VALIDATION
        ------------------------------------------------------

        FOR expected IN
            SELECT *
            FROM
            (
                VALUES
                (
                    'assignment',
                    'PK_CrabLotInspectionAssignments',
                    'p',
                    'PRIMARY KEY ("Id")'
                ),
                (
                    'assignment',
                    'FK_CrabLotInspectionAssignments_AppUsers_AssignedByUserId',
                    'f',
                    'FOREIGN KEY ("AssignedByUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                ),
                (
                    'assignment',
                    'FK_CrabLotInspectionAssignments_AppUsers_InspectorUserId',
                    'f',
                    'FOREIGN KEY ("InspectorUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                ),
                (
                    'assignment',
                    'FK_CrabLotInspectionAssignments_CrabLots_CrabLotId',
                    'f',
                    'FOREIGN KEY ("CrabLotId") REFERENCES be."CrabLots"("Id") ON DELETE RESTRICT'
                ),
                (
                    'assignment',
                    'FK_CrabLotInspectionAssignments_FarmingAreas_FarmingAreaId',
                    'f',
                    'FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas"("Id") ON DELETE RESTRICT'
                ),
                (
                    'report',
                    'PK_CrabLotInspectionReports',
                    'p',
                    'PRIMARY KEY ("Id")'
                ),
                (
                    'report',
                    'FK_CrabLotInspectionReports_AppUsers_InspectorUserId',
                    'f',
                    'FOREIGN KEY ("InspectorUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                ),
                (
                    'report',
                    'FK_CrabLotInspectionReports_AppUsers_ReviewedByUserId',
                    'f',
                    'FOREIGN KEY ("ReviewedByUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                ),
                (
                    'report',
                    'FK_CrabLotInspectionReports_CrabLotInspectionAssignments_Inspe~',
                    'f',
                    'FOREIGN KEY ("InspectionAssignmentId") REFERENCES be."CrabLotInspectionAssignments"("Id") ON DELETE RESTRICT'
                )
            )
            AS v
            (
                table_kind,
                constraint_name,
                constraint_type,
                definition
            )
        LOOP
            target_table :=
                CASE expected.table_kind
                    WHEN 'assignment' THEN assignment_table
                    ELSE report_table
                END;

            SELECT
                c.contype::text AS constraint_type,
                c.convalidated AS validated,
                c.condeferrable AS deferrable,
                pg_get_constraintdef(c.oid, true) AS definition
            INTO actual
            FROM pg_constraint c
            WHERE c.conrelid = target_table
                AND c.conname = expected.constraint_name;

            IF NOT FOUND
                OR actual.constraint_type
                    IS DISTINCT FROM expected.constraint_type
                OR NOT actual.validated
                OR actual.deferrable
                OR actual.definition
                    IS DISTINCT FROM expected.definition
            THEN
                RAISE EXCEPTION
                    'Unexpected key definition: %',
                    expected.constraint_name;
            END IF;
        END LOOP;

        ------------------------------------------------------
        -- INDEX VALIDATION
        ------------------------------------------------------

        FOR expected IN
            SELECT *
            FROM
            (
                VALUES
                (
                    'assignment',
                    'PK_CrabLotInspectionAssignments',
                    true,
                    true,
                    'CREATE UNIQUE INDEX "PK_CrabLotInspectionAssignments" ON be."CrabLotInspectionAssignments" USING btree ("Id")'
                ),
                (
                    'assignment',
                    'IX_CrabLotInspectionAssignments_AssignedByUserId_Status',
                    false,
                    false,
                    'CREATE INDEX "IX_CrabLotInspectionAssignments_AssignedByUserId_Status" ON be."CrabLotInspectionAssignments" USING btree ("AssignedByUserId", "Status")'
                ),
                (
                    'assignment',
                    'IX_CrabLotInspectionAssignments_CrabLotId',
                    true,
                    false,
                    'CREATE UNIQUE INDEX "IX_CrabLotInspectionAssignments_CrabLotId" ON be."CrabLotInspectionAssignments" USING btree ("CrabLotId")'
                ),
                (
                    'assignment',
                    'IX_CrabLotInspectionAssignments_FarmingAreaId',
                    false,
                    false,
                    'CREATE INDEX "IX_CrabLotInspectionAssignments_FarmingAreaId" ON be."CrabLotInspectionAssignments" USING btree ("FarmingAreaId")'
                ),
                (
                    'assignment',
                    'IX_CrabLotInspectionAssignments_InspectorUserId_Status',
                    false,
                    false,
                    'CREATE INDEX "IX_CrabLotInspectionAssignments_InspectorUserId_Status" ON be."CrabLotInspectionAssignments" USING btree ("InspectorUserId", "Status")'
                ),
                (
                    'report',
                    'PK_CrabLotInspectionReports',
                    true,
                    true,
                    'CREATE UNIQUE INDEX "PK_CrabLotInspectionReports" ON be."CrabLotInspectionReports" USING btree ("Id")'
                ),
                (
                    'report',
                    'IX_CrabLotInspectionReports_InspectorUserId_Status',
                    false,
                    false,
                    'CREATE INDEX "IX_CrabLotInspectionReports_InspectorUserId_Status" ON be."CrabLotInspectionReports" USING btree ("InspectorUserId", "Status")'
                ),
                (
                    'report',
                    'IX_CrabLotInspectionReports_ReviewedByUserId',
                    false,
                    false,
                    'CREATE INDEX "IX_CrabLotInspectionReports_ReviewedByUserId" ON be."CrabLotInspectionReports" USING btree ("ReviewedByUserId")'
                ),
                (
                    'report',
                    'UX_CrabLotInspectionReports_AssignmentRevision',
                    true,
                    false,
                    'CREATE UNIQUE INDEX "UX_CrabLotInspectionReports_AssignmentRevision" ON be."CrabLotInspectionReports" USING btree ("InspectionAssignmentId", "RevisionNumber")'
                ),
                (
                    'report',
                    'UX_CrabLotInspectionReports_CurrentReport',
                    true,
                    false,
                    $definition$CREATE UNIQUE INDEX "UX_CrabLotInspectionReports_CurrentReport" ON be."CrabLotInspectionReports" USING btree ("InspectionAssignmentId") WHERE (("Status")::text = ANY ((ARRAY['Submitted'::character varying, 'Accepted'::character varying])::text[]))$definition$
                )
            )
            AS v
            (
                table_kind,
                index_name,
                is_unique,
                is_primary,
                definition
            )
        LOOP
            target_table :=
                CASE expected.table_kind
                    WHEN 'assignment' THEN assignment_table
                    ELSE report_table
                END;

            SELECT
                i.indisunique AS is_unique,
                i.indisprimary AS is_primary,
                i.indisvalid AS is_valid,
                i.indisready AS is_ready,
                i.indislive AS is_live,
                pg_get_indexdef(i.indexrelid) AS definition
            INTO actual
            FROM pg_index i
            JOIN pg_class index_class
                ON index_class.oid = i.indexrelid
            WHERE i.indrelid = target_table
                AND index_class.relname = expected.index_name;

            IF NOT FOUND
                OR actual.is_unique
                    IS DISTINCT FROM expected.is_unique
                OR actual.is_primary
                    IS DISTINCT FROM expected.is_primary
                OR NOT actual.is_valid
                OR NOT actual.is_ready
                OR NOT actual.is_live
                OR actual.definition
                    IS DISTINCT FROM expected.definition
            THEN
                RAISE EXCEPTION
                    'Unexpected inspection index definition: %',
                    expected.index_name;
            END IF;
        END LOOP;

        IF
        (
            SELECT COUNT(*)
            FROM pg_index
            WHERE indrelid = assignment_table
        ) <> 5
        OR
        (
            SELECT COUNT(*)
            FROM pg_index
            WHERE indrelid = report_table
        ) <> 5
        THEN
            RAISE EXCEPTION
                'Unexpected inspection index inventory.';
        END IF;

        ------------------------------------------------------
        -- COMMON CHECK CONSTRAINT VALIDATION
        ------------------------------------------------------

        FOR expected IN
            SELECT *
            FROM
            (
                VALUES
                (
                    'assignment',
                    'CK_CrabLotInspectionAssignments_ModeInspector',
                    $definition$CHECK ("InspectionMode"::text = 'SelfInspection'::text AND "AssignedByUserId" = "InspectorUserId" OR "InspectionMode"::text = 'StaffInspection'::text AND "AssignedByUserId" <> "InspectorUserId")$definition$
                ),
                (
                    'report',
                    'CK_CrabLotInspectionReports_DeclaredQuantity',
                    $definition$CHECK ("DeclaredQuantity" > 0 AND "DeclaredDeadOnArrival" >= 0 AND "DeclaredDeadOnArrival" <= "DeclaredQuantity")$definition$
                ),
                (
                    'report',
                    'CK_CrabLotInspectionReports_GoodQuantity',
                    $definition$CHECK ("Result"::text <> 'Good'::text OR "ActualQuantity" > "ActualDeadOnArrival")$definition$
                ),
                (
                    'report',
                    'CK_CrabLotInspectionReports_Result',
                    $definition$CHECK ("Result"::text = ANY (ARRAY['Good'::character varying, 'Bad'::character varying]::text[]))$definition$
                ),
                (
                    'report',
                    'CK_CrabLotInspectionReports_ReviewState',
                    $definition$CHECK ("Status"::text = 'Submitted'::text AND "ReviewedByUserId" IS NULL AND "ReviewedAt" IS NULL OR ("Status"::text = ANY (ARRAY['Accepted'::character varying, 'ChangesRequested'::character varying]::text[])) AND "ReviewedByUserId" IS NOT NULL AND "ReviewedAt" IS NOT NULL)$definition$
                ),
                (
                    'report',
                    'CK_CrabLotInspectionReports_Revision',
                    $definition$CHECK ("RevisionNumber" >= 1)$definition$
                ),
                (
                    'report',
                    'CK_CrabLotInspectionReports_Status',
                    $definition$CHECK ("Status"::text = ANY (ARRAY['Submitted'::character varying, 'Accepted'::character varying, 'ChangesRequested'::character varying]::text[]))$definition$
                )
            )
            AS v
            (
                table_kind,
                constraint_name,
                definition
            )
        LOOP
            target_table :=
                CASE expected.table_kind
                    WHEN 'assignment' THEN assignment_table
                    ELSE report_table
                END;

            SELECT
                pg_get_constraintdef(c.oid, true)
            INTO actual_definition
            FROM pg_constraint c
            WHERE c.conrelid = target_table
                AND c.conname = expected.constraint_name
                AND c.contype = 'c'
                AND c.convalidated
                AND NOT c.connoinherit;

            IF NOT FOUND
                OR actual_definition
                    IS DISTINCT FROM expected.definition
            THEN
                RAISE EXCEPTION
                    'Unexpected inspection check constraint: %',
                    expected.constraint_name;
            END IF;
        END LOOP;

        ------------------------------------------------------
        -- HISTORICAL SCHEMA RECONCILIATION
        ------------------------------------------------------

        IF schema_phase = 'historical' THEN

            IF
            (
                SELECT COUNT(*)
                FROM pg_constraint
                WHERE conrelid = assignment_table
                AND contype <> 'n'
            ) <> 6
            OR
            (
                SELECT COUNT(*)
                FROM pg_constraint
                WHERE conrelid = report_table
                AND contype <> 'n'
            ) <> 12
            THEN
                RAISE EXCEPTION
                    'Unexpected historical constraint inventory.';
            END IF;

            SELECT pg_get_constraintdef(c.oid, true)
            INTO actual_definition
            FROM pg_constraint c
            WHERE c.conrelid = report_table
                AND c.conname =
                    'CK_CrabLotInspectionReports_Quantity'
                AND c.contype = 'c'
                AND c.convalidated
                AND NOT c.connoinherit;

            IF NOT FOUND
                OR actual_definition IS DISTINCT FROM
                    $definition$CHECK ("ActualQuantity" >= 0 AND "ActualDeadOnArrival" >= 0 AND "ActualDeadOnArrival" <= "ActualQuantity")$definition$
            THEN
                RAISE EXCEPTION
                    'Unexpected historical Quantity constraint.';
            END IF;

            SELECT pg_get_constraintdef(c.oid, true)
            INTO actual_definition
            FROM pg_constraint c
            WHERE c.conrelid = report_table
                AND c.conname =
                    'CK_CrabLotInspectionReports_RejectionReason'
                AND c.contype = 'c'
                AND c.convalidated
                AND NOT c.connoinherit;

            IF NOT FOUND
                OR actual_definition IS DISTINCT FROM
                    $definition$CHECK ("Result"::text <> 'Bad'::text OR "RejectionReason" IS NOT NULL AND length(btrim("RejectionReason"::text)) > 0)$definition$
            THEN
                RAISE EXCEPTION
                    'Unexpected historical RejectionReason constraint.';
            END IF;

            -- Historical data is not rewritten automatically.
            IF EXISTS
            (
                SELECT 1
                FROM be."CrabLotInspectionAssignments"
                WHERE
                    (
                        "InspectionMode" = 'SelfInspection'
                        AND
                        (
                            "FarmingAreaId" IS NOT NULL
                            OR "Status" <> 'Completed'
                        )
                    )
                    OR
                    (
                        "InspectionMode" = 'StaffInspection'
                        AND
                        (
                            "FarmingAreaId" IS NULL
                            OR "Status" NOT IN
                                ('Assigned', 'Completed')
                        )
                    )
            )
            THEN
                RAISE EXCEPTION
                    'Historical assignments require manual compatibility review.';
            END IF;

            IF EXISTS
            (
                SELECT 1
                FROM be."CrabLotInspectionReports"
                WHERE "ActualQuantity" <= 0
                    OR
                    (
                        "Result" = 'Good'
                        AND "RejectionReason" IS NOT NULL
                    )
            )
            THEN
                RAISE EXCEPTION
                    'Historical reports violate target inspection rules.';
            END IF;

            -- Change 01: Whole-lot Manager self-inspection
            -- does not require a single farming area.
            ALTER TABLE be."CrabLotInspectionAssignments"
                ALTER COLUMN "FarmingAreaId"
                DROP NOT NULL;

            -- Change 02: Preserve required staff area scope.
            ALTER TABLE be."CrabLotInspectionAssignments"
                ADD CONSTRAINT
                    "CK_CrabLotInspectionAssignments_ModeArea"
                CHECK
                (
                    (
                        "InspectionMode" = 'SelfInspection'
                        AND "FarmingAreaId" IS NULL
                    )
                    OR
                    (
                        "InspectionMode" = 'StaffInspection'
                        AND "FarmingAreaId" IS NOT NULL
                    )
                );

            -- Change 03: Direct Manager self-inspection
            -- assignments are completed immediately.
            ALTER TABLE be."CrabLotInspectionAssignments"
                ADD CONSTRAINT
                    "CK_CrabLotInspectionAssignments_SelfInspectionStatus"
                CHECK
                (
                    "InspectionMode" <> 'SelfInspection'
                    OR "Status" = 'Completed'
                );

            -- Change 04: Require a positive actual quantity.
            ALTER TABLE be."CrabLotInspectionReports"
                DROP CONSTRAINT
                    "CK_CrabLotInspectionReports_Quantity",
                ADD CONSTRAINT
                    "CK_CrabLotInspectionReports_Quantity"
                CHECK
                (
                    "ActualQuantity" > 0
                    AND "ActualDeadOnArrival" >= 0
                    AND "ActualDeadOnArrival" <= "ActualQuantity"
                );

            -- Change 05: Bad rejection reason is optional;
            -- Good reports must not have a rejection reason.
            ALTER TABLE be."CrabLotInspectionReports"
                DROP CONSTRAINT
                    "CK_CrabLotInspectionReports_RejectionReason",
                ADD CONSTRAINT
                    "CK_CrabLotInspectionReports_RejectionReason"
                CHECK
                (
                    "Result" = 'Bad'
                    OR "RejectionReason" IS NULL
                );

        END IF;

        ------------------------------------------------------
        -- FINAL TARGET VALIDATION
        ------------------------------------------------------

        IF NOT EXISTS
        (
            SELECT 1
            FROM pg_attribute a
            WHERE a.attrelid = assignment_table
                AND a.attname = 'FarmingAreaId'
                AND a.attnum > 0
                AND NOT a.attisdropped
                AND NOT a.attnotnull
        )
        THEN
            RAISE EXCEPTION
                'Target FarmingAreaId must be nullable.';
        END IF;

        FOR expected IN
            SELECT *
            FROM
            (
                VALUES
                (
                    'assignment',
                    'CK_CrabLotInspectionAssignments_ModeArea',
                    $definition$CHECK ("InspectionMode"::text = 'SelfInspection'::text AND "FarmingAreaId" IS NULL OR "InspectionMode"::text = 'StaffInspection'::text AND "FarmingAreaId" IS NOT NULL)$definition$
                ),
                (
                    'assignment',
                    'CK_CrabLotInspectionAssignments_SelfInspectionStatus',
                    $definition$CHECK ("InspectionMode"::text <> 'SelfInspection'::text OR "Status"::text = 'Completed'::text)$definition$
                ),
                (
                    'report',
                    'CK_CrabLotInspectionReports_Quantity',
                    $definition$CHECK ("ActualQuantity" > 0 AND "ActualDeadOnArrival" >= 0 AND "ActualDeadOnArrival" <= "ActualQuantity")$definition$
                ),
                (
                    'report',
                    'CK_CrabLotInspectionReports_RejectionReason',
                    $definition$CHECK ("Result"::text = 'Bad'::text OR "RejectionReason" IS NULL)$definition$
                )
            )
            AS v
            (
                table_kind,
                constraint_name,
                definition
            )
        LOOP
            target_table :=
                CASE expected.table_kind
                    WHEN 'assignment' THEN assignment_table
                    ELSE report_table
                END;

            SELECT
                pg_get_constraintdef(c.oid, true)
            INTO actual_definition
            FROM pg_constraint c
            WHERE c.conrelid = target_table
                AND c.conname = expected.constraint_name
                AND c.contype = 'c'
                AND c.convalidated
                AND NOT c.connoinherit;

            IF NOT FOUND
                OR actual_definition
                    IS DISTINCT FROM expected.definition
            THEN
                RAISE EXCEPTION
                    'Target constraint verification failed: %',
                    expected.constraint_name;
            END IF;
        END LOOP;

        -- 2026-12-02 13:00 (+07): các câu đếm ràng buộc bỏ qua NOT NULL
        -- (contype 'n'), vì PostgreSQL 18 lưu cả NOT NULL trong pg_constraint.
        IF
        (
            SELECT COUNT(*)
            FROM pg_constraint
            WHERE conrelid = assignment_table
            AND contype <> 'n'
        ) <> 8
        OR
        (
            SELECT COUNT(*)
            FROM pg_constraint
            WHERE conrelid = report_table
            AND contype <> 'n'
        ) <> 12
        THEN
            RAISE EXCEPTION
                'Unexpected target inspection constraint inventory.';
        END IF;

        IF EXISTS
        (
            SELECT 1
            FROM pg_constraint c
            WHERE c.conrelid IN
            (
                assignment_table,
                report_table
            )
            AND NOT c.convalidated
        )
        THEN
            RAISE EXCEPTION
                'Unvalidated target inspection constraints.';
        END IF;

    END;
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261201161718_ReconcileCrabLotInspectionSchema') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261201161718_ReconcileCrabLotInspectionSchema', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202103129_ReconcileCrabLotStockingAssignmentSchema') THEN
    DO $migration$
    DECLARE
        stocking_table regclass;
        reference_table regclass;
        expected record;
        actual record;
        actual_count integer;
        expected_definition text;
        actual_definition text;
    BEGIN
        --------------------------------------------------
        -- TRANSACTION COORDINATION
        --------------------------------------------------

        PERFORM set_config(
            'lock_timeout',
            '5s',
            true);

        PERFORM pg_advisory_xact_lock(
            437190,
            606);

        PERFORM set_config(
            'search_path',
            'pg_catalog',
            true);

        stocking_table :=
            to_regclass(
                'be."CrabLotStockingAssignments"');

        --------------------------------------------------
        -- FRESH DATABASE PATH
        --------------------------------------------------

        IF stocking_table IS NULL THEN

            CREATE TABLE be."CrabLotStockingAssignments"
            (
                "Id" uuid NOT NULL,
                "CrabLotId" uuid NOT NULL,
                "InspectionReportId" uuid NOT NULL,
                "FarmingAreaId" uuid NOT NULL,
                "AssignedByUserId" uuid NOT NULL,
                "AssignedStaffUserId" uuid NOT NULL,
                "TargetQuantity" integer NOT NULL,
                "Status" character varying(32) NOT NULL,
                "AssignedAt" timestamp with time zone NOT NULL,
                "StartedAt" timestamp with time zone NULL,
                "Notes" character varying(1000) NULL,
                "ConcurrencyVersion" bigint NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NULL,

                CONSTRAINT "PK_CrabLotStockingAssignments"
                    PRIMARY KEY ("Id"),

                CONSTRAINT "CK_CrabLotStockingAssignments_ManagerStaff"
                    CHECK
                    (
                        "AssignedByUserId"
                            <> "AssignedStaffUserId"
                    ),

                CONSTRAINT "CK_CrabLotStockingAssignments_StartTime"
                    CHECK
                    (
                        "StartedAt" IS NULL
                        OR "StartedAt" >= "AssignedAt"
                    ),

                CONSTRAINT "CK_CrabLotStockingAssignments_StartedState"
                    CHECK
                    (
                        (
                            "Status" = 'Assigned'
                            AND "StartedAt" IS NULL
                        )
                        OR
                        (
                            "Status" IN
                            (
                                'InProgress',
                                'SummarySubmitted',
                                'Completed'
                            )
                            AND "StartedAt" IS NOT NULL
                        )
                    ),

                CONSTRAINT "CK_CrabLotStockingAssignments_Status"
                    CHECK
                    (
                        "Status" IN
                        (
                            'Assigned',
                            'InProgress',
                            'SummarySubmitted',
                            'Completed'
                        )
                    ),

                CONSTRAINT "CK_CrabLotStockingAssignments_TargetQuantity"
                    CHECK ("TargetQuantity" > 0),

                CONSTRAINT "FK_CrabLotStockingAssignments_AppUsers_AssignedByUserId"
                    FOREIGN KEY ("AssignedByUserId")
                    REFERENCES be."AppUsers" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_CrabLotStockingAssignments_AppUsers_AssignedStaffUserId"
                    FOREIGN KEY ("AssignedStaffUserId")
                    REFERENCES be."AppUsers" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_CrabLotStockingAssignments_CrabLotInspectionReports_Inspect~"
                    FOREIGN KEY ("InspectionReportId")
                    REFERENCES be."CrabLotInspectionReports" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_CrabLotStockingAssignments_CrabLots_CrabLotId"
                    FOREIGN KEY ("CrabLotId")
                    REFERENCES be."CrabLots" ("Id")
                    ON DELETE RESTRICT,

                CONSTRAINT "FK_CrabLotStockingAssignments_FarmingAreas_FarmingAreaId"
                    FOREIGN KEY ("FarmingAreaId")
                    REFERENCES be."FarmingAreas" ("Id")
                    ON DELETE RESTRICT
            );

            CREATE INDEX
                "IX_CrabLotStockingAssignments_AssignedByUserId_Status"
            ON be."CrabLotStockingAssignments"
                ("AssignedByUserId", "Status");

            CREATE INDEX
                "IX_CrabLotStockingAssignments_AssignedStaffUserId_Status"
            ON be."CrabLotStockingAssignments"
                ("AssignedStaffUserId", "Status");

            CREATE INDEX
                "IX_CrabLotStockingAssignments_FarmingAreaId"
            ON be."CrabLotStockingAssignments"
                ("FarmingAreaId");

            CREATE INDEX
                "IX_CrabLotStockingAssignments_InspectionReportId"
            ON be."CrabLotStockingAssignments"
                ("InspectionReportId");

            CREATE UNIQUE INDEX
                "UX_CrabLotStockingAssignments_CrabLotId"
            ON be."CrabLotStockingAssignments"
                ("CrabLotId");

            stocking_table :=
                'be."CrabLotStockingAssignments"'::regclass;

        ELSE

            --------------------------------------------------
            -- EXISTING DATABASE PATH
            --------------------------------------------------

            IF NOT EXISTS
            (
                SELECT 1
                FROM pg_class c
                WHERE c.oid = stocking_table
                    AND c.relkind = 'r'
                    AND c.relpersistence = 'p'
                    AND NOT c.relispartition
            )
            THEN
                RAISE EXCEPTION
                    'The stocking assignment object must be an ordinary permanent table.';
            END IF;

            LOCK TABLE
                be."CrabLotStockingAssignments"
            IN ACCESS EXCLUSIVE MODE;

        END IF;

        --------------------------------------------------
        -- COLUMN STRUCTURE VALIDATION
        --------------------------------------------------

        FOR expected IN
            SELECT *
            FROM
            (
                VALUES
                ('Id', 'uuid', true),
                ('CrabLotId', 'uuid', true),
                ('InspectionReportId', 'uuid', true),
                ('FarmingAreaId', 'uuid', true),
                ('AssignedByUserId', 'uuid', true),
                ('AssignedStaffUserId', 'uuid', true),
                ('TargetQuantity', 'integer', true),
                ('Status', 'character varying(32)', true),
                ('AssignedAt', 'timestamp with time zone', true),
                ('StartedAt', 'timestamp with time zone', false),
                ('Notes', 'character varying(1000)', false),
                ('ConcurrencyVersion', 'bigint', true),
                ('CreatedAt', 'timestamp with time zone', true),
                ('UpdatedAt', 'timestamp with time zone', false)
            )
            AS v
            (
                column_name,
                column_type,
                not_null
            )
        LOOP

            SELECT
                format_type(
                    a.atttypid,
                    a.atttypmod)
                    AS column_type,
                a.attnotnull AS not_null,
                a.atthasdef AS has_default,
                a.attidentity AS identity_kind,
                a.attgenerated AS generated_kind
            INTO actual
            FROM pg_attribute a
            WHERE a.attrelid = stocking_table
                AND a.attname = expected.column_name
                AND a.attnum > 0
                AND NOT a.attisdropped;

            IF NOT FOUND
                OR actual.column_type
                    IS DISTINCT FROM expected.column_type
                OR actual.not_null
                    IS DISTINCT FROM expected.not_null
                OR actual.has_default
                OR actual.identity_kind <> ''
                OR actual.generated_kind <> ''
            THEN

                RAISE EXCEPTION
                    'Unexpected stocking assignment column definition: %',
                    expected.column_name;

            END IF;

        END LOOP;

        SELECT COUNT(*)
        INTO actual_count
        FROM pg_attribute
        WHERE attrelid = stocking_table
            AND attnum > 0
            AND NOT attisdropped;

        IF actual_count <> 14 THEN

            RAISE EXCEPTION
                'Unexpected stocking assignment column count: %',
                actual_count;

        END IF;

        --------------------------------------------------
        -- PRIMARY AND FOREIGN KEY VALIDATION
        --------------------------------------------------

        FOR expected IN
            SELECT *
            FROM
            (
                VALUES
                (
                    'PK_CrabLotStockingAssignments',
                    'p',
                    'PRIMARY KEY ("Id")'
                ),
                (
                    'FK_CrabLotStockingAssignments_AppUsers_AssignedByUserId',
                    'f',
                    'FOREIGN KEY ("AssignedByUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                ),
                (
                    'FK_CrabLotStockingAssignments_AppUsers_AssignedStaffUserId',
                    'f',
                    'FOREIGN KEY ("AssignedStaffUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                ),
                (
                    'FK_CrabLotStockingAssignments_CrabLotInspectionReports_Inspect~',
                    'f',
                    'FOREIGN KEY ("InspectionReportId") REFERENCES be."CrabLotInspectionReports"("Id") ON DELETE RESTRICT'
                ),
                (
                    'FK_CrabLotStockingAssignments_CrabLots_CrabLotId',
                    'f',
                    'FOREIGN KEY ("CrabLotId") REFERENCES be."CrabLots"("Id") ON DELETE RESTRICT'
                ),
                (
                    'FK_CrabLotStockingAssignments_FarmingAreas_FarmingAreaId',
                    'f',
                    'FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas"("Id") ON DELETE RESTRICT'
                )
            )
            AS v
            (
                constraint_name,
                constraint_type,
                definition
            )
        LOOP

            SELECT
                c.contype::text AS constraint_type,
                c.convalidated AS validated,
                c.condeferrable AS deferrable,
                pg_get_constraintdef(
                    c.oid,
                    true)
                    AS definition
            INTO actual
            FROM pg_constraint c
            WHERE c.conrelid = stocking_table
                AND c.conname =
                    expected.constraint_name;

            IF NOT FOUND
                OR actual.constraint_type
                    IS DISTINCT FROM expected.constraint_type
                OR NOT actual.validated
                OR actual.deferrable
                OR actual.definition
                    IS DISTINCT FROM expected.definition
            THEN

                RAISE EXCEPTION
                    'Unexpected stocking assignment key definition: %',
                    expected.constraint_name;

            END IF;

        END LOOP;

        --------------------------------------------------
        -- CHECK CONSTRAINT REFERENCE MODEL
        --------------------------------------------------

        CREATE TEMP TABLE
            "__Wf01StockingAssignmentSchemaReference"
        (
            "AssignedByUserId" uuid NOT NULL,
            "AssignedStaffUserId" uuid NOT NULL,
            "Status" character varying(32) NOT NULL,
            "AssignedAt" timestamp with time zone NOT NULL,
            "StartedAt" timestamp with time zone NULL,
            "TargetQuantity" integer NOT NULL,

            CONSTRAINT "CK_CrabLotStockingAssignments_ManagerStaff"
                CHECK
                (
                    "AssignedByUserId"
                        <> "AssignedStaffUserId"
                ),

            CONSTRAINT "CK_CrabLotStockingAssignments_StartTime"
                CHECK
                (
                    "StartedAt" IS NULL
                    OR "StartedAt" >= "AssignedAt"
                ),

            CONSTRAINT "CK_CrabLotStockingAssignments_StartedState"
                CHECK
                (
                    (
                        "Status" = 'Assigned'
                        AND "StartedAt" IS NULL
                    )
                    OR
                    (
                        "Status" IN
                        (
                            'InProgress',
                            'SummarySubmitted',
                            'Completed'
                        )
                        AND "StartedAt" IS NOT NULL
                    )
                ),

            CONSTRAINT "CK_CrabLotStockingAssignments_Status"
                CHECK
                (
                    "Status" IN
                    (
                        'Assigned',
                        'InProgress',
                        'SummarySubmitted',
                        'Completed'
                    )
                ),

            CONSTRAINT "CK_CrabLotStockingAssignments_TargetQuantity"
                CHECK ("TargetQuantity" > 0)
        )
        ON COMMIT DROP;

        reference_table :=
            'pg_temp."__Wf01StockingAssignmentSchemaReference"'
                ::regclass;

        --------------------------------------------------
        -- CHECK CONSTRAINT VALIDATION
        --------------------------------------------------

        FOR expected IN
            SELECT c.conname AS constraint_name
            FROM pg_constraint c
            WHERE c.conrelid = reference_table
                AND c.contype = 'c'
        LOOP

            SELECT pg_get_constraintdef(
                c.oid,
                true)
            INTO expected_definition
            FROM pg_constraint c
            WHERE c.conrelid = reference_table
                AND c.conname =
                    expected.constraint_name
                AND c.contype = 'c';

            SELECT pg_get_constraintdef(
                c.oid,
                true)
            INTO actual_definition
            FROM pg_constraint c
            WHERE c.conrelid = stocking_table
                AND c.conname =
                    expected.constraint_name
                AND c.contype = 'c'
                AND c.convalidated
                AND NOT c.connoinherit;

            IF NOT FOUND
                OR actual_definition
                    IS DISTINCT FROM expected_definition
            THEN

                RAISE EXCEPTION
                    'Unexpected stocking assignment check constraint: %',
                    expected.constraint_name;

            END IF;

        END LOOP;

        --------------------------------------------------
        -- CONSTRAINT INVENTORY VALIDATION
        --
        -- PostgreSQL 18 stores NOT NULL constraints
        -- in pg_constraint. Exclude contype 'n'.
        --------------------------------------------------

        SELECT COUNT(*)
        INTO actual_count
        FROM pg_constraint c
        WHERE c.conrelid = stocking_table
            AND c.contype <> 'n';

        IF actual_count <> 11 THEN

            RAISE EXCEPTION
                'Unexpected stocking assignment constraint count: %',
                actual_count;

        END IF;

        IF EXISTS
        (
            SELECT 1
            FROM pg_constraint c
            WHERE c.conrelid = stocking_table
                AND NOT c.convalidated
        )
        THEN

            RAISE EXCEPTION
                'Unvalidated stocking assignment constraints detected.';

        END IF;

        --------------------------------------------------
        -- INDEX VALIDATION
        --------------------------------------------------

        FOR expected IN
            SELECT *
            FROM
            (
                VALUES
                (
                    'PK_CrabLotStockingAssignments',
                    true,
                    true,
                    'CREATE UNIQUE INDEX "PK_CrabLotStockingAssignments" ON be."CrabLotStockingAssignments" USING btree ("Id")'
                ),
                (
                    'IX_CrabLotStockingAssignments_AssignedByUserId_Status',
                    false,
                    false,
                    'CREATE INDEX "IX_CrabLotStockingAssignments_AssignedByUserId_Status" ON be."CrabLotStockingAssignments" USING btree ("AssignedByUserId", "Status")'
                ),
                (
                    'IX_CrabLotStockingAssignments_AssignedStaffUserId_Status',
                    false,
                    false,
                    'CREATE INDEX "IX_CrabLotStockingAssignments_AssignedStaffUserId_Status" ON be."CrabLotStockingAssignments" USING btree ("AssignedStaffUserId", "Status")'
                ),
                (
                    'IX_CrabLotStockingAssignments_FarmingAreaId',
                    false,
                    false,
                    'CREATE INDEX "IX_CrabLotStockingAssignments_FarmingAreaId" ON be."CrabLotStockingAssignments" USING btree ("FarmingAreaId")'
                ),
                (
                    'IX_CrabLotStockingAssignments_InspectionReportId',
                    false,
                    false,
                    'CREATE INDEX "IX_CrabLotStockingAssignments_InspectionReportId" ON be."CrabLotStockingAssignments" USING btree ("InspectionReportId")'
                ),
                (
                    'UX_CrabLotStockingAssignments_CrabLotId',
                    true,
                    false,
                    'CREATE UNIQUE INDEX "UX_CrabLotStockingAssignments_CrabLotId" ON be."CrabLotStockingAssignments" USING btree ("CrabLotId")'
                )
            )
            AS v
            (
                index_name,
                is_unique,
                is_primary,
                definition
            )
        LOOP

            SELECT
                i.indisunique AS is_unique,
                i.indisprimary AS is_primary,
                i.indisvalid AS is_valid,
                i.indisready AS is_ready,
                i.indislive AS is_live,
                pg_get_indexdef(
                    i.indexrelid)
                    AS definition
            INTO actual
            FROM pg_index i
            JOIN pg_class index_class
                ON index_class.oid = i.indexrelid
            WHERE i.indrelid = stocking_table
                AND index_class.relname =
                    expected.index_name;

            IF NOT FOUND
                OR actual.is_unique
                    IS DISTINCT FROM expected.is_unique
                OR actual.is_primary
                    IS DISTINCT FROM expected.is_primary
                OR NOT actual.is_valid
                OR NOT actual.is_ready
                OR NOT actual.is_live
                OR actual.definition
                    IS DISTINCT FROM expected.definition
            THEN

                RAISE EXCEPTION
                    'Unexpected stocking assignment index definition: %',
                    expected.index_name;

            END IF;

        END LOOP;

        SELECT COUNT(*)
        INTO actual_count
        FROM pg_index
        WHERE indrelid = stocking_table;

        IF actual_count <> 6 THEN

            RAISE EXCEPTION
                'Unexpected stocking assignment index count: %',
                actual_count;

        END IF;

        --------------------------------------------------
        -- TRIGGER VALIDATION
        --------------------------------------------------

        IF EXISTS
        (
            SELECT 1
            FROM pg_trigger t
            WHERE t.tgrelid = stocking_table
                AND NOT t.tgisinternal
        )
        THEN

            RAISE EXCEPTION
                'Unexpected user-defined stocking assignment triggers.';

        END IF;

        --------------------------------------------------
        -- FINAL TABLE VALIDATION
        --------------------------------------------------

        IF EXISTS
        (
            SELECT 1
            FROM pg_inherits i
            WHERE i.inhrelid = stocking_table
                OR i.inhparent = stocking_table
        )
        THEN

            RAISE EXCEPTION
                'Stocking assignment table inheritance is unsupported.';

        END IF;

        RAISE NOTICE
            'Canonical stocking assignment schema reconciliation passed.';

    END;
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202103129_ReconcileCrabLotStockingAssignmentSchema') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261202103129_ReconcileCrabLotStockingAssignmentSchema', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    DO $migration$
    BEGIN
        IF EXISTS (
            SELECT 1
            FROM be."Crabs"
            WHERE "QrCode" IS NOT NULL
            GROUP BY "QrCode"
            HAVING COUNT(*) > 1
        ) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Duplicate individual crab QR codes require manual reconciliation.';
        END IF;

        IF EXISTS (
            SELECT 1
            FROM be."QrCodes"
            GROUP BY "Code"
            HAVING COUNT(*) > 1
        ) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Duplicate traceability QR codes require manual reconciliation.';
        END IF;

        IF EXISTS (
            SELECT 1
            FROM be."CrabBoxAllocations"
            WHERE "EndTime" IS NULL
            GROUP BY "BoxId"
            HAVING COUNT(*) > 1
        ) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: A box has multiple open allocations.';
        END IF;

        IF EXISTS (
            SELECT 1
            FROM be."CrabBoxAllocations"
            WHERE "EndTime" IS NULL
            GROUP BY "CrabId"
            HAVING COUNT(*) > 1
        ) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: A crab has multiple open allocations.';
        END IF;

        IF EXISTS (
            SELECT 1
            FROM be."CrabLots"
            GROUP BY "LotCode"
            HAVING COUNT(*) > 1
        ) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Duplicate crab lot codes require manual reconciliation.';
        END IF;

        IF EXISTS (
            SELECT 1
            FROM be."QrCodes" qr
            LEFT JOIN be."Crabs" crab
                ON crab."Id" = qr."CrabId"
            WHERE qr."CrabId" IS NOT NULL
              AND crab."Id" IS NULL
        ) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Orphan QR-to-crab references require manual reconciliation.';
        END IF;
    END
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    DO $migration$
    DECLARE
        target_table oid :=
            to_regclass('be."Crabs"');

        existing_index oid :=
            to_regclass('be."UX_Crabs_QrCode"');

        expected_predicate text :=
            '"QrCode" IS NOT NULL';

        actual_predicate text;

        is_compatible boolean := false;
    BEGIN
        IF target_table IS NULL THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Required table Crabs does not exist.';
        END IF;

        IF existing_index IS NULL THEN
            CREATE UNIQUE INDEX "UX_Crabs_QrCode"
            ON be."Crabs" ("QrCode") WHERE "QrCode" IS NOT NULL;

            existing_index :=
                to_regclass('be."UX_Crabs_QrCode"');
        END IF;

        SELECT
            i.indrelid = target_table
            AND cls.relkind = 'i'
            AND am.amname = 'btree'
            AND i.indisunique
            AND i.indisvalid
            AND i.indisready
            AND i.indislive
            AND i.indimmediate
            AND NOT i.indisprimary
            AND NOT i.indisexclusion
            AND NOT i.indnullsnotdistinct
            AND i.indnatts = 1
            AND i.indnkeyatts = 1
            AND i.indexprs IS NULL
            AND i.indkey[0] = attr.attnum
            AND i.indoption[0] = 0
            AND i.indcollation[0] = attr.attcollation
            AND opc.opcdefault,
            pg_get_expr(i.indpred, i.indrelid)
        INTO
            is_compatible,
            actual_predicate
        FROM pg_index i
        JOIN pg_class cls
            ON cls.oid = i.indexrelid
        JOIN pg_am am
            ON am.oid = cls.relam
        JOIN pg_attribute attr
            ON attr.attrelid = target_table
           AND attr.attname = 'QrCode'
           AND NOT attr.attisdropped
        JOIN pg_opclass opc
            ON opc.oid = i.indclass[0]
           AND opc.opcmethod = am.oid
        WHERE i.indexrelid = existing_index;

        IF NOT COALESCE(is_compatible, false) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Index UX_Crabs_QrCode has an incompatible definition.';
        END IF;

        IF expected_predicate IS NULL THEN
            IF actual_predicate IS NOT NULL THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Index UX_Crabs_QrCode must not be partial.';
            END IF;
        ELSE
            IF actual_predicate IS NULL
               OR regexp_replace(
                   actual_predicate,
                   '[()[:space:]]',
                   '',
                   'g'
               ) IS DISTINCT FROM regexp_replace(
                   expected_predicate,
                   '[()[:space:]]',
                   '',
                   'g'
               )
            THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Index UX_Crabs_QrCode has an incompatible predicate.';
            END IF;
        END IF;
    END
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    DO $migration$
    DECLARE
        target_table oid :=
            to_regclass('be."QrCodes"');

        existing_index oid :=
            to_regclass('be."UX_QrCodes_Code"');

        expected_predicate text :=
            NULL;

        actual_predicate text;

        is_compatible boolean := false;
    BEGIN
        IF target_table IS NULL THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Required table QrCodes does not exist.';
        END IF;

        IF existing_index IS NULL THEN
            CREATE UNIQUE INDEX "UX_QrCodes_Code"
            ON be."QrCodes" ("Code");

            existing_index :=
                to_regclass('be."UX_QrCodes_Code"');
        END IF;

        SELECT
            i.indrelid = target_table
            AND cls.relkind = 'i'
            AND am.amname = 'btree'
            AND i.indisunique
            AND i.indisvalid
            AND i.indisready
            AND i.indislive
            AND i.indimmediate
            AND NOT i.indisprimary
            AND NOT i.indisexclusion
            AND NOT i.indnullsnotdistinct
            AND i.indnatts = 1
            AND i.indnkeyatts = 1
            AND i.indexprs IS NULL
            AND i.indkey[0] = attr.attnum
            AND i.indoption[0] = 0
            AND i.indcollation[0] = attr.attcollation
            AND opc.opcdefault,
            pg_get_expr(i.indpred, i.indrelid)
        INTO
            is_compatible,
            actual_predicate
        FROM pg_index i
        JOIN pg_class cls
            ON cls.oid = i.indexrelid
        JOIN pg_am am
            ON am.oid = cls.relam
        JOIN pg_attribute attr
            ON attr.attrelid = target_table
           AND attr.attname = 'Code'
           AND NOT attr.attisdropped
        JOIN pg_opclass opc
            ON opc.oid = i.indclass[0]
           AND opc.opcmethod = am.oid
        WHERE i.indexrelid = existing_index;

        IF NOT COALESCE(is_compatible, false) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Index UX_QrCodes_Code has an incompatible definition.';
        END IF;

        IF expected_predicate IS NULL THEN
            IF actual_predicate IS NOT NULL THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Index UX_QrCodes_Code must not be partial.';
            END IF;
        ELSE
            IF actual_predicate IS NULL
               OR regexp_replace(
                   actual_predicate,
                   '[()[:space:]]',
                   '',
                   'g'
               ) IS DISTINCT FROM regexp_replace(
                   expected_predicate,
                   '[()[:space:]]',
                   '',
                   'g'
               )
            THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Index UX_QrCodes_Code has an incompatible predicate.';
            END IF;
        END IF;
    END
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    DO $migration$
    DECLARE
        target_table oid :=
            to_regclass('be."CrabBoxAllocations"');

        existing_index oid :=
            to_regclass('be."UX_CrabBoxAllocations_OpenBox"');

        expected_predicate text :=
            '"EndTime" IS NULL';

        actual_predicate text;

        is_compatible boolean := false;
    BEGIN
        IF target_table IS NULL THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Required table CrabBoxAllocations does not exist.';
        END IF;

        IF existing_index IS NULL THEN
            CREATE UNIQUE INDEX "UX_CrabBoxAllocations_OpenBox"
            ON be."CrabBoxAllocations" ("BoxId") WHERE "EndTime" IS NULL;

            existing_index :=
                to_regclass('be."UX_CrabBoxAllocations_OpenBox"');
        END IF;

        SELECT
            i.indrelid = target_table
            AND cls.relkind = 'i'
            AND am.amname = 'btree'
            AND i.indisunique
            AND i.indisvalid
            AND i.indisready
            AND i.indislive
            AND i.indimmediate
            AND NOT i.indisprimary
            AND NOT i.indisexclusion
            AND NOT i.indnullsnotdistinct
            AND i.indnatts = 1
            AND i.indnkeyatts = 1
            AND i.indexprs IS NULL
            AND i.indkey[0] = attr.attnum
            AND i.indoption[0] = 0
            AND i.indcollation[0] = attr.attcollation
            AND opc.opcdefault,
            pg_get_expr(i.indpred, i.indrelid)
        INTO
            is_compatible,
            actual_predicate
        FROM pg_index i
        JOIN pg_class cls
            ON cls.oid = i.indexrelid
        JOIN pg_am am
            ON am.oid = cls.relam
        JOIN pg_attribute attr
            ON attr.attrelid = target_table
           AND attr.attname = 'BoxId'
           AND NOT attr.attisdropped
        JOIN pg_opclass opc
            ON opc.oid = i.indclass[0]
           AND opc.opcmethod = am.oid
        WHERE i.indexrelid = existing_index;

        IF NOT COALESCE(is_compatible, false) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Index UX_CrabBoxAllocations_OpenBox has an incompatible definition.';
        END IF;

        IF expected_predicate IS NULL THEN
            IF actual_predicate IS NOT NULL THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Index UX_CrabBoxAllocations_OpenBox must not be partial.';
            END IF;
        ELSE
            IF actual_predicate IS NULL
               OR regexp_replace(
                   actual_predicate,
                   '[()[:space:]]',
                   '',
                   'g'
               ) IS DISTINCT FROM regexp_replace(
                   expected_predicate,
                   '[()[:space:]]',
                   '',
                   'g'
               )
            THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Index UX_CrabBoxAllocations_OpenBox has an incompatible predicate.';
            END IF;
        END IF;
    END
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    DO $migration$
    DECLARE
        target_table oid :=
            to_regclass('be."CrabBoxAllocations"');

        existing_index oid :=
            to_regclass('be."UX_CrabBoxAllocations_OpenCrab"');

        expected_predicate text :=
            '"EndTime" IS NULL';

        actual_predicate text;

        is_compatible boolean := false;
    BEGIN
        IF target_table IS NULL THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Required table CrabBoxAllocations does not exist.';
        END IF;

        IF existing_index IS NULL THEN
            CREATE UNIQUE INDEX "UX_CrabBoxAllocations_OpenCrab"
            ON be."CrabBoxAllocations" ("CrabId") WHERE "EndTime" IS NULL;

            existing_index :=
                to_regclass('be."UX_CrabBoxAllocations_OpenCrab"');
        END IF;

        SELECT
            i.indrelid = target_table
            AND cls.relkind = 'i'
            AND am.amname = 'btree'
            AND i.indisunique
            AND i.indisvalid
            AND i.indisready
            AND i.indislive
            AND i.indimmediate
            AND NOT i.indisprimary
            AND NOT i.indisexclusion
            AND NOT i.indnullsnotdistinct
            AND i.indnatts = 1
            AND i.indnkeyatts = 1
            AND i.indexprs IS NULL
            AND i.indkey[0] = attr.attnum
            AND i.indoption[0] = 0
            AND i.indcollation[0] = attr.attcollation
            AND opc.opcdefault,
            pg_get_expr(i.indpred, i.indrelid)
        INTO
            is_compatible,
            actual_predicate
        FROM pg_index i
        JOIN pg_class cls
            ON cls.oid = i.indexrelid
        JOIN pg_am am
            ON am.oid = cls.relam
        JOIN pg_attribute attr
            ON attr.attrelid = target_table
           AND attr.attname = 'CrabId'
           AND NOT attr.attisdropped
        JOIN pg_opclass opc
            ON opc.oid = i.indclass[0]
           AND opc.opcmethod = am.oid
        WHERE i.indexrelid = existing_index;

        IF NOT COALESCE(is_compatible, false) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Index UX_CrabBoxAllocations_OpenCrab has an incompatible definition.';
        END IF;

        IF expected_predicate IS NULL THEN
            IF actual_predicate IS NOT NULL THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Index UX_CrabBoxAllocations_OpenCrab must not be partial.';
            END IF;
        ELSE
            IF actual_predicate IS NULL
               OR regexp_replace(
                   actual_predicate,
                   '[()[:space:]]',
                   '',
                   'g'
               ) IS DISTINCT FROM regexp_replace(
                   expected_predicate,
                   '[()[:space:]]',
                   '',
                   'g'
               )
            THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Index UX_CrabBoxAllocations_OpenCrab has an incompatible predicate.';
            END IF;
        END IF;
    END
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    DO $migration$
    DECLARE
        target_table oid :=
            to_regclass('be."CrabLots"');

        existing_index oid :=
            to_regclass('be."IX_CrabLots_LotCode"');

        expected_predicate text :=
            NULL;

        actual_predicate text;

        is_compatible boolean := false;
    BEGIN
        IF target_table IS NULL THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Required table CrabLots does not exist.';
        END IF;

        IF existing_index IS NULL THEN
            CREATE UNIQUE INDEX "IX_CrabLots_LotCode"
            ON be."CrabLots" ("LotCode");

            existing_index :=
                to_regclass('be."IX_CrabLots_LotCode"');
        END IF;

        SELECT
            i.indrelid = target_table
            AND cls.relkind = 'i'
            AND am.amname = 'btree'
            AND i.indisunique
            AND i.indisvalid
            AND i.indisready
            AND i.indislive
            AND i.indimmediate
            AND NOT i.indisprimary
            AND NOT i.indisexclusion
            AND NOT i.indnullsnotdistinct
            AND i.indnatts = 1
            AND i.indnkeyatts = 1
            AND i.indexprs IS NULL
            AND i.indkey[0] = attr.attnum
            AND i.indoption[0] = 0
            AND i.indcollation[0] = attr.attcollation
            AND opc.opcdefault,
            pg_get_expr(i.indpred, i.indrelid)
        INTO
            is_compatible,
            actual_predicate
        FROM pg_index i
        JOIN pg_class cls
            ON cls.oid = i.indexrelid
        JOIN pg_am am
            ON am.oid = cls.relam
        JOIN pg_attribute attr
            ON attr.attrelid = target_table
           AND attr.attname = 'LotCode'
           AND NOT attr.attisdropped
        JOIN pg_opclass opc
            ON opc.oid = i.indclass[0]
           AND opc.opcmethod = am.oid
        WHERE i.indexrelid = existing_index;

        IF NOT COALESCE(is_compatible, false) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Index IX_CrabLots_LotCode has an incompatible definition.';
        END IF;

        IF expected_predicate IS NULL THEN
            IF actual_predicate IS NOT NULL THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Index IX_CrabLots_LotCode must not be partial.';
            END IF;
        ELSE
            IF actual_predicate IS NULL
               OR regexp_replace(
                   actual_predicate,
                   '[()[:space:]]',
                   '',
                   'g'
               ) IS DISTINCT FROM regexp_replace(
                   expected_predicate,
                   '[()[:space:]]',
                   '',
                   'g'
               )
            THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Index IX_CrabLots_LotCode has an incompatible predicate.';
            END IF;
        END IF;
    END
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    DO $migration$
    DECLARE
        qr_table oid :=
            'be."QrCodes"'::regclass;

        crab_table oid :=
            'be."Crabs"'::regclass;

        qr_crab_column smallint;

        crab_id_column smallint;

        existing_constraint oid;

        is_compatible boolean := false;
    BEGIN
        SELECT attnum
        INTO qr_crab_column
        FROM pg_attribute
        WHERE attrelid = qr_table
          AND attname = 'CrabId'
          AND NOT attisdropped;

        SELECT attnum
        INTO crab_id_column
        FROM pg_attribute
        WHERE attrelid = crab_table
          AND attname = 'Id'
          AND NOT attisdropped;

        IF qr_crab_column IS NULL
           OR crab_id_column IS NULL
        THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Required QR foreign key columns are missing.';
        END IF;

        SELECT oid
        INTO existing_constraint
        FROM pg_constraint
        WHERE conrelid = qr_table
          AND conname = 'FK_QrCodes_Crabs_CrabId';

        IF existing_constraint IS NULL THEN

            -- Do not add a second relationship when
            -- another foreign key already uses CrabId.
            IF EXISTS (
                SELECT 1
                FROM pg_constraint
                WHERE conrelid = qr_table
                  AND contype = 'f'
                  AND qr_crab_column = ANY(conkey)
            ) THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: An alternate QR CrabId foreign key exists. Manual schema review is required.';
            END IF;

            ALTER TABLE be."QrCodes"
            ADD CONSTRAINT "FK_QrCodes_Crabs_CrabId"
            FOREIGN KEY ("CrabId")
            REFERENCES be."Crabs" ("Id")
            ON UPDATE NO ACTION
            ON DELETE NO ACTION
            NOT DEFERRABLE;

            SELECT oid
            INTO existing_constraint
            FROM pg_constraint
            WHERE conrelid = qr_table
              AND conname = 'FK_QrCodes_Crabs_CrabId';
        END IF;

        SELECT
            contype = 'f'
            AND conrelid = qr_table
            AND confrelid = crab_table
            AND conkey =
                ARRAY[qr_crab_column]::smallint[]
            AND confkey =
                ARRAY[crab_id_column]::smallint[]
            AND confupdtype = 'a'
            AND confdeltype = 'a'
            AND confmatchtype = 's'
            AND convalidated
            AND NOT condeferrable
            AND NOT condeferred
        INTO is_compatible
        FROM pg_constraint
        WHERE oid = existing_constraint;

        IF NOT COALESCE(is_compatible, false) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Existing QR-to-crab foreign key is incompatible.';
        END IF;

        IF EXISTS (
            SELECT 1
            FROM pg_constraint
            WHERE conrelid = qr_table
              AND contype = 'f'
              AND qr_crab_column = ANY(conkey)
              AND oid <> existing_constraint
        ) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Conflicting QR CrabId foreign keys detected.';
        END IF;
    END
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    CREATE OR REPLACE FUNCTION
        be.enforce_crab_lot_registration()
    RETURNS trigger
    LANGUAGE plpgsql
    SECURITY INVOKER
    AS $function$
    DECLARE
        lot_record be."CrabLots"%ROWTYPE;

        inspection_record
            be."CrabLotInspectionAssignments"%ROWTYPE;

        report_record
            be."CrabLotInspectionReports"%ROWTYPE;

        stocking_record
            be."CrabLotStockingAssignments"%ROWTYPE;

        registered_count bigint;

        registration_target bigint;

        has_inspection boolean;

        has_stocking boolean;
    BEGIN
        -- Generic EF updates may include CrabLotId even
        -- when its value has not changed.
        --
        -- Such updates are ordinary lifecycle mutations,
        -- not new registrations.
        IF TG_OP = 'UPDATE' THEN
            IF NEW."CrabLotId" IS NOT DISTINCT FROM
               OLD."CrabLotId"
            THEN
                RETURN NEW;
            END IF;

            -- Canonical registration records cannot
            -- leave or enter a lot through reparenting.
            IF EXISTS (
                SELECT 1
                FROM be."CrabLotInspectionAssignments" i
                WHERE i."CrabLotId" IN (
                    OLD."CrabLotId",
                    NEW."CrabLotId"
                )
            ) OR EXISTS (
                SELECT 1
                FROM be."CrabLotStockingAssignments" s
                WHERE s."CrabLotId" IN (
                    OLD."CrabLotId",
                    NEW."CrabLotId"
                )
            ) THEN
                RAISE EXCEPTION
                    'Canonical crab registration records cannot be reassigned to another lot.';
            END IF;
        END IF;

        -- Coordinate registration with concurrent
        -- mutations of the target lot.
        SELECT *
        INTO lot_record
        FROM be."CrabLots"
        WHERE "Id" = NEW."CrabLotId"
        FOR UPDATE;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'CrabLot not found';
        END IF;

        IF lot_record."ClosedAt" IS NOT NULL THEN
            RAISE EXCEPTION 'Crab lot is closed';
        END IF;

        IF lower(trim(lot_record."Status"))
            IN ('cancelled', 'canceled')
        THEN
            RAISE EXCEPTION 'Crab lot is cancelled';
        END IF;

        SELECT *
        INTO inspection_record
        FROM be."CrabLotInspectionAssignments"
        WHERE "CrabLotId" = lot_record."Id";

        has_inspection := FOUND;

        SELECT *
        INTO stocking_record
        FROM be."CrabLotStockingAssignments"
        WHERE "CrabLotId" = lot_record."Id";

        has_stocking := FOUND;

        -- Legacy compatibility applies only when the lot
        -- has no canonical inspection or stocking state.
        IF NOT has_inspection AND NOT has_stocking THEN

            registration_target :=
                lot_record."Quantity"::bigint
                - lot_record."DeadOnArrival"::bigint;

        ELSE
            IF NOT has_inspection
               OR NOT has_stocking
            THEN
                RAISE EXCEPTION
                    'Canonical registration requires inspection and stocking assignments.';
            END IF;

            IF lot_record."Status" IS DISTINCT FROM
                'Allocating'
            THEN
                RAISE EXCEPTION
                    'Canonical registration requires an Allocating lot.';
            END IF;

            IF inspection_record."Status"
                IS DISTINCT FROM 'Completed'
            THEN
                RAISE EXCEPTION
                    'Canonical registration requires a completed inspection.';
            END IF;

            IF stocking_record."Status"
                IS DISTINCT FROM 'InProgress'
            THEN
                RAISE EXCEPTION
                    'Canonical registration requires an active stocking assignment.';
            END IF;

            IF stocking_record."AssignedByUserId"
                IS DISTINCT FROM
                inspection_record."AssignedByUserId"
            THEN
                RAISE EXCEPTION
                    'The stocking manager does not match the responsible inspection manager.';
            END IF;

            -- Resolve the latest report revision rather
            -- than searching only for an older accepted
            -- report that may no longer be canonical.
            SELECT *
            INTO report_record
            FROM be."CrabLotInspectionReports"
            WHERE "InspectionAssignmentId" =
                inspection_record."Id"
            ORDER BY "RevisionNumber" DESC
            LIMIT 1;

            IF NOT FOUND THEN
                RAISE EXCEPTION
                    'Canonical inspection report not found.';
            END IF;

            IF report_record."Id" IS DISTINCT FROM
                stocking_record."InspectionReportId"
            THEN
                RAISE EXCEPTION
                    'The stocking assignment references a noncanonical inspection report.';
            END IF;

            IF report_record."Status"
                IS DISTINCT FROM 'Accepted'
               OR report_record."Result"
                IS DISTINCT FROM 'Good'
            THEN
                RAISE EXCEPTION
                    'Canonical registration requires an Accepted Good inspection report.';
            END IF;

            IF report_record."InspectorUserId"
                IS DISTINCT FROM
                inspection_record."InspectorUserId"
            THEN
                RAISE EXCEPTION
                    'Canonical inspection report identity is inconsistent.';
            END IF;

            IF report_record."ReviewedByUserId"
                IS DISTINCT FROM
                inspection_record."AssignedByUserId"
               OR report_record."ReviewedAt" IS NULL
            THEN
                RAISE EXCEPTION
                    'Canonical inspection review metadata is invalid.';
            END IF;

            IF report_record."DeclaredQuantity"
                IS DISTINCT FROM lot_record."Quantity"
               OR report_record."DeclaredDeadOnArrival"
                IS DISTINCT FROM lot_record."DeadOnArrival"
            THEN
                RAISE EXCEPTION
                    'The declared lot quantities do not match the accepted inspection snapshot.';
            END IF;

            IF report_record."ActualQuantity" <= 0
               OR report_record."ActualDeadOnArrival" < 0
               OR report_record."ActualDeadOnArrival"
                    >= report_record."ActualQuantity"
            THEN
                RAISE EXCEPTION
                    'The accepted inspection has an invalid actual live quantity.';
            END IF;

            registration_target :=
                report_record."ActualQuantity"::bigint
                - report_record."ActualDeadOnArrival"::bigint;

            IF stocking_record."TargetQuantity"
                IS DISTINCT FROM registration_target
            THEN
                RAISE EXCEPTION
                    'The stocking target does not match the accepted inspection live quantity.';
            END IF;

            -- Stocking must have actually started.
            IF stocking_record."StartedAt" IS NULL
               OR lot_record."StockedAt" IS NULL
               OR stocking_record."StartedAt"
                    IS DISTINCT FROM lot_record."StockedAt"
               OR stocking_record."StartedAt"
                    < stocking_record."AssignedAt"
               OR stocking_record."AssignedAt"
                    < report_record."ReviewedAt"
            THEN
                RAISE EXCEPTION
                    'Canonical stocking lifecycle timestamps are invalid.';
            END IF;

            -- The execution area must belong to the lot.
            IF NOT EXISTS (
                SELECT 1
                FROM be."CrabLotAreas" area_link
                WHERE area_link."CrabLotId" =
                    lot_record."Id"
                  AND area_link."FarmingAreaId" =
                    stocking_record."FarmingAreaId"
            ) THEN
                RAISE EXCEPTION
                    'The stocking execution area is not declared for this lot.';
            END IF;

            IF NEW."BoxId" IS NULL THEN
                RAISE EXCEPTION
                    'Canonical crab registration requires an initial box.';
            END IF;

            -- Verify the physical hierarchy without
            -- depending on the order in which EF writes
            -- the box occupancy flags.
            IF NOT EXISTS (
                SELECT 1
                FROM be."Boxes" box
                INNER JOIN be."FarmingRows" row_record
                    ON row_record."Id" =
                        box."FarmingRowId"
                INNER JOIN be."FarmingAreas" area
                    ON area."Id" =
                        row_record."FarmingAreaId"
                WHERE box."Id" = NEW."BoxId"
                  AND area."Id" =
                    stocking_record."FarmingAreaId"
                  AND row_record."IsActive" = TRUE
                  AND row_record."Status" = 'Active'
                  AND area."IsActive" = TRUE
                  AND area."Status" = 'Active'
            ) THEN
                RAISE EXCEPTION
                    'The initial box is outside the active stocking execution area.';
            END IF;

            -- Canonical registration is not a terminal
            -- crab lifecycle operation.
            IF NEW."Status" IS DISTINCT FROM 0 THEN
                RAISE EXCEPTION
                    'A newly registered canonical crab must be Alive.';
            END IF;

            IF NEW."InitialWeightGram" IS NULL
               OR NEW."InitialWeightGram" <= 0
               OR NEW."CarapaceWidthMm" IS NULL
               OR NEW."CarapaceWidthMm" <= 0
               OR NEW."CarapaceLengthMm" IS NULL
               OR NEW."CarapaceLengthMm" <= 0
            THEN
                RAISE EXCEPTION
                    'Canonical registration requires positive initial measurements.';
            END IF;

            IF NEW."Code" IS NULL
               OR NEW."Code" !~ '^CRAB-[0-9]{4,}$'
               OR NEW."QrCode" IS DISTINCT FROM
                    ('QR-' || NEW."Code")
            THEN
                RAISE EXCEPTION
                    'Canonical crab and QR identities are invalid.';
            END IF;
        END IF;

        -- All registered records count toward the target,
        -- including harvested, dead, and archived crabs.
        SELECT COUNT(*)
        INTO registered_count
        FROM be."Crabs"
        WHERE "CrabLotId" = NEW."CrabLotId"
          AND (
              TG_OP = 'INSERT'
              OR "Id" <> NEW."Id"
          );

        IF registration_target IS NULL
           OR registration_target <= 0
           OR registered_count + 1 >
                registration_target
        THEN
            RAISE EXCEPTION 'Crab lot capacity exceeded';
        END IF;

        RETURN NEW;
    END;
    $function$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    CREATE OR REPLACE FUNCTION
        be.enforce_crab_lot_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SECURITY INVOKER
    AS $function$
    DECLARE
        inspection_record
            be."CrabLotInspectionAssignments"%ROWTYPE;

        report_record
            be."CrabLotInspectionReports"%ROWTYPE;

        stocking_record
            be."CrabLotStockingAssignments"%ROWTYPE;

        registered_count bigint;

        registration_target bigint;

        has_inspection boolean;

        has_report boolean := false;

        has_stocking boolean;
    BEGIN
        IF NEW."Quantity" IS NULL
           OR NEW."Quantity" <= 0
           OR NEW."DeadOnArrival" IS NULL
           OR NEW."DeadOnArrival" < 0
           OR NEW."DeadOnArrival" > NEW."Quantity"
        THEN
            RAISE EXCEPTION
                'Declared crab lot quantities are invalid.';
        END IF;

        SELECT COUNT(*)
        INTO registered_count
        FROM be."Crabs"
        WHERE "CrabLotId" = NEW."Id";

        SELECT *
        INTO inspection_record
        FROM be."CrabLotInspectionAssignments"
        WHERE "CrabLotId" = NEW."Id";

        has_inspection := FOUND;

        SELECT *
        INTO stocking_record
        FROM be."CrabLotStockingAssignments"
        WHERE "CrabLotId" = NEW."Id";

        has_stocking := FOUND;

        IF NOT has_inspection AND NOT has_stocking THEN

            -- Preserve the original legacy capacity rule.
            registration_target :=
                NEW."Quantity"::bigint
                - NEW."DeadOnArrival"::bigint;

            IF registered_count > registration_target THEN
                RAISE EXCEPTION
                    'Quantity cannot be lower than registered crabs plus DeadOnArrival';
            END IF;

        ELSE
            IF NOT has_inspection THEN
                RAISE EXCEPTION
                    'Canonical stocking exists without an inspection assignment.';
            END IF;

            SELECT *
            INTO report_record
            FROM be."CrabLotInspectionReports"
            WHERE "InspectionAssignmentId" =
                inspection_record."Id"
            ORDER BY "RevisionNumber" DESC
            LIMIT 1;

            has_report := FOUND;

            -- Before inspection acceptance, preserve
            -- existing inbound workflow operations.
            -- Registration must remain unavailable.
            IF NOT has_report
               OR report_record."Status"
                    IS DISTINCT FROM 'Accepted'
            THEN
                IF has_stocking OR registered_count > 0 THEN
                    RAISE EXCEPTION
                        'Canonical lot contains registration state without an accepted inspection.';
                END IF;

            ELSE
                IF inspection_record."Status"
                    IS DISTINCT FROM 'Completed'
                THEN
                    RAISE EXCEPTION
                        'Accepted inspection assignment is not completed.';
                END IF;

                -- Accepted inspection snapshots are
                -- historical inbound facts.
                IF NEW."Quantity" IS DISTINCT FROM
                    report_record."DeclaredQuantity"
                   OR NEW."DeadOnArrival" IS DISTINCT FROM
                    report_record."DeclaredDeadOnArrival"
                THEN
                    RAISE EXCEPTION
                        'Accepted declared lot quantities cannot be modified.';
                END IF;

                IF report_record."Result" = 'Good' THEN

                    registration_target :=
                        report_record."ActualQuantity"::bigint
                        - report_record."ActualDeadOnArrival"::bigint;

                    IF registration_target IS NULL
                       OR registration_target <= 0
                    THEN
                        RAISE EXCEPTION
                            'Accepted inspection target is invalid.';
                    END IF;

                    IF registered_count >
                        registration_target
                    THEN
                        RAISE EXCEPTION
                            'Registered quantity exceeds the accepted inspection target.';
                    END IF;

                    IF has_stocking THEN
                        IF stocking_record."InspectionReportId"
                            IS DISTINCT FROM report_record."Id"
                           OR stocking_record."TargetQuantity"
                            IS DISTINCT FROM registration_target
                        THEN
                            RAISE EXCEPTION
                                'Canonical stocking target is inconsistent.';
                        END IF;

                    ELSIF registered_count > 0 THEN
                        RAISE EXCEPTION
                            'Canonical registrations exist without a stocking assignment.';
                    END IF;

                ELSIF report_record."Result" = 'Bad' THEN

                    IF registered_count > 0
                       OR has_stocking
                    THEN
                        RAISE EXCEPTION
                            'An Accepted Bad lot cannot contain canonical stocking registrations.';
                    END IF;

                ELSE
                    RAISE EXCEPTION
                        'Unsupported accepted inspection result.';
                END IF;
            END IF;
        END IF;

        -- Preserve the original independent closure
        -- snapshot protection.
        IF NEW."ClosedAt" IS NOT NULL
           AND OLD."ClosedAt" IS NULL
           AND NEW."RegisteredCountAtClose"
                IS DISTINCT FROM registered_count
        THEN
            RAISE EXCEPTION
                'Close snapshot is stale; retry after concurrent registration';
        END IF;

        RETURN NEW;
    END;
    $function$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    CREATE OR REPLACE FUNCTION
        be.prevent_canonical_crab_registration_delete()
    RETURNS trigger
    LANGUAGE plpgsql
    SECURITY INVOKER
    AS $function$
    BEGIN
        -- Coordinate deletion with canonical workflow
        -- mutations of the owning lot.
        PERFORM 1
        FROM be."CrabLots"
        WHERE "Id" = OLD."CrabLotId"
        FOR UPDATE;

        IF EXISTS (
            SELECT 1
            FROM be."CrabLotInspectionAssignments" i
            WHERE i."CrabLotId" = OLD."CrabLotId"
        ) OR EXISTS (
            SELECT 1
            FROM be."CrabLotStockingAssignments" s
            WHERE s."CrabLotId" = OLD."CrabLotId"
        ) THEN
            RAISE EXCEPTION
                'Canonical crab registration records cannot be permanently deleted.';
        END IF;

        RETURN OLD;
    END;
    $function$;

    DO $migration$
    BEGIN
        IF EXISTS (
            SELECT 1
            FROM pg_trigger
            WHERE tgrelid = 'be."Crabs"'::regclass
              AND tgname =
                'TR_Crabs_PreserveCanonicalRegistration'
              AND NOT tgisinternal
        ) THEN
            RAISE EXCEPTION
                'WF-01 STEP 07: Existing canonical registration deletion trigger requires schema review.';
        END IF;

        CREATE TRIGGER
            "TR_Crabs_PreserveCanonicalRegistration"
        BEFORE DELETE
        ON be."Crabs"
        FOR EACH ROW
        EXECUTE FUNCTION
            be.prevent_canonical_crab_registration_delete();
    END
    $migration$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261202192710_ReconcileCrabRegistrationIntegrity') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261202192710_ReconcileCrabRegistrationIntegrity', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261204073604_ReconcileCrabLotStockingSummarySchema') THEN
    DO $wf08$
    DECLARE
        item record;

        crab_table oid;
        summary_table oid;
        principal_table oid;

        actual_type text;
        actual_not_null boolean;
        actual_identity text;
        actual_generated text;
        actual_has_default boolean;

        column_number smallint;
        principal_column_number smallint;

        existing_object oid;
        expected_definition text;
        actual_definition text;

        reference_table oid;
        reference_index oid;

        expected_columns smallint[];
        has_rows boolean;

    BEGIN
        -- Use deterministic PostgreSQL catalog resolution.
        PERFORM set_config(
            'search_path',
            'pg_catalog, pg_temp',
            true
        );

        --------------------------------------------------
        -- 1. Validate prerequisite tables.
        --------------------------------------------------

        FOR item IN
            SELECT *
            FROM (
                VALUES
                    ('Crabs'),
                    ('CrabLots'),
                    ('CrabLotStockingAssignments'),
                    ('FarmingAreas'),
                    ('AppUsers')
            ) AS required(table_name)
        LOOP
            IF NOT EXISTS (
                SELECT 1
                FROM pg_class c
                JOIN pg_namespace n
                    ON n.oid = c.relnamespace
                WHERE n.nspname = 'be'
                  AND c.relname = item.table_name
                  AND c.relkind = 'r'
            ) THEN
                RAISE EXCEPTION
                    'WF08: Required table be.% is missing or incompatible.',
                    item.table_name;
            END IF;
        END LOOP;

        LOCK TABLE be."Crabs"
            IN ACCESS EXCLUSIVE MODE;

        crab_table :=
            'be."Crabs"'::regclass;

        --------------------------------------------------
        -- 2. Reconcile nullable registration provenance.
        --------------------------------------------------

        FOR item IN
            SELECT *
            FROM (
                VALUES
                    (
                        'InitialBoxAllocationId',
                        'uuid'
                    ),
                    (
                        'InitialCrabType',
                        'character varying(100)'
                    ),
                    (
                        'InitialGender',
                        'text'
                    ),
                    (
                        'InitialRegistrationDataVersion',
                        'integer'
                    ),
                    (
                        'InitialRegistrationNotes',
                        'character varying(1000)'
                    ),
                    (
                        'InitialWeightHistoryId',
                        'uuid'
                    )
            ) AS columns(column_name, column_type)
        LOOP
            IF NOT EXISTS (
                SELECT 1
                FROM pg_attribute a
                WHERE a.attrelid = crab_table
                  AND a.attname = item.column_name
                  AND a.attnum > 0
                  AND NOT a.attisdropped
            ) THEN
                EXECUTE format(
                    'ALTER TABLE be."Crabs"
                     ADD COLUMN %I %s NULL',
                    item.column_name,
                    item.column_type
                );
            END IF;

            SELECT
                format_type(
                    a.atttypid,
                    a.atttypmod
                ),
                a.attnotnull,
                a.attidentity::text,
                a.attgenerated::text,
                a.atthasdef
            INTO
                actual_type,
                actual_not_null,
                actual_identity,
                actual_generated,
                actual_has_default
            FROM pg_attribute a
            WHERE a.attrelid = crab_table
              AND a.attname = item.column_name
              AND a.attnum > 0
              AND NOT a.attisdropped;

            IF actual_type IS DISTINCT FROM
                    item.column_type
               OR actual_not_null
               OR actual_identity <> ''
               OR actual_generated <> ''
               OR actual_has_default
            THEN
                RAISE EXCEPTION
                    'WF08: Incompatible registration column Crabs.%.',
                    item.column_name;
            END IF;
        END LOOP;

        --------------------------------------------------
        -- 3. Create or reuse the summary table.
        --------------------------------------------------

        IF to_regclass(
            'be."CrabLotStockingSummaries"'
        ) IS NULL THEN

            CREATE TABLE be."CrabLotStockingSummaries"
            (
                "Id" uuid NOT NULL,

                "CrabLotId" uuid NOT NULL,

                "StockingAssignmentId"
                    uuid NOT NULL,

                "FarmingAreaId" uuid NOT NULL,

                "ResponsibleManagerId"
                    uuid NOT NULL,

                "GeneratedByUserId"
                    uuid NOT NULL,

                "GeneratedAt"
                    timestamp with time zone NOT NULL,

                "Revision" integer NOT NULL,

                "Status"
                    character varying(32) NOT NULL,

                "RegisteredCount"
                    integer NOT NULL,

                "BoxCount" integer NOT NULL,

                "TotalInitialWeightGram"
                    numeric(14,2) NOT NULL,

                "SnapshotJson" jsonb NOT NULL,

                "SourceFingerprint"
                    character varying(64) NOT NULL,

                "Notes"
                    character varying(2000) NULL,

                "InvalidatedAt"
                    timestamp with time zone NULL,

                "ConcurrencyVersion"
                    bigint NOT NULL,

                "SubmittedByUserId" uuid NULL,

                "SubmittedAt"
                    timestamp with time zone NULL,

                "ReviewedByUserId" uuid NULL,

                "ReviewedAt"
                    timestamp with time zone NULL,

                "ReviewNotes" text NULL,

                "CreatedAt"
                    timestamp with time zone NOT NULL,

                "UpdatedAt"
                    timestamp with time zone NULL
            );

        END IF;

        summary_table :=
            to_regclass(
                'be."CrabLotStockingSummaries"'
            );

        IF NOT EXISTS (
            SELECT 1
            FROM pg_class c
            WHERE c.oid = summary_table
              AND c.relkind = 'r'
              AND c.relpersistence = 'p'
        ) THEN
            RAISE EXCEPTION
                'WF08: Existing summary relation is not a permanent ordinary table.';
        END IF;

        LOCK TABLE be."CrabLotStockingSummaries"
            IN ACCESS EXCLUSIVE MODE;

        SELECT EXISTS (
            SELECT 1
            FROM be."CrabLotStockingSummaries"
        )
        INTO has_rows;

        --------------------------------------------------
        -- 4. Reconcile five canonical summary columns.
        --
        -- Missing required historical provenance
        -- cannot be reconstructed safely.
        --------------------------------------------------

        FOR item IN
            SELECT *
            FROM (
                VALUES
                    (
                        'StockingAssignmentId',
                        'uuid',
                        true
                    ),
                    (
                        'GeneratedByUserId',
                        'uuid',
                        true
                    ),
                    (
                        'GeneratedAt',
                        'timestamp with time zone',
                        true
                    ),
                    (
                        'SourceFingerprint',
                        'character varying(64)',
                        true
                    ),
                    (
                        'InvalidatedAt',
                        'timestamp with time zone',
                        false
                    )
            ) AS columns(
                column_name,
                column_type,
                required_column
            )
        LOOP
            IF NOT EXISTS (
                SELECT 1
                FROM pg_attribute a
                WHERE a.attrelid = summary_table
                  AND a.attname = item.column_name
                  AND a.attnum > 0
                  AND NOT a.attisdropped
            ) THEN

                IF item.required_column
                   AND has_rows
                THEN
                    RAISE EXCEPTION
                        'WF08: Historical summary rows exist without required canonical column %. Manual reviewed reconciliation is required.',
                        item.column_name;
                END IF;

                EXECUTE format(
                    'ALTER TABLE
                        be."CrabLotStockingSummaries"
                     ADD COLUMN %I %s %s',
                    item.column_name,
                    item.column_type,
                    CASE
                        WHEN item.required_column
                        THEN 'NOT NULL'
                        ELSE 'NULL'
                    END
                );
            END IF;
        END LOOP;

        --------------------------------------------------
        -- 5. Reconcile submission metadata nullability.
        --------------------------------------------------

        FOR item IN
            SELECT *
            FROM (
                VALUES
                    (
                        'SubmittedByUserId',
                        'uuid'
                    ),
                    (
                        'SubmittedAt',
                        'timestamp with time zone'
                    )
            ) AS columns(column_name, column_type)
        LOOP
            SELECT
                format_type(
                    a.atttypid,
                    a.atttypmod
                ),
                a.attnotnull
            INTO
                actual_type,
                actual_not_null
            FROM pg_attribute a
            WHERE a.attrelid = summary_table
              AND a.attname = item.column_name
              AND a.attnum > 0
              AND NOT a.attisdropped;

            IF NOT FOUND
               OR actual_type IS DISTINCT FROM
                    item.column_type
            THEN
                RAISE EXCEPTION
                    'WF08: Invalid legacy submission column %.',
                    item.column_name;
            END IF;

            IF actual_not_null THEN
                EXECUTE format(
                    'ALTER TABLE
                        be."CrabLotStockingSummaries"
                     ALTER COLUMN %I
                     DROP NOT NULL',
                    item.column_name
                );
            END IF;
        END LOOP;

        --------------------------------------------------
        -- 6. Validate all 24 canonical summary columns.
        --------------------------------------------------

        FOR item IN
            SELECT *
            FROM (
                VALUES
                    ('Id', 'uuid', true),

                    ('CrabLotId', 'uuid', true),

                    (
                        'StockingAssignmentId',
                        'uuid',
                        true
                    ),

                    ('FarmingAreaId', 'uuid', true),

                    (
                        'ResponsibleManagerId',
                        'uuid',
                        true
                    ),

                    (
                        'GeneratedByUserId',
                        'uuid',
                        true
                    ),

                    (
                        'GeneratedAt',
                        'timestamp with time zone',
                        true
                    ),

                    ('Revision', 'integer', true),

                    (
                        'Status',
                        'character varying(32)',
                        true
                    ),

                    (
                        'RegisteredCount',
                        'integer',
                        true
                    ),

                    ('BoxCount', 'integer', true),

                    (
                        'TotalInitialWeightGram',
                        'numeric(14,2)',
                        true
                    ),

                    ('SnapshotJson', 'jsonb', true),

                    (
                        'SourceFingerprint',
                        'character varying(64)',
                        true
                    ),

                    (
                        'Notes',
                        'character varying(2000)',
                        false
                    ),

                    (
                        'InvalidatedAt',
                        'timestamp with time zone',
                        false
                    ),

                    (
                        'ConcurrencyVersion',
                        'bigint',
                        true
                    ),

                    (
                        'SubmittedByUserId',
                        'uuid',
                        false
                    ),

                    (
                        'SubmittedAt',
                        'timestamp with time zone',
                        false
                    ),

                    (
                        'ReviewedByUserId',
                        'uuid',
                        false
                    ),

                    (
                        'ReviewedAt',
                        'timestamp with time zone',
                        false
                    ),

                    ('ReviewNotes', 'text', false),

                    (
                        'CreatedAt',
                        'timestamp with time zone',
                        true
                    ),

                    (
                        'UpdatedAt',
                        'timestamp with time zone',
                        false
                    )
            ) AS columns(
                column_name,
                column_type,
                required_column
            )
        LOOP
            SELECT
                format_type(
                    a.atttypid,
                    a.atttypmod
                ),
                a.attnotnull,
                a.attidentity::text,
                a.attgenerated::text,
                a.atthasdef
            INTO
                actual_type,
                actual_not_null,
                actual_identity,
                actual_generated,
                actual_has_default
            FROM pg_attribute a
            WHERE a.attrelid = summary_table
              AND a.attname = item.column_name
              AND a.attnum > 0
              AND NOT a.attisdropped;

            IF NOT FOUND
               OR actual_type IS DISTINCT FROM
                    item.column_type
               OR actual_not_null IS DISTINCT FROM
                    item.required_column
               OR actual_identity <> ''
               OR actual_generated <> ''
               OR actual_has_default
            THEN
                RAISE EXCEPTION
                    'WF08: Incompatible canonical summary column %.',
                    item.column_name;
            END IF;
        END LOOP;

        IF (
            SELECT count(*)
            FROM pg_attribute a
            WHERE a.attrelid = summary_table
              AND a.attnum > 0
              AND NOT a.attisdropped
        ) <> 24 THEN
            RAISE EXCEPTION
                'WF08: Unexpected stocking summary columns exist.';
        END IF;

        --------------------------------------------------
        -- 7. Validate existing canonical data.
        --------------------------------------------------

        IF EXISTS (
            SELECT 1
            FROM be."CrabLotStockingSummaries" s
            WHERE s."Id" =
                '00000000-0000-0000-0000-000000000000'::uuid
               OR s."StockingAssignmentId" =
                '00000000-0000-0000-0000-000000000000'::uuid
               OR s."GeneratedByUserId" =
                '00000000-0000-0000-0000-000000000000'::uuid
               OR s."SourceFingerprint"
                    !~ '^[0-9a-f]{64}$'
               OR NOT isfinite(s."GeneratedAt")
               OR jsonb_typeof(s."SnapshotJson")
                    IS DISTINCT FROM 'object'
        ) THEN
            RAISE EXCEPTION
                'WF08: Existing summaries contain invalid canonical metadata.';
        END IF;

        IF EXISTS (
            SELECT 1
            FROM be."CrabLotStockingSummaries" s
            LEFT JOIN be."CrabLotStockingAssignments" a
                ON a."Id" =
                    s."StockingAssignmentId"
            WHERE a."Id" IS NULL
               OR a."CrabLotId" IS DISTINCT FROM
                    s."CrabLotId"
               OR a."FarmingAreaId" IS DISTINCT FROM
                    s."FarmingAreaId"
               OR a."AssignedByUserId"
                    IS DISTINCT FROM
                    s."ResponsibleManagerId"
        ) THEN
            RAISE EXCEPTION
                'WF08: Existing summary assignment provenance is inconsistent.';
        END IF;

        --------------------------------------------------
        -- 8. Reconcile the canonical primary key.
        --------------------------------------------------

        SELECT a.attnum
        INTO column_number
        FROM pg_attribute a
        WHERE a.attrelid = summary_table
          AND a.attname = 'Id'
          AND NOT a.attisdropped;

        IF NOT EXISTS (
            SELECT 1
            FROM pg_constraint c
            WHERE c.conrelid = summary_table
              AND c.contype = 'p'
        ) THEN

            ALTER TABLE be."CrabLotStockingSummaries"
            ADD CONSTRAINT
                "PK_CrabLotStockingSummaries"
            PRIMARY KEY ("Id");

        END IF;

        IF NOT EXISTS (
            SELECT 1
            FROM pg_constraint c
            JOIN pg_index i
                ON i.indexrelid = c.conindid
            WHERE c.conrelid = summary_table
              AND c.conname =
                'PK_CrabLotStockingSummaries'
              AND c.contype = 'p'
              AND c.conkey =
                ARRAY[column_number]::smallint[]
              AND c.convalidated
              AND NOT c.condeferrable
              AND i.indisvalid
              AND i.indisready
              AND i.indislive
              AND i.indisunique
        ) THEN
            RAISE EXCEPTION
                'WF08: Incompatible stocking summary primary key.';
        END IF;

        --------------------------------------------------
        -- 9. Reconcile seven canonical foreign keys.
        --------------------------------------------------

        FOR item IN
            SELECT *
            FROM (
                VALUES
                    (
                        'FK_CrabLotStockingSummaries_AppUsers_GeneratedByUserId',
                        'GeneratedByUserId',
                        'AppUsers'
                    ),
                    (
                        'FK_CrabLotStockingSummaries_AppUsers_ResponsibleManagerId',
                        'ResponsibleManagerId',
                        'AppUsers'
                    ),
                    (
                        'FK_CrabLotStockingSummaries_AppUsers_ReviewedByUserId',
                        'ReviewedByUserId',
                        'AppUsers'
                    ),
                    (
                        'FK_CrabLotStockingSummaries_AppUsers_SubmittedByUserId',
                        'SubmittedByUserId',
                        'AppUsers'
                    ),
                    (
                        'FK_CrabLotStockingSummaries_CrabLotStockingAssignments_Stockin~',
                        'StockingAssignmentId',
                        'CrabLotStockingAssignments'
                    ),
                    (
                        'FK_CrabLotStockingSummaries_CrabLots_CrabLotId',
                        'CrabLotId',
                        'CrabLots'
                    ),
                    (
                        'FK_CrabLotStockingSummaries_FarmingAreas_FarmingAreaId',
                        'FarmingAreaId',
                        'FarmingAreas'
                    )
            ) AS foreign_keys(
                constraint_name,
                column_name,
                principal_name
            )
        LOOP
            principal_table :=
                to_regclass(
                    format(
                        'be.%I',
                        item.principal_name
                    )
                );

            SELECT a.attnum
            INTO column_number
            FROM pg_attribute a
            WHERE a.attrelid = summary_table
              AND a.attname = item.column_name
              AND NOT a.attisdropped;

            SELECT a.attnum
            INTO principal_column_number
            FROM pg_attribute a
            WHERE a.attrelid = principal_table
              AND a.attname = 'Id'
              AND NOT a.attisdropped;

            IF NOT EXISTS (
                SELECT 1
                FROM pg_constraint c
                WHERE c.conrelid = summary_table
                  AND c.conname =
                    item.constraint_name
            ) THEN
                EXECUTE format(
                    'ALTER TABLE
                        be."CrabLotStockingSummaries"
                     ADD CONSTRAINT %I
                     FOREIGN KEY (%I)
                     REFERENCES be.%I ("Id")
                     ON DELETE RESTRICT',
                    item.constraint_name,
                    item.column_name,
                    item.principal_name
                );
            END IF;

            IF NOT EXISTS (
                SELECT 1
                FROM pg_constraint c
                WHERE c.conrelid = summary_table
                  AND c.conname =
                    item.constraint_name
                  AND c.contype = 'f'
                  AND c.confrelid = principal_table
                  AND c.conkey =
                    ARRAY[column_number]::smallint[]
                  AND c.confkey =
                    ARRAY[principal_column_number]::smallint[]
                  AND c.confdeltype = 'r'
                  AND c.confupdtype = 'a'
                  AND c.confmatchtype = 's'
                  AND c.convalidated
                  AND NOT c.condeferrable
                  AND NOT c.condeferred
            ) THEN
                RAISE EXCEPTION
                    'WF08: Incompatible foreign key %.',
                    item.constraint_name;
            END IF;
        END LOOP;

        --------------------------------------------------
        -- 10. Create a temporary reference table.
        --
        -- PostgreSQL normalizes expressions through
        -- its own parser. This avoids comparing raw
        -- SQL text with catalog-deparsed expressions.
        --------------------------------------------------

        CREATE TEMP TABLE
            wf08_summary_schema_reference
        (
            LIKE be."CrabLotStockingSummaries"
        )
        ON COMMIT DROP;

        reference_table :=
            'pg_temp.wf08_summary_schema_reference'
                ::regclass;

        --------------------------------------------------
        -- 11. Reconcile seven check constraints.
        --------------------------------------------------

        FOR item IN
            SELECT *
            FROM (
                VALUES
                (
                    'CK_CrabLotStockingSummaries_Counts',
                    $check$
                    "RegisteredCount" > 0
                    AND "BoxCount" > 0
                    AND "BoxCount" <= "RegisteredCount"
                    $check$
                ),
                (
                    'CK_CrabLotStockingSummaries_DraftMetadata',
                    $check$
                    "Status" <> 'Draft'
                    OR
                    (
                        "SubmittedByUserId" IS NULL
                        AND "SubmittedAt" IS NULL
                        AND "ReviewedByUserId" IS NULL
                        AND "ReviewedAt" IS NULL
                        AND "ReviewNotes" IS NULL
                    )
                    $check$
                ),
                (
                    'CK_CrabLotStockingSummaries_Fingerprint',
                    $check$
                    "SourceFingerprint" ~ '^[0-9a-f]{64}$'
                    $check$
                ),
                (
                    'CK_CrabLotStockingSummaries_Revision',
                    $check$
                    "Revision" > 0
                    $check$
                ),
                (
                    'CK_CrabLotStockingSummaries_SubmissionMetadata',
                    $check$
                    (
                        "SubmittedByUserId" IS NULL
                        AND "SubmittedAt" IS NULL
                    )
                    OR
                    (
                        "SubmittedByUserId" IS NOT NULL
                        AND "SubmittedAt" IS NOT NULL
                    )
                    $check$
                ),
                (
                    'CK_CrabLotStockingSummaries_TotalWeight',
                    $check$
                    "TotalInitialWeightGram" > 0
                    $check$
                ),
                (
                    'CK_CrabLotStockingSummaries_Version',
                    $check$
                    "ConcurrencyVersion" >= 0
                    $check$
                )
            ) AS checks(
                constraint_name,
                check_expression
            )
        LOOP
            EXECUTE format(
                'ALTER TABLE
                    pg_temp.wf08_summary_schema_reference
                 ADD CONSTRAINT %I CHECK (%s)',
                item.constraint_name,
                item.check_expression
            );

            SELECT pg_get_expr(
                c.conbin,
                c.conrelid
            )
            INTO expected_definition
            FROM pg_constraint c
            WHERE c.conrelid = reference_table
              AND c.conname =
                item.constraint_name;

            IF NOT EXISTS (
                SELECT 1
                FROM pg_constraint c
                WHERE c.conrelid = summary_table
                  AND c.conname =
                    item.constraint_name
            ) THEN
                EXECUTE format(
                    'ALTER TABLE
                        be."CrabLotStockingSummaries"
                     ADD CONSTRAINT %I CHECK (%s)',
                    item.constraint_name,
                    item.check_expression
                );
            END IF;

            SELECT pg_get_expr(
                c.conbin,
                c.conrelid
            )
            INTO actual_definition
            FROM pg_constraint c
            WHERE c.conrelid = summary_table
              AND c.conname =
                item.constraint_name
              AND c.contype = 'c'
              AND c.convalidated
              AND NOT c.connoinherit;

            IF NOT FOUND
               OR actual_definition
                    IS DISTINCT FROM
                    expected_definition
            THEN
                RAISE EXCEPTION
                    'WF08: Incompatible check constraint %.',
                    item.constraint_name;
            END IF;
        END LOOP;

        --------------------------------------------------
        -- 12. Reconcile seven canonical indexes.
        --------------------------------------------------

        FOR item IN
            SELECT *
            FROM (
                VALUES
                (
                    'IX_CrabLotStockingSummaries_CrabLotId_FarmingAreaId_Revision',
                    '"CrabLotId", "FarmingAreaId", "Revision"',
                    true,
                    NULL::text
                ),
                (
                    'IX_CrabLotStockingSummaries_FarmingAreaId',
                    '"FarmingAreaId"',
                    false,
                    NULL::text
                ),
                (
                    'IX_CrabLotStockingSummaries_GeneratedByUserId',
                    '"GeneratedByUserId"',
                    false,
                    NULL::text
                ),
                (
                    'IX_CrabLotStockingSummaries_ResponsibleManagerId',
                    '"ResponsibleManagerId"',
                    false,
                    NULL::text
                ),
                (
                    'IX_CrabLotStockingSummaries_ReviewedByUserId',
                    '"ReviewedByUserId"',
                    false,
                    NULL::text
                ),
                (
                    'IX_CrabLotStockingSummaries_SubmittedByUserId',
                    '"SubmittedByUserId"',
                    false,
                    NULL::text
                ),
                (
                    'UX_CrabLotStockingSummaries_WorkingAssignment',
                    '"StockingAssignmentId"',
                    true,
                    '"SubmittedAt" IS NULL'
                )
            ) AS indexes(
                index_name,
                index_columns,
                unique_index,
                index_predicate
            )
        LOOP
            -- Build the expected index in the
            -- temporary schema for catalog comparison.

            EXECUTE format(
                'CREATE %s INDEX %I
                 ON pg_temp.wf08_summary_schema_reference
                 USING btree (%s) %s',

                CASE
                    WHEN item.unique_index
                    THEN 'UNIQUE'
                    ELSE ''
                END,

                item.index_name,
                item.index_columns,

                CASE
                    WHEN item.index_predicate IS NULL
                    THEN ''
                    ELSE
                        'WHERE ' ||
                        item.index_predicate
                END
            );

            reference_index :=
                to_regclass(
                    format(
                        'pg_temp.%I',
                        item.index_name
                    )
                );

            existing_object :=
                to_regclass(
                    format(
                        'be.%I',
                        item.index_name
                    )
                );

            IF existing_object IS NULL THEN

                EXECUTE format(
                    'CREATE %s INDEX %I
                     ON be."CrabLotStockingSummaries"
                     USING btree (%s) %s',

                    CASE
                        WHEN item.unique_index
                        THEN 'UNIQUE'
                        ELSE ''
                    END,

                    item.index_name,
                    item.index_columns,

                    CASE
                        WHEN item.index_predicate
                            IS NULL
                        THEN ''
                        ELSE
                            'WHERE ' ||
                            item.index_predicate
                    END
                );

                existing_object :=
                    to_regclass(
                        format(
                            'be.%I',
                            item.index_name
                        )
                    );

            END IF;

            IF NOT EXISTS (
                SELECT 1
                FROM pg_index actual
                JOIN pg_index expected
                    ON expected.indexrelid =
                        reference_index
                JOIN pg_class actual_class
                    ON actual_class.oid =
                        actual.indexrelid
                JOIN pg_class expected_class
                    ON expected_class.oid =
                        expected.indexrelid
                WHERE actual.indexrelid =
                    existing_object
                  AND actual.indrelid = summary_table
                  AND actual.indisvalid
                  AND actual.indisready
                  AND actual.indislive
                  AND actual.indimmediate
                  AND actual.indisunique =
                    expected.indisunique
                  AND NOT actual.indisprimary
                  AND NOT actual.indisexclusion
                  AND actual.indnullsnotdistinct =
                    expected.indnullsnotdistinct
                  AND actual.indnatts =
                    expected.indnatts
                  AND actual.indnkeyatts =
                    expected.indnkeyatts
                  AND actual.indexprs IS NULL
                  AND actual_class.relam =
                    expected_class.relam
                  AND actual.indclass =
                    expected.indclass
                  AND actual.indcollation =
                    expected.indcollation
                  AND actual.indoption =
                    expected.indoption
                  AND pg_get_expr(
                        actual.indpred,
                        actual.indrelid
                      )
                      IS NOT DISTINCT FROM
                      pg_get_expr(
                        expected.indpred,
                        expected.indrelid
                      )
            ) THEN
                RAISE EXCEPTION
                    'WF08: Incompatible index definition %.',
                    item.index_name;
            END IF;

            -- Compare indexed column names and order.
            -- Physical attnums can differ between fresh
            -- and reconciled legacy table layouts.

            IF EXISTS (
                SELECT 1
                FROM pg_index actual
                JOIN pg_index expected
                    ON expected.indexrelid =
                        reference_index
                CROSS JOIN LATERAL generate_series(
                    1,
                    expected.indnatts::integer
                ) AS positions(position)
                WHERE actual.indexrelid =
                    existing_object
                  AND pg_get_indexdef(
                        actual.indexrelid,
                        positions.position,
                        true
                      )
                      IS DISTINCT FROM
                      pg_get_indexdef(
                        expected.indexrelid,
                        positions.position,
                        true
                      )
            ) THEN
                RAISE EXCEPTION
                    'WF08: Incompatible index columns %.',
                    item.index_name;
            END IF;
        END LOOP;

        --------------------------------------------------
        -- 13. Reject unexpected constraints or indexes.
        --------------------------------------------------

        -- PostgreSQL 18 stores table NOT NULL constraints
        -- in pg_constraint. Column nullability is validated
        -- separately through pg_attribute.attnotnull.

        IF (
            SELECT count(*)
            FROM pg_constraint c
            WHERE c.conrelid = summary_table
            AND c.contype <> 'n'
        ) <> 15 THEN
            RAISE EXCEPTION
                'WF08: Unexpected stocking summary constraint inventory.';
        END IF;

        IF (
            SELECT count(*)
            FROM pg_index i
            WHERE i.indrelid = summary_table
        ) <> 8 THEN
            RAISE EXCEPTION
                'WF08: Unexpected stocking summary index inventory.';
        END IF;

        --------------------------------------------------
        -- 14. Remove temporary reference schema object.
        --------------------------------------------------

        DROP TABLE
            pg_temp.wf08_summary_schema_reference;

    END
    $wf08$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261204073604_ReconcileCrabLotStockingSummarySchema') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261204073604_ReconcileCrabLotStockingSummarySchema', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261204140000_AddMoltingServiceSettings') THEN
    CREATE TABLE be."MoltingServiceSettings" (
        "Id" integer NOT NULL,
        "BaseUrl" character varying(300) NOT NULL,
        "ApiKeyCipher" bytea NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        "UpdatedByUserId" uuid,
        CONSTRAINT "PK_MoltingServiceSettings" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261204140000_AddMoltingServiceSettings') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261204140000_AddMoltingServiceSettings', '8.0.0');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261205140000_SeedWorkflowNotificationRules') THEN
    INSERT INTO be."NotificationRules"
    (
        "Id", "FarmingAreaId", "TypeCode", "DisplayName", "IsEnabled",
        "MinSeverity", "RecipientRoles", "ScopeByArea", "ChannelCodes",
        "TitleTemplate", "BodyTemplate", "CreatedAt", "UpdatedAt"
    )
    SELECT
        v.id::uuid,
        NULL,
        v.type_code,
        v.display_name,
        v.is_enabled,
        NULL,
        v.recipient_roles,
        TRUE,
        'in_app,push',
        v.title_template,
        '{message}',
        CURRENT_TIMESTAMP,
        NULL
    FROM
    (
        VALUES
        ('a1000000-0000-4000-8000-000000000001', 'assignment_assigned', 'Staff được giao Assignment', TRUE,  'FarmStaff',   'Assignment mới'),
        ('a1000000-0000-4000-8000-000000000002', 'assignment_changed', 'Assignment bị hủy hoặc giao lại', TRUE, 'FarmStaff', 'Assignment thay đổi'),
        ('a1000000-0000-4000-8000-000000000003', 'assignment_completed', 'Assignment hoàn tất', FALSE, 'FarmManager', 'Assignment hoàn tất'),
        ('a1000000-0000-4000-8000-000000000004', 'harvest_inbound_pending', 'Voucher chờ duyệt nhập kho', TRUE, 'FarmManager', 'Yêu cầu nhập kho'),
        ('a1000000-0000-4000-8000-000000000005', 'outbound_pending_approval', 'Phiếu xuất kho chờ duyệt', TRUE, 'FarmManager', 'Phiếu xuất kho chờ duyệt'),
        ('a1000000-0000-4000-8000-000000000006', 'harvest_inbound_approved', 'Voucher Inbound được duyệt', TRUE, 'FarmStaff', 'Nhập kho đã được duyệt'),
        ('a1000000-0000-4000-8000-000000000007', 'outbound_approved', 'Phiếu xuất kho được duyệt', TRUE, 'FarmStaff', 'Phiếu xuất kho đã được duyệt'),
        ('a1000000-0000-4000-8000-000000000008', 'outbound_rejected', 'Phiếu xuất kho bị từ chối', TRUE, 'FarmStaff', 'Phiếu xuất kho bị từ chối'),
        ('a1000000-0000-4000-8000-000000000009', 'outbound_completed_manager', 'Xuất kho hoàn tất - Manager', TRUE, 'FarmManager', 'Xuất kho hoàn tất'),
        ('a1000000-0000-4000-8000-00000000000a', 'outbound_completed_staff', 'Xuất kho hoàn tất - Staff', TRUE, 'FarmStaff', 'Xuất kho hoàn tất')
    ) AS v(id, type_code, display_name, is_enabled, recipient_roles, title_template)
    WHERE NOT EXISTS
    (
        SELECT 1
        FROM be."NotificationRules" r
        WHERE r."TypeCode" = v.type_code
          AND r."FarmingAreaId" IS NULL
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM be."__EFMigrationsHistory" WHERE "MigrationId" = '20261205140000_SeedWorkflowNotificationRules') THEN
    INSERT INTO be."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261205140000_SeedWorkflowNotificationRules', '8.0.0');
    END IF;
END $EF$;
COMMIT;

