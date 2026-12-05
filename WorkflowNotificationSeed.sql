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

