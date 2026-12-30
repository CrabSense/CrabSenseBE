using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using System.Runtime.ExceptionServices;
using CrabSenseBE.Application.Common;

namespace CrabSenseBE.Infrastructure.Persistence;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    protected override void OnConfiguring(
        DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);

        optionsBuilder.AddInterceptors(
            AuthorizationTransactionInterceptor.Instance);
    }


    // Transaction-scoped persistence protection.
    //
    // The failure state is deliberately independent of
    // EF Core's ChangeTracker and must remain sticky
    // until the owning serializable operation finishes.
    private bool _serializablePersistenceScopeActive;

    private ExceptionDispatchInfo?
        _serializablePersistenceFailure;

    // A context with failed transaction cleanup must
    // not be reused for further persistence operations.
    private bool _persistenceCleanupFailed;


    // Request-bound Staff authorization protection.
    internal sealed record StaffAuthorizationSnapshot(
        Guid UserId,
        string Role,
        int TokenVersion);

    internal StaffAuthorizationSnapshot?
        StaffCommitAuthorization { get; private set; }

    private bool _staffCommitAuthorizationFailed;

    private AutoTransactionBehavior?
        _previousAutoTransactionBehavior;


    /// <summary>
    /// Binds validated operational account authorization to
    /// the current database context for the duration of the request.
    ///
    /// The existing method name is retained for compatibility
    /// with the Staff authorization infrastructure.
    /// </summary>
    public void BeginStaffCommitAuthorization(
        Guid userId,
        UserRole role,
        int tokenVersion)
    {
        if (!Database.IsNpgsql())
        {
            throw new InvalidOperationException(
                "Operational commit authorization requires PostgreSQL.");
        }

        if (userId == Guid.Empty
            || role is not (
                UserRole.FarmStaff or UserRole.FarmManager)
            || tokenVersion < 0)
        {
            throw new InvalidOperationException(
                "The operational authorization snapshot is invalid.");
        }

        if (StaffCommitAuthorization is not null)
        {
            throw new InvalidOperationException(
                "Operational commit authorization is already active.");
        }

        EnsurePersistenceContextUsable();

        _previousAutoTransactionBehavior =
            Database.AutoTransactionBehavior;

        // Ensure implicit SaveChanges operations also participate
        // in transaction commit authorization.
        Database.AutoTransactionBehavior =
            AutoTransactionBehavior.Always;

        _staffCommitAuthorizationFailed = false;

        StaffCommitAuthorization = new StaffAuthorizationSnapshot(
            userId,
            role.ToString(),
            tokenVersion);
    }


    internal void EnsureStaffCommitAuthorizationUsable()
    {
        if (_staffCommitAuthorizationFailed)
        {
            throw AppException.Unauthorized(
                "The operational authorization scope is no longer valid.");
        }
    }

    internal void MarkStaffCommitAuthorizationFailed()
    {
        _staffCommitAuthorizationFailed = true;
    }

    /// <summary>
    /// Releases the request-bound authorization state.
    /// The request must not reuse a failed business transaction.
    /// </summary>
    public void EndStaffCommitAuthorization()
    {
        if (_previousAutoTransactionBehavior.HasValue)
        {
            Database.AutoTransactionBehavior =
                _previousAutoTransactionBehavior.Value;
        }

        if (_staffCommitAuthorizationFailed)
        {
            MarkPersistenceCleanupFailed();
        }

        StaffCommitAuthorization = null;

        _previousAutoTransactionBehavior = null;

        _staffCommitAuthorizationFailed = false;
    }


    internal bool HasActiveSerializablePersistenceScope =>
        _serializablePersistenceScopeActive;


    // Auth
    public DbSet<AppUser> AppUsers => Set<AppUser>();
    public DbSet<FarmManagerAssignment> FarmManagerAssignments => Set<FarmManagerAssignment>();
    public DbSet<FarmStaffAssignment> FarmStaffAssignments => Set<FarmStaffAssignment>();

    // Farm hierarchy (each FarmingArea represents one farm)
    public DbSet<FarmingArea> FarmingAreas => Set<FarmingArea>();
    public DbSet<FarmingRow> FarmingRows => Set<FarmingRow>();
    public DbSet<Box> Boxes => Set<Box>();
    public DbSet<Crab> Crabs => Set<Crab>();
    public DbSet<CrabLot> CrabLots => Set<CrabLot>();
    public DbSet<CrabLotArea> CrabLotAreas => Set<CrabLotArea>();

    public DbSet<CrabLotAreaInspection> CrabLotAreaInspections => Set<CrabLotAreaInspection>();
    public DbSet<CrabLotAreaReviewItem> CrabLotAreaReviewItems =>
        Set<CrabLotAreaReviewItem>();

    // Crab lot inbound inspection.
    public DbSet<CrabLotInspectionAssignment> CrabLotInspectionAssignments =>
        Set<CrabLotInspectionAssignment>();

    public DbSet<CrabLotInspectionReport> CrabLotInspectionReports =>
        Set<CrabLotInspectionReport>();

    // Crab lot stocking authorization.

    public DbSet<CrabLotStockingAssignment> CrabLotStockingAssignments =>
        Set<CrabLotStockingAssignment>();
    public DbSet<CrabLotStockingSummary> CrabLotStockingSummaries
    => Set<CrabLotStockingSummary>();
    public DbSet<OperationLog> OperationLogs => Set<OperationLog>();
    public DbSet<CrabBoxAllocation> CrabBoxAllocations => Set<CrabBoxAllocation>();
    public DbSet<MoltingRecord> MoltingRecords => Set<MoltingRecord>();
    public DbSet<BoxStatusHistory> BoxStatusHistories => Set<BoxStatusHistory>();
    public DbSet<CrabMortalityRecord> CrabMortalityRecords => Set<CrabMortalityRecord>();
    public DbSet<CrabStatusHistory> CrabStatusHistories => Set<CrabStatusHistory>();
    public DbSet<CrabEventCorrection> CrabEventCorrections => Set<CrabEventCorrection>();
    public DbSet<CrabWeightHistory> CrabWeightHistories => Set<CrabWeightHistory>();
    public DbSet<CrabAiAnalysis> CrabAiAnalyses => Set<CrabAiAnalysis>();
    public DbSet<CrabHarvestHistory> CrabHarvestHistories => Set<CrabHarvestHistory>();
    public DbSet<FrozenCrabItem> FrozenCrabItems => Set<FrozenCrabItem>();

    // IoT
    public DbSet<WaterSystem> WaterSystems => Set<WaterSystem>();
    public DbSet<RasComponent> RasComponents => Set<RasComponent>();
    public DbSet<RasEquipment> RasEquipment => Set<RasEquipment>();
    public DbSet<RasEquipmentCatalogItem> RasEquipmentCatalog => Set<RasEquipmentCatalogItem>();
    public DbSet<WaterFlow> WaterFlows => Set<WaterFlow>();
    public DbSet<Sensor> Sensors => Set<Sensor>();
    public DbSet<SensorCalibration> SensorCalibrations => Set<SensorCalibration>();
    public DbSet<SensorDiagnosticRun> SensorDiagnosticRuns => Set<SensorDiagnosticRun>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<DeviceConnectionEvent> DeviceConnectionEvents => Set<DeviceConnectionEvent>();
    public DbSet<DeviceMonitoringState> DeviceMonitoringStates => Set<DeviceMonitoringState>();
    public DbSet<DeviceMonitoringPolicy> DeviceMonitoringPolicies => Set<DeviceMonitoringPolicy>();
    public DbSet<DeviceHealthEvent> DeviceHealthEvents => Set<DeviceHealthEvent>();
    public DbSet<MonitoringWorkerState> MonitoringWorkerStates => Set<MonitoringWorkerState>();
    public DbSet<DeviceMaintenanceWindow> DeviceMaintenanceWindows => Set<DeviceMaintenanceWindow>();
    public DbSet<ControllerPort> ControllerPorts => Set<ControllerPort>();
    public DbSet<ControllerEvent> ControllerEvents => Set<ControllerEvent>();
    public DbSet<WaterMeasurement> WaterMeasurements => Set<WaterMeasurement>();
    public DbSet<WaterBenchSensorDiagnostic> WaterBenchSensorDiagnostics => Set<WaterBenchSensorDiagnostic>();
    public DbSet<WaterBenchStation> WaterBenchStations => Set<WaterBenchStation>();
    public DbSet<WaterBenchEvidence> WaterBenchEvidence => Set<WaterBenchEvidence>();
    public DbSet<WaterBenchResultAssessment> WaterBenchResultAssessments => Set<WaterBenchResultAssessment>();
    public DbSet<WaterBenchAiAttempt> WaterBenchAiAttempts => Set<WaterBenchAiAttempt>();
    public DbSet<WaterBenchOperatorCommand> WaterBenchOperatorCommands => Set<WaterBenchOperatorCommand>();
    public DbSet<WaterBenchControlSnapshot> WaterBenchControlSnapshots => Set<WaterBenchControlSnapshot>();
    public DbSet<WaterAssayChannel> WaterAssayChannels => Set<WaterAssayChannel>();
    public DbSet<WaterAnalysisBatch> WaterAnalysisBatches => Set<WaterAnalysisBatch>();
    public DbSet<WaterAnalysisSchedule> WaterAnalysisSchedules => Set<WaterAnalysisSchedule>();
    public DbSet<WaterTrainingSample> WaterTrainingSamples => Set<WaterTrainingSample>();
    public DbSet<WaterCalibrationCheck> WaterCalibrationChecks => Set<WaterCalibrationCheck>();
    public DbSet<WaterColorCalibration> WaterColorCalibrations => Set<WaterColorCalibration>();
    public DbSet<WaterAnalysisRun> WaterAnalysisRuns => Set<WaterAnalysisRun>();
    public DbSet<Hdf5Upload> Hdf5Uploads => Set<Hdf5Upload>();

    // Alerts
    public DbSet<AlertThreshold> AlertThresholds => Set<AlertThreshold>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationChannel> NotificationChannels => Set<NotificationChannel>();
    public DbSet<NotificationRule> NotificationRules => Set<NotificationRule>();
    public DbSet<NotificationDelivery> NotificationDeliveries => Set<NotificationDelivery>();
    public DbSet<UserPushToken> UserPushTokens => Set<UserPushToken>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();

    // Harvest / Frozen / QR
    public DbSet<HarvestVoucher> HarvestVouchers => Set<HarvestVoucher>();
    public DbSet<HarvestLine> HarvestLines => Set<HarvestLine>();
    public DbSet<HarvestApprovedLine> HarvestApprovedLines => Set<HarvestApprovedLine>();
    public DbSet<FrozenLot> FrozenLots => Set<FrozenLot>();
    public DbSet<FrozenStorageTransaction> FrozenStorageTransactions => Set<FrozenStorageTransaction>();
    public DbSet<FrozenInventoryAdjustment> FrozenInventoryAdjustments => Set<FrozenInventoryAdjustment>();
    public DbSet<FrozenInventoryOpeningBalance> FrozenInventoryOpeningBalances =>
        Set<FrozenInventoryOpeningBalance>();
    public DbSet<QrCode> QrCodes => Set<QrCode>();
    public DbSet<TraceabilityLink> TraceabilityLinks => Set<TraceabilityLink>();
    public DbSet<HarvestAssignment> HarvestAssignments
    => Set<HarvestAssignment>();

    public DbSet<HarvestAssignmentLine> HarvestAssignmentLines
        => Set<HarvestAssignmentLine>();
    public DbSet<HarvestWeightReview> HarvestWeightReviews => Set<HarvestWeightReview>();
    // 2026-12-01 10:03 (+07): việc kiểm tra hộp.
    public DbSet<BoxInspectionAssignment> BoxInspectionAssignments => Set<BoxInspectionAssignment>();

    // Sales / Market
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<PriceList> PriceLists => Set<PriceList>();
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();
    public DbSet<SalesOrderLine> SalesOrderLines => Set<SalesOrderLine>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<FarmSettings> FarmSettings => Set<FarmSettings>();

    // AI
    public DbSet<AiModelVersion> AiModelVersions => Set<AiModelVersion>();
    // 2026-12-04 13:53 (+07): cấu hình dịch vụ AI cua lột lưu từ FE.
    public DbSet<MoltingServiceSetting> MoltingServiceSettings => Set<MoltingServiceSetting>();
    public DbSet<AiCameraAssignment> AiCameraAssignments => Set<AiCameraAssignment>();
    public DbSet<AiInferenceJob> AiInferenceJobs => Set<AiInferenceJob>();
    public DbSet<AiDetection> AiDetections => Set<AiDetection>();
    public DbSet<AiFeedback> AiFeedbacks => Set<AiFeedback>();
    public DbSet<AiRecommendation> AiRecommendations => Set<AiRecommendation>();
    public DbSet<Inspection> Inspections => Set<Inspection>();
    public DbSet<FarmOperation> FarmOperations => Set<FarmOperation>();
    public DbSet<SaleTransaction> SaleTransactions => Set<SaleTransaction>();
    public DbSet<ScheduledFarmTask> ScheduledFarmTasks => Set<ScheduledFarmTask>();
    public DbSet<FeedingEvent> FeedingEvents => Set<FeedingEvent>();
    public DbSet<ObservationEvent> ObservationEvents => Set<ObservationEvent>();
    public DbSet<TrainingLabel> TrainingLabels => Set<TrainingLabel>();
    public DbSet<SyncInboxItem> SyncInboxItems => Set<SyncInboxItem>();
    public DbSet<EdgeCommand> EdgeCommands => Set<EdgeCommand>();
    public DbSet<CameraRail> CameraRails => Set<CameraRail>();
    public DbSet<RailBoxSlot> RailBoxSlots => Set<RailBoxSlot>();
    public DbSet<RailCaptureRequest> RailCaptureRequests => Set<RailCaptureRequest>();
    public DbSet<RailCaptureSchedule> RailCaptureSchedules => Set<RailCaptureSchedule>();
    public DbSet<RailCaptureRun> RailCaptureRuns => Set<RailCaptureRun>();
    public DbSet<FarmKiosk> FarmKiosks => Set<FarmKiosk>();
    public DbSet<KioskArchivePolicy> KioskArchivePolicies => Set<KioskArchivePolicy>();
    public DbSet<KioskHdf5File> KioskHdf5Files => Set<KioskHdf5File>();
    public DbSet<KioskProvisioningCode> KioskProvisioningCodes => Set<KioskProvisioningCode>();
    public DbSet<KioskCredential> KioskCredentials => Set<KioskCredential>();
    public DbSet<CameraRecordingSetting> CameraRecordingSettings => Set<CameraRecordingSetting>();
    public DbSet<CameraSchedule> CameraSchedules => Set<CameraSchedule>();
    public DbSet<CameraScheduleAssignment> CameraScheduleAssignments => Set<CameraScheduleAssignment>();
    public DbSet<CameraScheduleSlot> CameraScheduleSlots => Set<CameraScheduleSlot>();
    public DbSet<CameraRecordingExecution> CameraRecordingExecutions => Set<CameraRecordingExecution>();
    public DbSet<CameraRecordingAgent> CameraRecordingAgents => Set<CameraRecordingAgent>();
    public DbSet<AiManagedService> AiManagedServices => Set<AiManagedService>();
    public DbSet<BackupScheduleSetting> BackupScheduleSettings => Set<BackupScheduleSetting>();
    public DbSet<SystemDeployment> SystemDeployments => Set<SystemDeployment>();
    public DbSet<ServiceApiKey> ServiceApiKeys => Set<ServiceApiKey>();
    public DbSet<SecurityPolicySetting> SecurityPolicySettings => Set<SecurityPolicySetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<HarvestWeightReview>(entity =>
        {
            entity.Property(x => x.CrabCode).HasMaxLength(100);
            entity.Property(x => x.Status).HasMaxLength(20);
            entity.Property(x => x.Note).HasMaxLength(1000);
            entity.Property(x => x.ReviewNote).HasMaxLength(1000);
            entity.HasIndex(x => new { x.FarmingAreaId, x.Status });
            entity.HasIndex(x => new { x.CrabId, x.AssignmentLineId, x.SubmittedByUserId, x.CreatedAt });
        });

        // Schema riêng — không đụng bảng Cap_Ras snake_case trong public
        modelBuilder.HasDefaultSchema("be");
        modelBuilder.Entity<KioskArchivePolicy>().HasOne<FarmKiosk>()
            .WithOne().HasForeignKey<KioskArchivePolicy>(p => p.Id).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<KioskArchivePolicy>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<KioskHdf5File>().HasIndex(x => new { x.FarmingAreaId, x.FromUtc });
        modelBuilder.Entity<KioskHdf5File>().HasIndex(x => new { x.KioskId, x.FileId }).IsUnique();

        modelBuilder.Entity<FarmHarvestSizeVersion>(entity =>
        {
            entity.ToTable("FarmHarvestSizeVersions", table => table.HasCheckConstraint(
                "CK_FarmHarvestSizeVersions_ThresholdOrder",
                """
                "SmallMinGram" > 0 AND "SmallMinGram" < "SmallMaxGram"
                AND "SmallMaxGram" < "MediumMaxGram" AND "MediumMaxGram" < "LargeMaxGram"
                AND "LargeMaxGram" < "ExtraLargeMaxGram"
                """.ReplaceLineEndings("\n")));
            entity.HasIndex(x => new { x.FarmId, x.Version }).IsUnique()
                .HasDatabaseName("UX_FarmHarvestSizeVersions_Farm_Version");
            entity.HasOne<FarmingArea>().WithMany().HasForeignKey(x => x.FarmId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.AppliedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(x => x.SmallMinGram).HasPrecision(10, 2);
            entity.Property(x => x.SmallMaxGram).HasPrecision(10, 2);
            entity.Property(x => x.MediumMaxGram).HasPrecision(10, 2);
            entity.Property(x => x.LargeMaxGram).HasPrecision(10, 2);
            entity.Property(x => x.ExtraLargeMaxGram).HasPrecision(10, 2);
        });
        modelBuilder.Entity<HarvestAssignmentLine>().HasOne<FarmHarvestSizeVersion>().WithMany()
            .HasForeignKey(x => x.SizeConfigVersionId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<HarvestLine>().HasOne<FarmHarvestSizeVersion>().WithMany()
            .HasForeignKey(x => x.SizeConfigVersionId).OnDelete(DeleteBehavior.Restrict);
        WaterBenchModel.Configure(modelBuilder);
        modelBuilder.Entity<WaterTrainingSample>().HasOne<WaterColorCalibration>().WithMany().HasForeignKey(x => x.CalibrationId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterTrainingSample>().HasOne<MediaAsset>().WithMany().HasForeignKey(x => x.MediaId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterTrainingSample>().HasOne<FarmingArea>().WithMany().HasForeignKey(x => x.FarmingAreaId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterTrainingSample>().Property(x => x.ImageSha256).HasMaxLength(64);
        modelBuilder.Entity<WaterTrainingSample>().HasIndex(x => new { x.FarmingAreaId, x.ImageSha256 }).IsUnique();
        modelBuilder.Entity<WaterTrainingSample>().HasIndex(x => x.MediaId).IsUnique();
        modelBuilder.Entity<WaterTrainingSample>().HasIndex(x => new { x.CalibrationId, x.PreparationId });

        modelBuilder.Entity<WaterCalibrationCheck>().HasIndex(x => x.MediaId).IsUnique();
        modelBuilder.Entity<WaterCalibrationCheck>().Property(x => x.ImageSha256).HasMaxLength(64);
        modelBuilder.Entity<WaterCalibrationCheck>().HasIndex(x => new { x.CalibrationId, x.ImageSha256 }).IsUnique();
        modelBuilder.Entity<WaterCalibrationCheck>().HasIndex(x => new { x.CalibrationId, x.CreatedAt });
        modelBuilder.Entity<WaterCalibrationCheck>().HasOne<WaterColorCalibration>().WithMany().HasForeignKey(x => x.CalibrationId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterCalibrationCheck>().HasOne<MediaAsset>().WithMany().HasForeignKey(x => x.MediaId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterAnalysisRun>().Property(x => x.SampleSha256).HasMaxLength(64);
        modelBuilder.Entity<WaterAnalysisRun>().HasIndex(x => new { x.FarmingAreaId, x.SampleSha256 }).IsUnique();

        modelBuilder.Entity<WaterAssayChannel>().HasIndex(x => new { x.BatchId, x.Analyte }).IsUnique();
        modelBuilder.Entity<WaterAssayChannel>().HasIndex(x => x.CapturedMediaId).IsUnique();
        modelBuilder.Entity<WaterAssayChannel>().HasOne<WaterAnalysisBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterAssayChannel>().HasOne<WaterColorCalibration>().WithMany().HasForeignKey(x => x.CalibrationId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterAssayChannel>().HasOne<MediaAsset>().WithMany().HasForeignKey(x => x.CapturedMediaId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterAssayChannel>().Property(x => x.StepIndex).IsConcurrencyToken();
        modelBuilder.Entity<WaterAssayChannel>().Property(x => x.State).IsConcurrencyToken();
        modelBuilder.Entity<WaterAnalysisBatch>().HasIndex(x => x.FarmingAreaId).IsUnique().HasFilter("\"Status\" = 'waiting_samples'");
        modelBuilder.Entity<WaterAnalysisBatch>().HasOne<FarmingArea>().WithMany().HasForeignKey(x => x.FarmingAreaId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterAnalysisBatch>().Property(x => x.Status).IsConcurrencyToken();
        modelBuilder.Entity<WaterAnalysisSchedule>().HasIndex(x => x.FarmingAreaId).IsUnique();
        modelBuilder.Entity<WaterAnalysisSchedule>().HasOne<FarmingArea>().WithMany().HasForeignKey(x => x.FarmingAreaId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterAnalysisSchedule>().Property(x => x.NextRunAt).IsConcurrencyToken();
        modelBuilder.Entity<WaterAnalysisRun>().HasOne<WaterAnalysisBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterAnalysisRun>().HasIndex(x => new { x.BatchId, x.Analyte }).IsUnique();
        modelBuilder.Entity<WaterColorCalibration>().HasIndex(x => new { x.FarmingAreaId, x.Analyte });
        modelBuilder.Entity<WaterColorCalibration>().HasOne<FarmingArea>().WithMany().HasForeignKey(x => x.FarmingAreaId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterColorCalibration>().HasOne<Device>().WithMany().HasForeignKey(x => x.CameraDeviceId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterAnalysisRun>().HasOne<WaterColorCalibration>().WithMany().HasForeignKey(x => x.CalibrationId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterAnalysisRun>().HasIndex(x => x.SampleMediaId).IsUnique();
        modelBuilder.Entity<WaterAnalysisRun>().HasOne<MediaAsset>().WithMany().HasForeignKey(x => x.SampleMediaId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AiManagedService>().Property(x => x.CommandId).IsConcurrencyToken();
        modelBuilder.Entity<AiModelVersion>().HasIndex(x => new { x.AiServiceId, x.Version }).IsUnique();
        // 2026-12-04 13:53 (+07): khóa chính cố định Id = 1, chỉ có một dòng cấu hình.
        modelBuilder.Entity<MoltingServiceSetting>().Property(x => x.Id).ValueGeneratedNever();
        modelBuilder.Entity<MoltingServiceSetting>().Property(x => x.BaseUrl).HasMaxLength(300);
        modelBuilder.Entity<MoltingServiceSetting>().Property(x => x.ApiKeyCipher).HasColumnType("bytea");
        modelBuilder.Entity<AiCameraAssignment>().HasIndex(x => new { x.AiServiceId, x.DeviceId }).IsUnique();
        modelBuilder.Entity<AiInferenceJob>().HasIndex(x => new { x.AiServiceId, x.MediaId, x.ModelVersionId }).IsUnique();
        modelBuilder.Entity<AiInferenceJob>().HasIndex(x => new { x.AiServiceId, x.Status, x.CreatedAt });
        modelBuilder.Entity<AiInferenceJob>().Property(x => x.LeaseId).IsConcurrencyToken();
        modelBuilder.Entity<AiDetection>().HasIndex(x => x.InferenceJobId).IsUnique();
        modelBuilder.Entity<AiDetection>().HasIndex(x => x.AiServiceId);
        modelBuilder.Entity<AiModelVersion>().HasOne<AiManagedService>().WithMany().HasForeignKey(x => x.AiServiceId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AiCameraAssignment>().HasOne<AiManagedService>().WithMany().HasForeignKey(x => x.AiServiceId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AiCameraAssignment>().HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AiInferenceJob>().HasOne<AiManagedService>().WithMany().HasForeignKey(x => x.AiServiceId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AiInferenceJob>().HasOne<AiModelVersion>().WithMany().HasForeignKey(x => x.ModelVersionId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DeviceConnectionEvent>().HasIndex(x => new { x.SourceType, x.SourceId, x.OccurredAt });
        modelBuilder.Entity<DeviceConnectionEvent>().HasIndex(x => x.OccurredAt);
        modelBuilder.Entity<DeviceConnectionEvent>().HasIndex(x => new { x.FarmingAreaId, x.OccurredAt });
        modelBuilder.Entity<DeviceMonitoringState>().HasIndex(x => new { x.SourceType, x.SourceId }).IsUnique();
        modelBuilder.Entity<DeviceMonitoringPolicy>().HasIndex(x => new { x.SourceType, x.SourceId }).IsUnique();
        modelBuilder.Entity<DeviceMonitoringPolicy>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<DeviceMonitoringPolicy>().Property(x => x.IsInherited).HasDefaultValue(false);
        modelBuilder.Entity<DeviceHealthEvent>().HasIndex(x => new { x.SourceType, x.SourceId, x.OccurredAt });
        modelBuilder.Entity<DeviceHealthEvent>().HasIndex(x => x.OccurredAt);
        modelBuilder.Entity<MonitoringWorkerState>().HasIndex(x => x.WorkerName).IsUnique();
        modelBuilder.Entity<DeviceMaintenanceWindow>().HasIndex(x => new { x.SourceType, x.SourceId, x.StartsAt });
        modelBuilder.Entity<Device>().Property(x => x.CapabilityVersion).HasDefaultValue(0).IsConcurrencyToken();
        modelBuilder.Entity<ControllerEvent>(b =>
        {
            b.Property(x => x.EventKey).HasMaxLength(64);
            b.Property(x => x.Kind).HasMaxLength(24);
            b.Property(x => x.Summary).HasMaxLength(300);
            b.HasIndex(x => new { x.DeviceId, x.EventKey }).IsUnique();
            b.HasIndex(x => new { x.DeviceId, x.Kind, x.CreatedAt });
            b.HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ControllerPort>(b =>
        {
            b.Property(x => x.PortCode).HasMaxLength(64);
            b.Property(x => x.PortType).HasMaxLength(32);
            b.Property(x => x.ActiveLevel).HasMaxLength(8);
            b.Property(x => x.SensorCode).HasMaxLength(128);
            b.Property(x => x.CommissioningStatus).HasMaxLength(16).IsConcurrencyToken();
            b.Property(x => x.ConfigVersion).IsConcurrencyToken();
            b.Property(x => x.IsPresent).IsConcurrencyToken();
            b.Property(x => x.ReportedOn).IsConcurrencyToken();
            b.Property(x => x.LastReportedAt).IsConcurrencyToken();
            b.HasIndex(x => new { x.DeviceId, x.PortCode }).IsUnique();
            b.HasOne(x => x.Device).WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<RasComponent>().HasOne(x => x.ControllerPort).WithMany()
            .HasForeignKey(x => x.ControllerPortId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<RasComponent>().HasIndex(x => x.ControllerPortId).IsUnique();
        modelBuilder.Entity<Sensor>().HasOne(x => x.ControllerPort).WithMany()
            .HasForeignKey(x => x.ControllerPortId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Sensor>().HasIndex(x => x.ControllerPortId).IsUnique();
        modelBuilder.Entity<Sensor>().HasIndex(x => x.SensorCode).IsUnique();
        modelBuilder.Entity<Sensor>().Property(x => x.ConfigurationVersion).IsConcurrencyToken();
        modelBuilder.Entity<Sensor>().HasOne<FarmingArea>().WithMany().HasForeignKey(x => x.FarmingAreaId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Sensor>().HasOne<ControllerPort>().WithMany().HasForeignKey(x => x.BusPortId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Sensor>().HasIndex(x => new { x.BusPortId, x.BusAddress, x.BusRegister }).IsUnique();
        modelBuilder.Entity<SensorCalibration>().HasOne<Sensor>().WithMany().HasForeignKey(x => x.SensorId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SensorCalibration>().HasIndex(x => new { x.SensorId, x.PerformedAt });
        modelBuilder.Entity<SensorDiagnosticRun>().HasOne<Sensor>().WithMany().HasForeignKey(x => x.SensorId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SensorDiagnosticRun>().HasIndex(x => new { x.SensorId, x.CreatedAt });
        modelBuilder.Entity<SensorDiagnosticRun>().HasIndex(x => x.SensorId).IsUnique().HasFilter("\"Status\" = 'Pending'");
        modelBuilder.Entity<SensorDiagnosticRun>().HasIndex(x => new { x.DeviceId, x.Status, x.ExpiresAt });
        modelBuilder.Entity<SensorDiagnosticRun>().Property(x => x.Status).IsConcurrencyToken();

        // Apply all IEntityTypeConfiguration from this assembly
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        modelBuilder.Entity<SyncInboxItem>()
            .HasIndex(item => new { item.ActorUserId, item.IdempotencyKey })
            .IsUnique()
            .HasFilter("\"ActorUserId\" IS NOT NULL");
        modelBuilder.Entity<SyncInboxItem>()
            .HasIndex(item => item.IdempotencyKey)
            .IsUnique()
            .HasFilter("\"ActorUserId\" IS NULL");
        modelBuilder.Entity<SyncInboxItem>()
            .Property(item => item.RequestHash)
            .HasMaxLength(64);
        modelBuilder.Entity<SyncInboxItem>()
            .HasIndex(item => new { item.Status, item.ReceivedAt });
        modelBuilder.Entity<SyncInboxItem>()
            .Property(item => item.PayloadJson)
            .HasColumnType("jsonb");
        modelBuilder.Entity<EdgeCommand>()
            .HasIndex(command => new { command.DeviceCode, command.Status, command.CreatedAt });
        modelBuilder.Entity<EdgeCommand>()
            .HasIndex(command => new { command.DeviceCode, command.CorrelationId })
            .IsUnique();
        modelBuilder.Entity<EdgeCommand>()
            .Property(command => command.CommandSequence)
            .HasDefaultValue(0L)
            .ValueGeneratedOnAdd();
        modelBuilder.Entity<EdgeCommand>()
            .HasIndex(command => command.CommandSequence).IsUnique();
        modelBuilder.Entity<EdgeCommand>()
            .Property(command => command.ConcurrencyVersion)
            .IsConcurrencyToken();
        modelBuilder.Entity<FarmKiosk>()
            .HasIndex(kiosk => kiosk.Code)
            .IsUnique();
        modelBuilder.Entity<KioskProvisioningCode>()
            .HasIndex(code => code.Code);
        // Enum conversions stored as string
        modelBuilder.Entity<AppUser>()
            .Property(u => u.Role)
            .HasConversion(
                v => v.ToString(),
                v => UserRoleParsing.FromStorage(v));
        modelBuilder.Entity<AppUser>()
            .Property(u => u.RefreshTokenVersion)
            .IsConcurrencyToken();
        modelBuilder.Entity<AppUser>()
            .Property(u => u.TokenVersion)
            .IsConcurrencyToken();
        modelBuilder.Entity<AppUser>()
            .HasIndex(u => u.RefreshTokenHash)
            .IsUnique()
            .HasFilter("\"RefreshTokenHash\" IS NOT NULL");
        // Each farming area belongs to one Farm Administrator.
        // Deleting an administrator must not silently remove
        // existing farming area ownership relationships.
        modelBuilder.Entity<AppUser>()
            .HasMany(u => u.ManagedAreas)
            .WithMany(area => area.Administrators)
            .UsingEntity<Dictionary<string, object>>(
                "FarmingAreaAdministrators",

                right => right
                    .HasOne<FarmingArea>()
                    .WithMany()
                    .HasForeignKey("FarmingAreaId")
                    .OnDelete(DeleteBehavior.Cascade),

                left => left
                    .HasOne<AppUser>()
                    .WithMany()
                    .HasForeignKey("UserId")
                    .OnDelete(DeleteBehavior.ClientNoAction),

                join =>
                {
                    join.ToTable(
                        "FarmingAreaAdministrators",
                        "be");

                    join.HasKey(
                        "UserId",
                        "FarmingAreaId");

                    join.HasIndex("FarmingAreaId")
                        .IsUnique();
                });

        modelBuilder.Entity<Alert>()
            .Property(a => a.Severity)
            .HasConversion<string>();

        modelBuilder.Entity<Alert>()
            .Property(a => a.Status)
            .HasConversion<string>();
        modelBuilder.Entity<Alert>()
            .Property(a => a.IncidentType)
            .HasMaxLength(64);
        modelBuilder.Entity<Alert>()
            .Property(a => a.SourceType)
            .HasMaxLength(64);
        modelBuilder.Entity<Alert>()
            .Property(a => a.SourceId)
            .HasMaxLength(128);
        modelBuilder.Entity<Alert>()
            .HasIndex(a => a.FarmingAreaId);
        modelBuilder.Entity<Alert>()
            .HasIndex(a => new
            {
                a.FarmingAreaId,
                a.SourceType,
                a.SourceId,
                a.IncidentType
            })
            .IsUnique()
            .HasFilter(
                "\"SourceType\" IS NOT NULL AND \"SourceId\" IS NOT NULL "
                + "AND \"IncidentType\" IS NOT NULL "
                + "AND \"Status\" IN ('Active', 'Acknowledged', 'InProgress')");

        modelBuilder.Entity<Device>().Property(d => d.CapabilityVersion).IsConcurrencyToken();
        modelBuilder.Entity<Device>().Property(d => d.MacAddress).IsConcurrencyToken();
        modelBuilder.Entity<Device>()
            .Property(d => d.Status)
            .HasConversion<string>();
        modelBuilder.Entity<Device>()
            .HasOne(d => d.FarmingArea)
            .WithMany()
            .HasForeignKey(d => d.FarmingAreaId)
            .OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<Device>()
            .HasIndex(d => d.FarmingAreaId);
        modelBuilder.Entity<Device>()
            .Property(d => d.MacAddress)
            .HasMaxLength(64);
        modelBuilder.Entity<Device>()
            .Property(d => d.IpAddress)
            .HasMaxLength(64);
        modelBuilder.Entity<Device>()
            .Property(d => d.Resolution)
            .HasMaxLength(32);
        modelBuilder.Entity<Device>()
            .Property(d => d.InstallationLocation)
            .HasMaxLength(200);
        modelBuilder.Entity<Device>()
            .Property(d => d.Notes)
            .HasMaxLength(500);
        // Gắn theo dãy: không tạo FK để xoá dãy không kéo theo thiết bị/cảm biến.
        modelBuilder.Entity<Device>()
            .HasIndex(d => d.FarmingRowId);
        modelBuilder.Entity<Sensor>()
            .HasIndex(s => s.FarmingRowId);

        modelBuilder.Entity<WaterAnalysisRun>()
            .HasIndex(r => new { r.FarmingAreaId, r.StartedAt });
        modelBuilder.Entity<WaterAnalysisRun>()
            .HasIndex(r => r.FarmingAreaId)
            .IsUnique()
            .HasFilter("\"Status\" IN ('running', 'stopping')");
        modelBuilder.Entity<WaterAnalysisRun>()
            .HasOne(r => r.FarmingArea)
            .WithMany()
            .HasForeignKey(r => r.FarmingAreaId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.Status)
            .HasMaxLength(32)
            .IsConcurrencyToken();
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.CurrentStep)
            .IsConcurrencyToken();
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.AwaitingEvent)
            .IsConcurrencyToken();
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.LastStepAt)
            .IsConcurrencyToken();
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.Source)
            .HasMaxLength(64);
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.Analyte)
            .HasMaxLength(16);
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.SampleSource)
            .HasMaxLength(32);
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.SampleLocation)
            .HasMaxLength(128);
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.Notes)
            .HasMaxLength(500);
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.TestCode)
            .HasMaxLength(32);
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.PerformedBy)
            .HasMaxLength(128);
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.ControllerId)
            .HasMaxLength(64);
        modelBuilder.Entity<WaterAnalysisRun>()
            .Property(r => r.CameraId)
            .HasMaxLength(64);

        modelBuilder.Entity<SalesOrder>()
            .Property(o => o.Status)
            .HasConversion<string>();

        modelBuilder.Entity<Payment>()
            .Property(p => p.Status)
            .HasConversion<string>();

        modelBuilder.Entity<Invoice>()
            .Property(i => i.PaymentStatus)
            .HasConversion<string>();

        modelBuilder.Entity<FrozenLot>()
            .Property(f => f.Status)
            .HasConversion<string>();
        modelBuilder.Entity<FrozenLot>()
            .Property(f => f.ConcurrencyVersion)
            .IsConcurrencyToken();
        modelBuilder.Entity<QrCode>()
            .Property(q => q.ApprovalStatus)
            .HasConversion<string>().IsConcurrencyToken();
        modelBuilder.Entity<QrCode>()
            .Property(q => q.RejectionReason)
            .HasMaxLength(500);
        modelBuilder.Entity<QrCode>()
            .Property(q => q.DecisionReason)
            .HasMaxLength(500);
        modelBuilder.Entity<QrCode>()
            .HasIndex(q => new { q.ApprovalStatus, q.IsActive });
        // Traceability QR identifiers must remain unique across
        // crab, box, frozen-lot and harvest-voucher identities.
        modelBuilder.Entity<QrCode>()
            .HasIndex(q => q.Code)
            .IsUnique()
            .HasDatabaseName("UX_QrCodes_Code");
        // Crab traceability records may optionally reference
        // an individual crab.
        //
        // Do not cascade-delete historical QR identities or
        // silently clear their crab references.
        // Reuse the existing optional Crab navigation and
        // prevent automatic removal of historical QR references.
        modelBuilder.Entity<QrCode>()
            .HasOne(q => q.Crab)
            .WithMany()
            .HasForeignKey(q => q.CrabId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.ClientNoAction)
            .HasConstraintName("FK_QrCodes_Crabs_CrabId");
        modelBuilder.Entity<CrabEventCorrection>(entity =>
        {
            entity.Property(x => x.EventType).HasMaxLength(32);
            entity.Property(x => x.Action).HasMaxLength(32);
            entity.Property(x => x.Reason).HasMaxLength(500);
            entity.HasIndex(x => new { x.EventType, x.EventId, x.CorrectedAt });
            entity.HasOne(x => x.Crab)
                .WithMany()
                .HasForeignKey(x => x.CrabId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<FrozenLot>().Property(x => x.CapacityKg).HasPrecision(12, 3);

        // Giữ index khu cho truy vấn các lot, kể cả lot đã đóng.
        modelBuilder.Entity<FrozenLot>()
            .HasIndex(x => x.FarmingAreaId);
        // Mỗi khu chỉ có tối đa một lot đang mở để nhận cua.
        modelBuilder.Entity<FrozenLot>()
            .HasIndex(x => x.FarmingAreaId, "IX_FrozenLots_OneOpenPerArea")
            .IsUnique()
            .HasFilter("\"IsOpenForInbound\" = TRUE");
        modelBuilder.Entity<FrozenLot>()
            .HasOne(f => f.FarmingArea)
            .WithMany()
            .HasForeignKey(f => f.FarmingAreaId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<FrozenStorageTransaction>(entity =>
        {
            entity.Property(x => x.Type).HasConversion<string>();
            entity.Property(x => x.Status).HasConversion<string>();
            entity.Property(x => x.RequestedWeightKg).HasPrecision(12, 3);
            entity.Property(x => x.ApprovedWeightKg).HasPrecision(12, 3);
            entity.Property(x => x.ActualWeightKg).HasPrecision(12, 3);
            entity.Property(x => x.WeightVarianceKg).HasPrecision(12, 3);
            entity.Property(x => x.TransactionCode).HasMaxLength(32);
            entity.Property(x => x.RejectionReason).HasMaxLength(500);
            entity.Property(x => x.CancellationReason).HasMaxLength(500);
            entity.Property(x => x.VarianceReason).HasMaxLength(500);
            entity.Property(x => x.ConcurrencyVersion).IsConcurrencyToken();
            entity.HasIndex(x => x.TransactionCode).IsUnique();
            entity.HasIndex(x => new { x.FarmingAreaId, x.Status });
            entity.HasIndex(x => x.HarvestVoucherId);
            entity.HasOne(x => x.FrozenLot)
                .WithMany(x => x.StorageTransactions)
                .HasForeignKey(x => x.FrozenLotId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.HarvestVoucher)
                .WithMany()
                .HasForeignKey(x => x.HarvestVoucherId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.FarmingArea)
                .WithMany()
                .HasForeignKey(x => x.FarmingAreaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FrozenInventoryAdjustment>(entity =>
        {
            entity.Property(x => x.WeightDeltaKg).HasPrecision(12, 3);
            entity.Property(x => x.WeightBeforeKg).HasPrecision(12, 3);
            entity.Property(x => x.WeightAfterKg).HasPrecision(12, 3);
            entity.HasIndex(x => x.FrozenStorageTransactionId).IsUnique();
            entity.HasIndex(x => new { x.FarmingAreaId, x.CreatedAt });
            entity.HasIndex(x => new { x.FrozenLotId, x.CreatedAt });
            entity.HasOne(x => x.FrozenLot)
                .WithMany()
                .HasForeignKey(x => x.FrozenLotId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.FrozenStorageTransaction)
                .WithMany(x => x.Adjustments)
                .HasForeignKey(x => x.FrozenStorageTransactionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FrozenInventoryOpeningBalance>(entity =>
        {
            entity.Property(x => x.OpeningWeightKg).HasPrecision(12, 3);
            entity.Property(x => x.Source).HasMaxLength(128);
            entity.Property(x => x.VerificationNote).HasMaxLength(500);
            entity.Property(x => x.VerificationStatus).HasConversion<string>();
            entity.HasIndex(x => x.FrozenLotId).IsUnique();
            entity.HasIndex(x => new { x.FarmingAreaId, x.VerificationStatus });
            entity.HasOne(x => x.FrozenLot)
                .WithMany()
                .HasForeignKey(x => x.FrozenLotId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.FarmingArea)
                .WithMany()
                .HasForeignKey(x => x.FarmingAreaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<HarvestVoucher>()
            .Property(h => h.Status)
            .HasConversion<string>();
        modelBuilder.Entity<HarvestVoucher>()
            .HasIndex(h => h.FarmingAreaId);
        modelBuilder.Entity<HarvestVoucher>()
            .Property(h => h.RejectionReason)
            .HasMaxLength(500);

        modelBuilder.Entity<SalesOrder>()
            .Property(o => o.PaymentStatus)
            .HasConversion<string>();
        modelBuilder.Entity<SalesOrder>()
            .HasIndex(o => o.FarmingAreaId);
        modelBuilder.Entity<FarmSettings>()
            .HasIndex(x => new { x.FarmingAreaId, x.Key }).IsUnique()
            .HasFilter("\"FarmingAreaId\" IS NOT NULL");
        modelBuilder.Entity<FarmSettings>().HasOne<FarmingArea>().WithMany().HasForeignKey(x => x.FarmingAreaId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Customer>()
            .HasIndex(c => c.FarmingAreaId);
        modelBuilder.Entity<Customer>()
            .HasOne<FarmingArea>().WithMany().HasForeignKey(c => c.FarmingAreaId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<FarmingArea>()
            .Property(a => a.Status)
            .HasConversion<string>();

        modelBuilder.Entity<FarmingArea>()
            .Property(a => a.Code)
            .HasMaxLength(32);

        modelBuilder.Entity<FarmingArea>()
            .Property(a => a.Location)
            .HasMaxLength(256);

        modelBuilder.Entity<FarmingArea>()
            .HasIndex(a => a.Code)
            .IsUnique();

        modelBuilder.Entity<FarmingArea>()
            .Property(a => a.AreaSquareMeters)
            .HasPrecision(12, 2);

        modelBuilder.Entity<FarmingArea>(b =>
        {
            b.Property(a => a.CommuneCode).HasMaxLength(5);
            b.Property(a => a.LengthMeters).HasPrecision(8, 3);
            b.Property(a => a.WidthMeters).HasPrecision(8, 3);
            b.Property(a => a.HeightMeters).HasPrecision(8, 3);
        });

        // Farm map layout: ratios 0–1 on the map image.
        modelBuilder.Entity<FarmingArea>(b =>
        {
            b.Property(a => a.MapX1).HasPrecision(7, 4);
            b.Property(a => a.MapY1).HasPrecision(7, 4);
            b.Property(a => a.MapX2).HasPrecision(7, 4);
            b.Property(a => a.MapY2).HasPrecision(7, 4);
        });
        modelBuilder.Entity<FarmingRow>(b =>
        {
            b.Property(r => r.MapX).HasPrecision(7, 4);
            b.Property(r => r.MapY).HasPrecision(7, 4);
        });
        modelBuilder.Entity<Box>(b =>
        {
            b.HasIndex(x => x.FarmingRowId);
            b.HasIndex(x => new { x.FarmingRowId, x.TierNumber, x.ColumnNumber })
                .IsUnique().HasDatabaseName("UX_Boxes_RackPosition");
            b.ToTable(t => t.HasCheckConstraint("CK_Boxes_RackPosition",
                """("TierNumber" IS NULL AND "ColumnNumber" IS NULL) OR ("TierNumber" IS NOT NULL AND "ColumnNumber" IS NOT NULL AND "TierNumber" > 0 AND "ColumnNumber" > 0)"""));
            b.Property(x => x.ConcurrencyVersion).HasDefaultValue(0L).ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
            b.Property(x => x.MapX).HasPrecision(7, 4);
            b.Property(x => x.MapY).HasPrecision(7, 4);
        });

        modelBuilder.Entity<FarmingRow>()
            .Property(r => r.Status)
            .HasConversion<string>();

        modelBuilder.Entity<FarmingRow>()
            .Property(r => r.Code)
            .HasMaxLength(32);

        modelBuilder.Entity<FarmingRow>()
            .Property(r => r.Location)
            .HasMaxLength(256);

        modelBuilder.Entity<FarmingRow>()
            .HasIndex(r => r.Code)
            .IsUnique();

        modelBuilder.Entity<Crab>()
            .HasOne(c => c.InitialStockingAssignment)
            .WithMany()
            .HasForeignKey(c => c.InitialStockingAssignmentId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Crab>().Property(c => c.ConcurrencyVersion)
            .HasDefaultValue(0L).ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        modelBuilder.Entity<Crab>()
            .Property(c => c.Code)
            .HasMaxLength(32);
        modelBuilder.Entity<Crab>()
            .HasIndex(c => c.Code)
            .IsUnique();
        modelBuilder.Entity<Crab>()
            .Property(c => c.QrCode)
            .HasMaxLength(48);

        // Protect individual crab QR identities while preserving
        // historical crabs that have not been assigned a QR code.
        modelBuilder.Entity<Crab>()
            .HasIndex(c => c.QrCode)
            .IsUnique()
            .HasDatabaseName("UX_Crabs_QrCode")
            .HasFilter("\"QrCode\" IS NOT NULL");
        modelBuilder.Entity<Crab>()
            .Property(c => c.Condition)
            .HasConversion<string>();
        modelBuilder.Entity<Crab>()
            .Property(c => c.Gender)
            .HasConversion<string>();
            // Canonical initial stocking registration data.

        modelBuilder.Entity<Crab>()
            .Property(c => c.InitialGender)
            .HasConversion<string>()
            .IsRequired(false);

        modelBuilder.Entity<Crab>()
            .Property(c => c.InitialCrabType)
            .HasMaxLength(100)
            .IsRequired(false);

        modelBuilder.Entity<Crab>()
            .Property(c => c.InitialRegistrationNotes)
            .HasMaxLength(1000)
            .IsRequired(false);

        modelBuilder.Entity<Crab>()
            .Property(c => c.InitialBoxAllocationId)
            .IsRequired(false);

        modelBuilder.Entity<Crab>()
            .Property(c => c.InitialWeightHistoryId)
            .IsRequired(false);

        modelBuilder.Entity<Crab>()
            .Property(c => c.InitialRegistrationDataVersion)
            .IsRequired(false);
        modelBuilder.Entity<Crab>()
            .Property(c => c.WeightGram)
            .HasPrecision(10, 2);
        modelBuilder.Entity<Crab>()
            .Property(c => c.InitialWeightGram)
            .HasPrecision(10, 2);
        modelBuilder.Entity<Crab>()
            .Property(c => c.CarapaceWidthMm)
            .HasPrecision(8, 2);
        modelBuilder.Entity<Crab>()
            .Property(c => c.CarapaceLengthMm)
            .HasPrecision(8, 2);
        modelBuilder.Entity<Crab>()
            .Property(c => c.AiConfidence)
            .HasPrecision(5, 2);

        modelBuilder.Entity<CrabLot>()
            .Property(l => l.LotCode)
            .HasMaxLength(32);
        modelBuilder.Entity<CrabLot>()
            .HasIndex(l => l.LotCode)
            .IsUnique();
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.Name)
            .HasMaxLength(128);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.Condition)
            .HasMaxLength(16);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.Status)
            .HasMaxLength(32);
        modelBuilder.Entity<CrabLot>().Property(l => l.TransportationMethod).HasMaxLength(32);
        modelBuilder.Entity<CrabLot>().Property(l => l.OtherTransportationMethod).HasMaxLength(128);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.TotalWeightKg)
            .HasPrecision(12, 3);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.AverageWeightGram)
            .HasPrecision(10, 2);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.WeightMinGram)
            .HasPrecision(10, 2);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.WeightMaxGram)
            .HasPrecision(10, 2);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.UnitPriceVndPerKg)
            .HasPrecision(14, 2);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.CrabCostVnd)
            .HasPrecision(14, 2);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.ShippingCostVnd)
            .HasPrecision(14, 2);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.OtherCostVnd)
            .HasPrecision(14, 2);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.TotalCostVnd)
            .HasPrecision(14, 2);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.CloseDisposition)
            .HasMaxLength(500);
        modelBuilder.Entity<CrabLot>()
            .Property(l => l.ConcurrencyVersion)
            .IsConcurrencyToken();

        modelBuilder.Entity<CrabLotCreateReceipt>(entity =>
        {
            entity.ToTable("CrabLotCreateReceipts");
            entity.Property(x => x.RequestKey).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.OwnerId, x.RequestKey }).IsUnique();
            entity.HasIndex(x => x.CrabLotId);
        });
        modelBuilder.Entity<CrabLotArea>()
            .HasIndex(link => new { link.CrabLotId, link.FarmingAreaId })
            .IsUnique();
        modelBuilder.Entity<CrabLotArea>()
            .HasOne(link => link.CrabLot)
            .WithMany(lot => lot.Areas)
            .HasForeignKey(link => link.CrabLotId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<CrabLotArea>()
            .HasOne(link => link.FarmingArea)
            .WithMany()
            .HasForeignKey(link => link.FarmingAreaId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CrabLotAreaReviewItem>()
            .HasIndex(item => item.CrabLotId)
            .IsUnique();
        modelBuilder.Entity<CrabLotAreaReviewItem>()
            .Property(item => item.Reason)
            .HasMaxLength(256);
        modelBuilder.Entity<CrabLotAreaReviewItem>()
            .Property(item => item.ResolutionNotes)
            .HasMaxLength(1000);
        modelBuilder.Entity<CrabLotAreaReviewItem>()
            .HasOne(item => item.CrabLot)
            .WithMany()
            .HasForeignKey(item => item.CrabLotId)
            .OnDelete(DeleteBehavior.Cascade);


        modelBuilder.Entity<CrabLotAreaInspection>(entity =>
        {
            entity.HasIndex(x => new { x.CrabLotId, x.FarmingAreaId }).IsUnique();
            entity.HasIndex(x => x.StaffUserId);
            entity.Property(x => x.Version).IsConcurrencyToken();
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.Property(x => x.Result).HasMaxLength(16);
            entity.Property(x => x.Notes).HasMaxLength(2000);
            entity.Property(x => x.ReviewNotes).HasMaxLength(2000);
            entity.Property(x => x.Disposition).HasMaxLength(32);
            entity.Property(x => x.DispositionNotes).HasMaxLength(2000);
            entity.HasOne<CrabLot>().WithMany().HasForeignKey(x => x.CrabLotId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<FarmingArea>().WithMany().HasForeignKey(x => x.FarmingAreaId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ManagerUserId).OnDelete(DeleteBehavior.Restrict);
        });

        // Crab lot inbound inspection assignments.
        modelBuilder.Entity<CrabLotInspectionAssignment>(entity =>
        {
            entity.ToTable(
                "CrabLotInspectionAssignments",
                "be",
                table =>
                {
                    table.HasCheckConstraint(
                        "CK_CrabLotInspectionAssignments_ModeInspector",
                        """
                        (
                            "InspectionMode" = 'SelfInspection'
                            AND "AssignedByUserId" = "InspectorUserId"
                        )
                        OR
                        (
                            "InspectionMode" = 'StaffInspection'
                            AND "AssignedByUserId" <> "InspectorUserId"
                        )
                        """.ReplaceLineEndings("\n"));

                    table.HasCheckConstraint(
                        "CK_CrabLotInspectionAssignments_ModeArea",
                        """
                        (
                            "InspectionMode" = 'SelfInspection'
                            AND "FarmingAreaId" IS NULL
                        )
                        OR
                        (
                            "InspectionMode" = 'StaffInspection'
                            AND "FarmingAreaId" IS NOT NULL
                        )
                        """.ReplaceLineEndings("\n"));

                    table.HasCheckConstraint(
                        "CK_CrabLotInspectionAssignments_SelfInspectionStatus",
                        """
                        "InspectionMode" <> 'SelfInspection'
                        OR "Status" = 'Completed'
                        """.ReplaceLineEndings("\n"));
                });

            // Primary key.
            entity.HasKey(x => x.Id)
                .HasName("PK_CrabLotInspectionAssignments");

            entity.Property(x => x.Id)
                .HasColumnType("uuid");

            // Required crab lot reference.
            entity.Property(x => x.CrabLotId)
                .HasColumnType("uuid")
                .IsRequired();

            // Null represents a whole-lot inspection.
            entity.Property(x => x.FarmingAreaId)
                .HasColumnType("uuid")
                .IsRequired(false);

            entity.Property(x => x.AssignedByUserId)
                .HasColumnType("uuid")
                .IsRequired();

            entity.Property(x => x.InspectorUserId)
                .HasColumnType("uuid")
                .IsRequired();

            // Persist enums as their canonical string values.
            entity.Property(x => x.InspectionMode)
                .HasConversion<string>()
                .HasMaxLength(32)
                .IsRequired();

            entity.Property(x => x.Status)
                .HasConversion<string>()
                .HasMaxLength(32)
                .IsRequired();

            entity.Property(x => x.AssignedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired();

            entity.Property(x => x.Notes)
                .HasMaxLength(1000)
                .IsRequired(false);

            // Application-managed optimistic concurrency.
            entity.Property(x => x.ConcurrencyVersion)
                .HasColumnType("bigint")
                .IsConcurrencyToken()
                .ValueGeneratedNever()
                .IsRequired();

            entity.Property(x => x.CreatedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired();

            entity.Property(x => x.UpdatedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired(false);

            // Each lot can have at most one inspection assignment.
            entity.HasIndex(x => x.CrabLotId)
                .IsUnique()
                .HasDatabaseName(
                    "IX_CrabLotInspectionAssignments_CrabLotId");

            entity.HasIndex(x => new
                {
                    x.AssignedByUserId,
                    x.Status
                })
                .HasDatabaseName(
                    "IX_CrabLotInspectionAssignments_AssignedByUserId_Status");

            entity.HasIndex(x => new
                {
                    x.InspectorUserId,
                    x.Status
                })
                .HasDatabaseName(
                    "IX_CrabLotInspectionAssignments_InspectorUserId_Status");

            entity.HasIndex(x => x.FarmingAreaId)
                .HasDatabaseName(
                    "IX_CrabLotInspectionAssignments_FarmingAreaId");

            // One inspection assignment per crab lot.
            entity.HasOne(x => x.CrabLot)
                .WithOne()
                .HasForeignKey<CrabLotInspectionAssignment>(
                    x => x.CrabLotId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(
                    "FK_CrabLotInspectionAssignments_CrabLots_CrabLotId");

            entity.HasOne(x => x.FarmingArea)
                .WithMany()
                .HasForeignKey(x => x.FarmingAreaId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(
                    "FK_CrabLotInspectionAssignments_FarmingAreas_FarmingAreaId");

            entity.HasOne(x => x.AssignedByUser)
                .WithMany()
                .HasForeignKey(x => x.AssignedByUserId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(
                    "FK_CrabLotInspectionAssignments_AppUsers_AssignedByUserId");

            entity.HasOne(x => x.InspectorUser)
                .WithMany()
                .HasForeignKey(x => x.InspectorUserId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(
                    "FK_CrabLotInspectionAssignments_AppUsers_InspectorUserId");
        });


        // Crab lot inbound inspection reports.
        modelBuilder.Entity<CrabLotInspectionReport>(entity =>
        {
            entity.ToTable(
                "CrabLotInspectionReports",
                "be",
                table =>
                    {
                        table.HasCheckConstraint(
                            "CK_CrabLotInspectionReports_DeclaredQuantity",
                            """
                            "DeclaredQuantity" > 0
                            AND "DeclaredDeadOnArrival" >= 0
                            AND "DeclaredDeadOnArrival" <= "DeclaredQuantity"
                            """.ReplaceLineEndings("\n"));

                        table.HasCheckConstraint(
                            "CK_CrabLotInspectionReports_Quantity",
                            """
                            "ActualQuantity" > 0
                            AND "ActualDeadOnArrival" >= 0
                            AND "ActualDeadOnArrival" <= "ActualQuantity"
                            """.ReplaceLineEndings("\n"));

                        table.HasCheckConstraint(
                            "CK_CrabLotInspectionReports_GoodQuantity",
                            """
                            "Result" <> 'Good'
                            OR "ActualQuantity" > "ActualDeadOnArrival"
                            """.ReplaceLineEndings("\n"));

                        table.HasCheckConstraint(
                            "CK_CrabLotInspectionReports_Result",
                            """
                            "Result" IN ('Good', 'Bad')
                            """.ReplaceLineEndings("\n"));

                        table.HasCheckConstraint(
                            "CK_CrabLotInspectionReports_Status",
                            """
                            "Status" IN (
                                'Submitted',
                                'Accepted',
                                'ChangesRequested'
                            )
                            """.ReplaceLineEndings("\n"));

                        table.HasCheckConstraint(
                            "CK_CrabLotInspectionReports_Revision",
                            """
                            "RevisionNumber" >= 1
                            """.ReplaceLineEndings("\n"));

                        table.HasCheckConstraint(
                            "CK_CrabLotInspectionReports_ReviewState",
                            """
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
                            """.ReplaceLineEndings("\n"));

                        // A rejection reason is optional for Bad inspections.
                        // A Good inspection must not contain a rejection reason.
                        table.HasCheckConstraint(
                            "CK_CrabLotInspectionReports_RejectionReason",
                            """
                            "Result" = 'Bad'
                            OR "RejectionReason" IS NULL
                            """.ReplaceLineEndings("\n"));
                    }
                );

                // Primary key.
                entity.HasKey(x => x.Id)
                    .HasName("PK_CrabLotInspectionReports");

                entity.Property(x => x.Id)
                    .HasColumnType("uuid");

                entity.Property(x => x.InspectionAssignmentId)
                    .HasColumnType("uuid")
                    .IsRequired();

                entity.Property(x => x.InspectorUserId)
                    .HasColumnType("uuid")
                    .IsRequired();

                entity.Property(x => x.RevisionNumber)
                    .HasColumnType("integer")
                    .IsRequired();

                // Declared inbound quantity snapshot.
                entity.Property(x => x.DeclaredQuantity)
                    .HasColumnType("integer")
                    .IsRequired();

                entity.Property(x => x.DeclaredDeadOnArrival)
                    .HasColumnType("integer")
                    .IsRequired();

                // Actual inspection quantity.
                entity.Property(x => x.ActualQuantity)
                    .HasColumnType("integer")
                    .IsRequired();

                entity.Property(x => x.ActualDeadOnArrival)
                    .HasColumnType("integer")
                    .IsRequired();

                // Derived value, not a physical database column.
                entity.Ignore(x => x.ActualLiveQuantity);

                // Preserve the historical NOT NULL column.
                // The domain normalizes missing notes to an empty string.
                entity.Property(x => x.ConditionNotes)
                    .HasMaxLength(2000)
                    .IsRequired();

                entity.Property(x => x.Result)
                    .HasConversion<string>()
                    .HasMaxLength(16)
                    .IsRequired();

                entity.Property(x => x.RejectionReason)
                    .HasMaxLength(2000)
                    .IsRequired(false);

                // Preserve the existing text column containing a JSON array.
                entity.Property(x => x.EvidenceUrlsJson)
                    .HasColumnType("text")
                    .IsRequired();

                entity.Property(x => x.Status)
                    .HasConversion<string>()
                    .HasMaxLength(32)
                    .IsRequired();

                entity.Property(x => x.InspectedAt)
                    .HasColumnType("timestamp with time zone")
                    .IsRequired();

                entity.Property(x => x.SubmittedAt)
                    .HasColumnType("timestamp with time zone")
                    .IsRequired();

                entity.Property(x => x.ReviewedByUserId)
                    .HasColumnType("uuid")
                    .IsRequired(false);

                entity.Property(x => x.ReviewedAt)
                    .HasColumnType("timestamp with time zone")
                    .IsRequired(false);

                entity.Property(x => x.ReviewNotes)
                    .HasMaxLength(2000)
                    .IsRequired(false);

                entity.Property(x => x.ConcurrencyVersion)
                    .HasColumnType("bigint")
                    .IsConcurrencyToken()
                    .ValueGeneratedNever()
                    .IsRequired();

                entity.Property(x => x.CreatedAt)
                    .HasColumnType("timestamp with time zone")
                    .IsRequired();

                entity.Property(x => x.UpdatedAt)
                    .HasColumnType("timestamp with time zone")
                    .IsRequired(false);

                // Prevent duplicate report revisions.
                entity.HasIndex(x => new
                    {
                        x.InspectionAssignmentId,
                        x.RevisionNumber
                    })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_CrabLotInspectionReports_AssignmentRevision");

                // Only one Submitted or Accepted report per assignment.
                entity.HasIndex(x => x.InspectionAssignmentId)
                    .IsUnique()
                    .HasFilter(
                        """
                        "Status" IN ('Submitted', 'Accepted')
                        """)
                    .HasDatabaseName(
                        "UX_CrabLotInspectionReports_CurrentReport");

                entity.HasIndex(x => new
                    {
                        x.InspectorUserId,
                        x.Status
                    })
                    .HasDatabaseName(
                        "IX_CrabLotInspectionReports_InspectorUserId_Status");

                entity.HasIndex(x => x.ReviewedByUserId)
                    .HasDatabaseName(
                        "IX_CrabLotInspectionReports_ReviewedByUserId");

                // One assignment may contain multiple report revisions.
                entity.HasOne(x => x.InspectionAssignment)
                    .WithMany()
                    .HasForeignKey(x => x.InspectionAssignmentId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_CrabLotInspectionReports_CrabLotInspectionAssignments_Inspe~");

                entity.HasOne(x => x.InspectorUser)
                    .WithMany()
                    .HasForeignKey(x => x.InspectorUserId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_CrabLotInspectionReports_AppUsers_InspectorUserId");

                entity.HasOne(x => x.ReviewedByUser)
                    .WithMany()
                    .HasForeignKey(x => x.ReviewedByUserId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_CrabLotInspectionReports_AppUsers_ReviewedByUserId");
        });


        // Crab lot stocking authorization.
        modelBuilder.Entity<CrabLotStockingAssignment>(entity =>
        {
            entity.ToTable(
                "CrabLotStockingAssignments",
                "be",
                table =>
                {
                    // The responsible Manager and assigned Staff
                    // must represent different users.
                    table.HasCheckConstraint(
                        "CK_CrabLotStockingAssignments_ManagerStaff",
                        """
                        "AssignedByUserId" <> "AssignedStaffUserId"
                        """.ReplaceLineEndings("\n"));

                    // Stocking cannot start before assignment.
                    table.HasCheckConstraint(
                        "CK_CrabLotStockingAssignments_StartTime",
                        """
                        "StartedAt" IS NULL
                        OR "StartedAt" >= "AssignedAt"
                        """.ReplaceLineEndings("\n"));

                    // Lifecycle state must remain consistent with
                    // the actual stocking start timestamp.
                    table.HasCheckConstraint(
                        "CK_CrabLotStockingAssignments_StartedState",
                        """
                        (
                            "Status" = 'Assigned'
                            AND "StartedAt" IS NULL
                        )
                        OR
                        (
                            "Status" IN (
                                'InProgress',
                                'SummarySubmitted',
                                'Completed'
                            )
                            AND "StartedAt" IS NOT NULL
                        )
                        """.ReplaceLineEndings("\n"));

                    // Only canonical persisted statuses are allowed.
                    table.HasCheckConstraint(
                        "CK_CrabLotStockingAssignments_Status",
                        """
                        "Status" IN (
                            'Assigned',
                            'InProgress',
                            'SummarySubmitted',
                            'Completed'
                        )
                        """.ReplaceLineEndings("\n"));

                    // The accepted inspection must establish
                    // a positive registration target.
                    table.HasCheckConstraint(
                        "CK_CrabLotStockingAssignments_TargetQuantity",
                        """
                        "TargetQuantity" > 0
                        """.ReplaceLineEndings("\n"));
                });

            // Primary key.

            entity.HasKey(x => x.Id)
                .HasName("PK_CrabLotStockingAssignments");

            entity.Property(x => x.Id)
                .HasColumnType("uuid")
                .ValueGeneratedNever()
                .IsRequired();

            // Required workflow identifiers.

            entity.Property(x => x.CrabLotId)
                .HasColumnType("uuid")
                .IsRequired();

            entity.Property(x => x.InspectionReportId)
                .HasColumnType("uuid")
                .IsRequired();

            entity.Property(x => x.FarmingAreaId)
                .HasColumnType("uuid")
                .IsRequired();

            entity.Property(x => x.AssignedByUserId)
                .HasColumnType("uuid")
                .IsRequired();

            entity.Property(x => x.AssignedStaffUserId)
                .HasColumnType("uuid")
                .IsRequired();

            // Registration target.

            entity.Property(x => x.TargetQuantity)
                .HasColumnType("integer")
                .IsRequired();

            // Persist canonical workflow statuses as strings.

            entity.Property(x => x.Status)
                .HasConversion<string>()
                .HasMaxLength(32)
                .IsRequired();

            // Stocking lifecycle timestamps.

            entity.Property(x => x.AssignedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired();

            entity.Property(x => x.StartedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired(false);

            entity.Property(x => x.Notes)
                .HasMaxLength(
                    CrabLotStockingAssignment.MaxNotesLength)
                .IsRequired(false);

            // Application-managed optimistic concurrency.

            entity.Property(x => x.ConcurrencyVersion)
                .HasColumnType("bigint")
                .IsConcurrencyToken()
                .ValueGeneratedNever()
                .IsRequired();

            // Entity lifecycle timestamps.

            entity.Property(x => x.CreatedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired();

            entity.Property(x => x.UpdatedAt)
                .HasColumnType("timestamp with time zone")
                .IsRequired(false);

            // One canonical stocking assignment per lot and execution area.
            entity.Property(x => x.ActiveStaffUserIds).HasColumnType("uuid[]");
            entity.HasIndex(x => new { x.CrabLotId, x.FarmingAreaId })
                .IsUnique()
                .HasDatabaseName("UX_CrabLotStockingAssignments_Lot_Area");

            // Canonical inspection report lookup.

            entity.HasIndex(x => x.InspectionReportId)
                .HasDatabaseName(
                    "IX_CrabLotStockingAssignments_InspectionReportId");

            // Execution area lookup.

            entity.HasIndex(x => x.FarmingAreaId)
                .HasDatabaseName(
                    "IX_CrabLotStockingAssignments_FarmingAreaId");

            // Responsible Manager workflow lookup.

            entity.HasIndex(x => new
                {
                    x.AssignedByUserId,
                    x.Status
                })
                .HasDatabaseName(
                    "IX_CrabLotStockingAssignments_AssignedByUserId_Status");

            // Assigned Staff workflow lookup.

            entity.HasIndex(x => new
                {
                    x.AssignedStaffUserId,
                    x.Status
                })
                .HasDatabaseName(
                    "IX_CrabLotStockingAssignments_AssignedStaffUserId_Status");

            // Crab lot relationship.

            entity.HasOne(x => x.CrabLot)
                .WithMany()
                .HasForeignKey(x => x.CrabLotId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(
                    "FK_CrabLotStockingAssignments_CrabLots_CrabLotId");

            // Canonical accepted inspection report relationship.

            entity.HasOne(x => x.InspectionReport)
                .WithMany()
                .HasForeignKey(x => x.InspectionReportId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(
                    "FK_CrabLotStockingAssignments_CrabLotInspectionReports_Inspect~");

            // Execution farming area relationship.

            entity.HasOne(x => x.FarmingArea)
                .WithMany()
                .HasForeignKey(x => x.FarmingAreaId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(
                    "FK_CrabLotStockingAssignments_FarmingAreas_FarmingAreaId");

            // Responsible Manager relationship.

            entity.HasOne(x => x.AssignedByUser)
                .WithMany()
                .HasForeignKey(x => x.AssignedByUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(
                    "FK_CrabLotStockingAssignments_AppUsers_AssignedByUserId");

            // Assigned Staff relationship.

            entity.HasOne(x => x.AssignedStaffUser)
                .WithMany()
                .HasForeignKey(x => x.AssignedStaffUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(
                    "FK_CrabLotStockingAssignments_AppUsers_AssignedStaffUserId");
        });


        // Canonical crab lot stocking summaries.

        modelBuilder.Entity<CrabLotStockingSummary>(entity =>
        {
            entity.ToTable(
                "CrabLotStockingSummaries",
                "be",
                table =>
                {
                    table.HasCheckConstraint(
                        "CK_CrabLotStockingSummaries_Revision",
                        "\"Revision\" > 0");

                    table.HasCheckConstraint(
                        "CK_CrabLotStockingSummaries_Counts",
                        """
                        "RegisteredCount" > 0
                        AND "BoxCount" > 0
                        AND "BoxCount" <= "RegisteredCount"
                        """.ReplaceLineEndings("\n"));

                    table.HasCheckConstraint(
                        "CK_CrabLotStockingSummaries_TotalWeight",
                        "\"TotalInitialWeightGram\" > 0");

                    table.HasCheckConstraint(
                        "CK_CrabLotStockingSummaries_Version",
                        "\"ConcurrencyVersion\" >= 0");

                    table.HasCheckConstraint(
                        "CK_CrabLotStockingSummaries_Fingerprint",
                        "\"SourceFingerprint\" ~ '^[0-9a-f]{64}$'");

                    table.HasCheckConstraint(
                        "CK_CrabLotStockingSummaries_SubmissionMetadata",
                        """
                        (
                            "SubmittedByUserId" IS NULL
                            AND "SubmittedAt" IS NULL
                        )
                        OR
                        (
                            "SubmittedByUserId" IS NOT NULL
                            AND "SubmittedAt" IS NOT NULL
                        )
                        """.ReplaceLineEndings("\n"));

                    table.HasCheckConstraint(
                        "CK_CrabLotStockingSummaries_DraftMetadata",
                        """
                        "Status" <> 'Draft'
                        OR
                        (
                            "SubmittedByUserId" IS NULL
                            AND "SubmittedAt" IS NULL
                            AND "ReviewedByUserId" IS NULL
                            AND "ReviewedAt" IS NULL
                            AND "ReviewNotes" IS NULL
                        )
                        """.ReplaceLineEndings("\n"));
                });

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Status)
                .HasMaxLength(32)
                .IsRequired();

            entity.Property(x => x.TotalInitialWeightGram)
                .HasPrecision(14, 2);

            entity.Property(x => x.SnapshotJson)
                .HasColumnType("jsonb")
                .IsRequired();

            entity.Property(x => x.SourceFingerprint)
                .HasMaxLength(64)
                .IsRequired();

            entity.Property(x => x.Notes)
                .HasMaxLength(2000)
                .IsRequired(false);

            entity.Property(x => x.ReviewNotes)
                .HasColumnType("text")
                .IsRequired(false);

            entity.Property(x => x.ConcurrencyVersion)
                .ValueGeneratedNever()
                .IsConcurrencyToken();

            entity.Property(x => x.SubmittedByUserId)
                .IsRequired(false);

            entity.Property(x => x.SubmittedAt)
                .IsRequired(false);

            entity.Property(x => x.ReviewedByUserId)
                .IsRequired(false);

            entity.Property(x => x.ReviewedAt)
                .IsRequired(false);

            entity.Property(x => x.InvalidatedAt)
                .IsRequired(false);

            // Preserve the existing historical revision index.
            entity.HasIndex(x => new
                {
                    x.CrabLotId,
                    x.FarmingAreaId,
                    x.Revision
                })
                .IsUnique()
                .HasDatabaseName(
                    "IX_CrabLotStockingSummaries_CrabLotId_FarmingAreaId_Revision");

            // Permit historical submission revisions while enforcing
            // one unsubmitted working summary per stocking assignment.
            entity.HasIndex(x => x.StockingAssignmentId)
                .IsUnique()
                .HasFilter("\"SubmittedAt\" IS NULL")
                .HasDatabaseName(
                    "UX_CrabLotStockingSummaries_WorkingAssignment");

            // Preserve existing historical relationships.

            entity.HasOne(x => x.CrabLot)
                .WithMany()
                .HasForeignKey(x => x.CrabLotId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.FarmingArea)
                .WithMany()
                .HasForeignKey(x => x.FarmingAreaId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.ResponsibleManager)
                .WithMany()
                .HasForeignKey(x => x.ResponsibleManagerId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.SubmittedByUser)
                .WithMany()
                .HasForeignKey(x => x.SubmittedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.ReviewedByUser)
                .WithMany()
                .HasForeignKey(x => x.ReviewedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            // New canonical assignment and generation relationships.

            entity.HasOne(x => x.StockingAssignment)
                .WithMany()
                .HasForeignKey(x => x.StockingAssignmentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.GeneratedByUser)
                .WithMany()
                .HasForeignKey(x => x.GeneratedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });


        // Preserve unrestricted indexes for historical allocation
// queries and foreign key lookups.
modelBuilder.Entity<CrabBoxAllocation>()
    .HasIndex(allocation => allocation.BoxId)
    .HasDatabaseName("IX_CrabBoxAllocations_BoxId");

modelBuilder.Entity<CrabBoxAllocation>()
    .HasIndex(allocation => allocation.CrabId)
    .HasDatabaseName("IX_CrabBoxAllocations_CrabId");

// A physical box may contain many historical allocations,
// but at most one allocation may remain open.
modelBuilder.Entity<CrabBoxAllocation>()
    .HasIndex(
        allocation => allocation.BoxId,
        "UX_CrabBoxAllocations_OpenBox")
    .IsUnique()
    .HasFilter("\"EndTime\" IS NULL");

// An individual crab may move between boxes throughout
// its lifetime, but only one allocation may remain open.
modelBuilder.Entity<CrabBoxAllocation>()
    .HasIndex(
        allocation => allocation.CrabId,
        "UX_CrabBoxAllocations_OpenCrab")
    .IsUnique()
    .HasFilter("\"EndTime\" IS NULL");



        modelBuilder.Entity<CrabStatusHistory>()
            .Property(h => h.OldCondition)
            .HasConversion<string>();
        modelBuilder.Entity<CrabStatusHistory>()
            .Property(h => h.NewCondition)
            .HasConversion<string>();
        modelBuilder.Entity<CrabStatusHistory>()
            .Property(h => h.OldStatus)
            .HasConversion<string>();
        modelBuilder.Entity<CrabStatusHistory>()
            .Property(h => h.NewStatus)
            .HasConversion<string>();

        modelBuilder.Entity<CrabWeightHistory>()
            .Property(h => h.WeightGram)
            .HasPrecision(10, 2);
        modelBuilder.Entity<CrabAiAnalysis>()
            .Property(h => h.Confidence)
            .HasPrecision(5, 2);
        modelBuilder.Entity<CrabHarvestHistory>()
            .Property(h => h.WeightGram)
            .HasPrecision(10, 2);

        modelBuilder.Entity<CrabMortalityRecord>(b =>
        {
            b.Property(r => r.WeightGram).HasPrecision(10, 2);
            b.Property(r => r.CarapaceWidthMm).HasPrecision(10, 2);
            b.Property(r => r.CarapaceLengthMm).HasPrecision(10, 2);
            b.Property(r => r.ConfirmationStatus).HasMaxLength(20);
        });

        modelBuilder.Entity<HarvestVoucher>()
            .Property(voucher => voucher.ConcurrencyVersion)
            .IsConcurrencyToken();
        modelBuilder.Entity<HarvestVoucher>()
            .Property(voucher => voucher.ExecutionShortfallReason)
            .HasMaxLength(500);
        modelBuilder.Entity<HarvestVoucher>()
            .Property(voucher => voucher.AdjustmentReason)
            .HasMaxLength(500);
        modelBuilder.Entity<HarvestApprovedLine>()
            .HasIndex(line => new { line.HarvestVoucherId, line.ApprovalVersion });
        modelBuilder.Entity<HarvestApprovedLine>()
            .HasIndex(line => new { line.HarvestVoucherId, line.ApprovalVersion, line.CrabId })
            .IsUnique();
        modelBuilder.Entity<HarvestApprovedLine>()
            .HasOne(line => line.HarvestVoucher)
            .WithMany(voucher => voucher.ApprovedLines)
            .HasForeignKey(line => line.HarvestVoucherId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<UserPushToken>()
            .HasIndex(t => new { t.UserId, t.Token })
            .IsUnique();
        // Do not let a delayed release overwrite a newer registration.
        modelBuilder.Entity<UserPushToken>().Property(t => t.DeviceId).IsConcurrencyToken();
        modelBuilder.Entity<UserPushToken>().Property(t => t.IsActive).IsConcurrencyToken();
        modelBuilder.Entity<UserPushToken>().HasIndex(t => t.Token).IsUnique()
            .HasFilter("\"IsActive\" = true");

        modelBuilder.Entity<NotificationRule>(b =>
        {
            b.Property(r => r.TypeCode).HasMaxLength(64).IsRequired();
            b.Property(r => r.DisplayName).HasMaxLength(128);
            b.Property(r => r.MinSeverity).HasMaxLength(16);
            b.Property(r => r.RecipientRoles).HasMaxLength(256);
            b.Property(r => r.ChannelCodes).HasMaxLength(128);
            b.Property(r => r.TitleTemplate).HasMaxLength(256);
            b.HasIndex(r => r.TypeCode).IsUnique()
                .HasFilter("\"FarmingAreaId\" IS NULL");
            b.HasIndex(r => new { r.FarmingAreaId, r.TypeCode }).IsUnique()
                .HasFilter("\"FarmingAreaId\" IS NOT NULL");
            b.HasOne<FarmingArea>().WithMany()
                .HasForeignKey(r => r.FarmingAreaId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Notification>()
            .Property(n => n.TypeCode)
            .HasMaxLength(64);
        modelBuilder.Entity<Notification>()
            .HasIndex(n => new { n.UserId, n.TypeCode });

        modelBuilder.Entity<AlertThreshold>()
            .HasOne<FarmingArea>()
            .WithMany()
            .HasForeignKey(threshold => threshold.FarmingAreaId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<AlertThreshold>()
            .HasOne<WaterSystem>()
            .WithMany()
            .HasForeignKey(threshold => threshold.WaterSystemId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<WaterSystem>()
            .Property(w => w.Status)
            .HasMaxLength(32);
        modelBuilder.Entity<WaterSystem>()
            .Property(w => w.FlowStatus)
            .HasMaxLength(32);
        modelBuilder.Entity<WaterSystem>()
            .HasIndex(w => w.FarmingAreaId).IsUnique()
            .HasFilter("\"FarmingAreaId\" IS NOT NULL AND \"Type\" = 'RAS'");
        modelBuilder.Entity<WaterSystem>()
            .HasIndex(w => w.ControllerDeviceId).IsUnique()
            .HasFilter("\"ControllerDeviceId\" IS NOT NULL");
        modelBuilder.Entity<WaterSystem>()
            .HasOne(w => w.ControllerDevice).WithMany()
            .HasForeignKey(w => w.ControllerDeviceId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<RasComponent>()
            .Property(c => c.Code)
            .HasMaxLength(64);
        modelBuilder.Entity<RasComponent>()
            .Property(c => c.Name)
            .HasMaxLength(128);
        modelBuilder.Entity<RasComponent>()
            .Property(c => c.Type)
            .HasMaxLength(32);
        modelBuilder.Entity<RasComponent>()
            .Property(c => c.Status)
            .HasMaxLength(32);
        modelBuilder.Entity<RasComponent>()
            .Property(c => c.Capacity)
            .HasPrecision(12, 2);
        modelBuilder.Entity<RasComponent>()
            .HasIndex(c => new { c.WaterSystemId, c.Position });
        modelBuilder.Entity<RasComponent>()
            .HasOne(c => c.WaterSystem)
            .WithMany(w => w.Components)
            .HasForeignKey(c => c.WaterSystemId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<RasComponent>()
            .HasOne(c => c.RelayDevice)
            .WithMany()
            .HasForeignKey(c => c.RelayDeviceId)
            .OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<RasComponent>()
            .HasOne<ControllerPort>().WithMany().HasForeignKey(c => c.BottomFloatPortId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<RasComponent>()
            .HasOne<ControllerPort>().WithMany().HasForeignKey(c => c.TopFloatPortId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<RasEquipment>(b =>
        {
            b.ToTable("RasEquipment", t => t.HasCheckConstraint(
                "CK_RasEquipment_SpeedLevels", "\"SpeedLevels\" IS NULL OR \"SpeedLevels\" > 0"));
            b.Property(e => e.Code).HasMaxLength(64);
            b.Property(e => e.Name).HasMaxLength(128);
            b.Property(e => e.Type).HasMaxLength(32);
            b.Property(e => e.ControllerDeviceId).IsConcurrencyToken();
            b.HasIndex(e => e.ControllerDeviceId);
            b.Property(e => e.ObservationPortId).IsConcurrencyToken();
            b.Property(e => e.ObservationConfigVersion).IsConcurrencyToken();
            b.Property(e => e.ControlPortId).IsConcurrencyToken();
            b.Property(e => e.ControlConfigVersion).IsConcurrencyToken();
            b.HasIndex(e => e.ControlPortId).IsUnique().HasFilter("\"ControlPortId\" IS NOT NULL");
            b.HasOne<ControllerPort>().WithMany().HasForeignKey(e => e.ControlPortId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Device>().WithMany().HasForeignKey(e => e.ControllerDeviceId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne(e => e.CatalogItem).WithMany().HasForeignKey(e => e.CatalogItemId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(e => e.CatalogItemId).IsUnique()
                .HasFilter("\"CatalogItemId\" IS NOT NULL");
            b.HasIndex(e => new { e.RasComponentId, e.Code }).IsUnique();
            b.HasOne<RasComponent>().WithMany().HasForeignKey(e => e.RasComponentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RasEquipmentCatalogItem>(b =>
        {
            b.ToTable("RasEquipmentCatalog");
            b.Property(e => e.Code).HasMaxLength(64);
            b.Property(e => e.Name).HasMaxLength(128);
            b.Property(e => e.Type).HasMaxLength(32);
            b.Property(e => e.Model).HasMaxLength(128);
            b.Property(e => e.VoltageV).HasPrecision(10, 2);
            b.Property(e => e.RatedPowerW).HasPrecision(12, 2);
            b.Property(e => e.RatedFlowLph).HasPrecision(12, 2);
            b.HasIndex(e => e.Code).IsUnique();
        });

        modelBuilder.Entity<WaterFlow>()
            .Property(f => f.FlowRate)
            .HasPrecision(12, 2);
        modelBuilder.Entity<WaterFlow>()
            .Property(f => f.Status)
            .HasMaxLength(32);
        modelBuilder.Entity<WaterFlow>()
            .HasOne(f => f.WaterSystem)
            .WithMany(w => w.Flows)
            .HasForeignKey(f => f.WaterSystemId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<WaterFlow>()
            .HasOne(f => f.FromComponent)
            .WithMany(c => c.OutgoingFlows)
            .HasForeignKey(f => f.FromComponentId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WaterFlow>()
            .HasOne(f => f.ToComponent)
            .WithMany(c => c.IncomingFlows)
            .HasForeignKey(f => f.ToComponentId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Sensor>()
            .HasOne(s => s.RasComponent)
            .WithMany(c => c.Sensors)
            .HasForeignKey(s => s.RasComponentId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<FrozenCabinet>(entity =>
        {
            entity.ToTable("FrozenCabinets", "be");
            entity.HasIndex(x => new { x.FarmingAreaId, x.Name }).IsUnique();
            entity.HasOne<FarmingArea>().WithMany().HasForeignKey(x => x.FarmingAreaId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<FrozenBin>(entity =>
        {
            entity.ToTable("FrozenBins", "be");
            entity.HasIndex(x => new { x.CabinetId, x.Name }).IsUnique();
            entity.HasOne<FrozenCabinet>().WithMany().HasForeignKey(x => x.CabinetId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<FrozenStorageTransaction>()
            .HasOne<FrozenBin>().WithMany().HasForeignKey(x => x.DispatchBinId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<FrozenCrabItem>()
            .HasOne<FrozenBin>().WithMany().HasForeignKey(x => x.FrozenBinId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<FrozenCrabItem>(entity =>
{
    // Barcode phải duy nhất vì mỗi sản phẩm cua có một mã riêng.
    entity.HasIndex(x => x.BarcodeValue).IsUnique();

    // Một dòng thu hoạch chỉ được đóng gói thành một sản phẩm cua.
    entity.HasIndex(x => x.HarvestLineId).IsUnique();

    entity.Property(x => x.BarcodeValue)
        .HasMaxLength(40)
        .IsRequired();

    entity.Property(x => x.LotCode)
        .HasMaxLength(64)
        .IsRequired();

    entity.Property(x => x.CrabCode)
        .HasMaxLength(64)
        .IsRequired();

    entity.Property(x => x.HarvestVoucherCode)
        .HasMaxLength(64);

    entity.Property(x => x.WeightGram)
        .HasPrecision(10, 2);

    entity.Property(x => x.Grade)
        .HasMaxLength(3)
        .IsRequired();
    entity.Property(x => x.StockState).HasMaxLength(16).HasDefaultValue("Unverified").IsRequired();
    entity.HasOne(x => x.OutboundTransaction).WithMany().HasForeignKey(x => x.OutboundTransactionId)
        .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_FrozenCrabItems_OutboundTransaction");

    entity.HasOne(x => x.FrozenLot)
        .WithMany()
        .HasForeignKey(x => x.FrozenLotId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasOne(x => x.HarvestLine)
        .WithMany()
        .HasForeignKey(x => x.HarvestLineId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasOne(x => x.Crab)
        .WithMany()
        .HasForeignKey(x => x.CrabId)
        .OnDelete(DeleteBehavior.Restrict);
});

        modelBuilder.Entity<CameraSchedule>(b =>
        {


            b.Property(x => x.Version).IsConcurrencyToken();
        });
        modelBuilder.Entity<CameraScheduleAssignment>(b =>
        {
            b.HasIndex(x => x.DeviceId).IsUnique();
            b.HasIndex(x => x.ScheduleId);
            b.HasOne<CameraSchedule>().WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<CameraScheduleSlot>(b =>
        {
            b.HasIndex(x => x.ScheduleId);
            b.HasOne<CameraSchedule>().WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<CameraRecordingAgent>(b =>
        {
            b.HasIndex(x => x.DeviceId).IsUnique();
            b.HasIndex(x => x.KioskId);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.Property(x => x.WorkerVersion).HasMaxLength(80);
            b.HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<FarmKiosk>().WithMany().HasForeignKey(x => x.KioskId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<CameraRecordingExecution>(b =>
        {
            b.Property(x => x.Status).IsConcurrencyToken();
            b.Property(x => x.LastHeartbeatAt).IsConcurrencyToken();
            b.HasIndex(x => x.DeviceId, "IX_CameraRecordingExecutions_ActiveDevice").IsUnique().HasFilter("\"Status\" = 'Recording'");
            b.HasIndex(x => x.ScheduleId);
            b.HasIndex(x => x.DeviceId);
            b.HasIndex(x => x.MediaAssetId);
            b.HasOne<CameraSchedule>().WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<MediaAsset>().WithMany().HasForeignKey(x => x.MediaAssetId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<CameraRecordingSetting>()
            .HasIndex(x => x.DeviceId)
            .IsUnique();
        modelBuilder.Entity<CameraRecordingSetting>()
            .HasOne(x => x.Device)
            .WithMany()
            .HasForeignKey(x => x.DeviceId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AiManagedService>()
            .Property(x => x.ConfidenceThreshold)
            .HasPrecision(5, 2);
        modelBuilder.Entity<AiManagedService>()
            .Property(x => x.FrameSamplingFps)
            .HasPrecision(6, 2);
        modelBuilder.Entity<ServiceApiKey>()
            .HasIndex(x => x.Prefix);
        modelBuilder.Entity<SalesOrderLine>()
            .HasIndex(line => line.CrabId)
            .IsUnique()
            .HasFilter("\"CrabId\" IS NOT NULL AND \"ReleasedAt\" IS NULL");

        foreach (var sequence in new[]
                 {
                     "user_code_sad_seq",
                     "user_code_fad_seq",
                     "user_code_fmn_seq",
                     "user_code_fst_seq"
                 })
        {
            modelBuilder.HasSequence<long>(sequence, "be")
                .StartsAt(1)
                .IncrementsBy(1);
        }

        modelBuilder.Entity<AppUser>()
            .HasIndex(user => user.UserCode)
            .IsUnique()
            .HasFilter("\"UserCode\" IS NOT NULL");

        // Employee ownership must not be automatically
        // cleared when the owning administrator is deleted.
        modelBuilder.Entity<AppUser>()
            .HasOne(user => user.OwningFarmAdministrator)
            .WithMany()
            .HasForeignKey(user =>
                user.OwningFarmAdministratorId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.ClientNoAction);
        modelBuilder.Entity<AppUser>()
            .HasIndex(user => user.OwningFarmAdministratorId);
        modelBuilder.Entity<FarmManagerAssignment>()
            .HasAlternateKey(a => new { a.ManagerUserId, a.FarmingAreaId });
        modelBuilder.Entity<FarmManagerAssignment>()
            .HasIndex(a => a.FarmingAreaId);
        modelBuilder.Entity<FarmManagerAssignment>()
            .HasOne(a => a.Manager)
            .WithMany()
            .HasForeignKey(a => a.ManagerUserId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<FarmManagerAssignment>()
            .HasOne(a => a.FarmingArea)
            .WithMany()
            .HasForeignKey(a => a.FarmingAreaId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<FarmManagerAssignment>()
            .HasOne(a => a.AssignedBy)
            .WithMany()
            .HasForeignKey(a => a.AssignedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<FarmStaffAssignment>()
            .HasOne<FarmManagerAssignment>().WithMany()
            .HasForeignKey(a => new { a.ManagerUserId, a.FarmingAreaId })
            .HasPrincipalKey(a => new { a.ManagerUserId, a.FarmingAreaId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_StaffAssignment_ManagerArea");
        modelBuilder.Entity<FarmStaffAssignment>()
            .HasIndex(a => a.StaffUserId)
            .IsUnique();
        modelBuilder.Entity<FarmStaffAssignment>()
            .HasIndex(a => a.ManagerUserId);
        modelBuilder.Entity<FarmStaffAssignment>()
            .HasOne(a => a.Staff)
            .WithMany()
            .HasForeignKey(a => a.StaffUserId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<FarmStaffAssignment>()
            .HasOne(a => a.Manager)
            .WithMany()
            .HasForeignKey(a => a.ManagerUserId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<FarmStaffAssignment>()
            .HasOne(a => a.FarmingArea)
            .WithMany()
            .HasForeignKey(a => a.FarmingAreaId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<FarmStaffAssignment>()
            .HasOne(a => a.AssignedBy)
            .WithMany()
            .HasForeignKey(a => a.AssignedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<WaterMeasurement>()
            .HasIndex(x => new { x.SensorId, x.MeasuredAt });
        modelBuilder.Entity<WaterMeasurement>().HasIndex(x => new { x.ObservedAreaId, x.SensorId, x.MeasuredAt })
            .HasFilter("\"ObservedAreaId\" IS NOT NULL");
        modelBuilder.Entity<WaterMeasurement>().Property(x => x.EdgeEventKey).HasMaxLength(64);
        modelBuilder.Entity<WaterMeasurement>().HasIndex(x => new { x.SensorId, x.EdgeEventKey }).IsUnique()
            .HasFilter("\"EdgeEventKey\" IS NOT NULL");
        modelBuilder.Entity<FeedingEvent>(entity =>
        {
            entity.HasIndex(x => new { x.CrabId, x.FedAt });
            entity.HasOne<Crab>().WithMany().HasForeignKey(x => x.CrabId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Box>().WithMany().HasForeignKey(x => x.BoxId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ObservationEvent>(entity =>
        {
            entity.HasIndex(x => new { x.CrabId, x.ObservedAt });
            entity.HasIndex(x => x.FeedingEventId);
            entity.HasOne<Crab>().WithMany().HasForeignKey(x => x.CrabId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Box>().WithMany().HasForeignKey(x => x.BoxId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<FeedingEvent>().WithMany().HasForeignKey(x => x.FeedingEventId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<TrainingLabel>(entity =>
        {
            entity.HasIndex(x => x.FeedingEventId);
            entity.HasIndex(x => x.ObservationEventId);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_TrainingLabels_ExactlyOneSource",
                "(\"FeedingEventId\" IS NULL) <> (\"ObservationEventId\" IS NULL)"));
            entity.HasOne<FeedingEvent>().WithMany().HasForeignKey(x => x.FeedingEventId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ObservationEvent>().WithMany().HasForeignKey(x => x.ObservationEventId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 2026-12-01 10:03 (+07): việc kiểm tra hộp. Xóa hộp trống thì xóa luôn việc đã giao cho hộp đó.
        modelBuilder.Entity<BoxInspectionAssignment>(entity =>
        {
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(x => x.Instructions).HasMaxLength(500).IsRequired();
            entity.Property(x => x.ResultNote).HasMaxLength(500);
            entity.Property(x => x.CancelReason).HasMaxLength(500);
            entity.HasIndex(x => new { x.AssignedToUserId, x.Status });
            entity.HasIndex(x => new { x.FarmingAreaId, x.Status });
            entity.HasIndex(x => new { x.BoxId, x.AssignedToUserId }).IsUnique()
                .HasFilter("\"Status\" = 'Assigned'");
            entity.HasOne<Box>().WithMany().HasForeignKey(x => x.BoxId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HarvestAssignment>(entity =>
{
    entity.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
    entity.HasIndex(x => new { x.FarmingAreaId, x.DisplayName }).IsUnique();

    entity.Property(x => x.AssignmentCode)
        .HasMaxLength(40)
        .IsRequired();

    entity.Property(x => x.Status)
        .HasConversion<string>();

    entity.HasIndex(x => x.AssignmentCode)
        .IsUnique();

    entity.HasIndex(x => new
    {
        x.FarmingAreaId,
        x.AssignedToUserId,
        x.Status
    });

    entity.HasOne<FarmingArea>()
        .WithMany()
        .HasForeignKey(x => x.FarmingAreaId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasOne(x => x.AssignedBy)
        .WithMany()
        .HasForeignKey(x => x.AssignedByUserId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasOne(x => x.AssignedTo)
        .WithMany()
        .HasForeignKey(x => x.AssignedToUserId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasMany(x => x.Lines)
        .WithOne(x => x.Assignment)
        .HasForeignKey(x => x.HarvestAssignmentId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasMany(x => x.Vouchers)
        .WithOne(x => x.Assignment)
        .HasForeignKey(x => x.HarvestAssignmentId)
        .OnDelete(DeleteBehavior.Restrict);
});
        modelBuilder.Entity<HarvestAssignmentLine>(entity =>
        {
            entity.HasIndex(x => x.MoltDeadlineUtc);
            // Tránh ghi đè khi worker hết hạn và Staff cùng lưu kết quả.
            entity.Property(x => x.Status).IsConcurrencyToken();
            entity.Property(x => x.CheckedAt).IsConcurrencyToken();
            entity.Property(x => x.Status)
                .HasConversion<string>();

            entity.HasIndex(x => new
            {
                x.HarvestAssignmentId,
                x.CrabId
            }).IsUnique();

            entity.HasOne(x => x.Crab)
                .WithMany()
                .HasForeignKey(x => x.CrabId)
                .OnDelete(DeleteBehavior.Restrict);

            // Một cua chỉ có thể thuộc một assignment đang mở.
            entity.HasIndex(x => x.CrabId)
                .IsUnique()
                .HasFilter(
                    "\"Status\" IN ('Assigned', 'Eligible', 'InProgress')");

            entity.HasOne(x => x.HarvestLine)
                .WithOne(x => x.AssignmentLine)
                .HasForeignKey<HarvestLine>(x => x.HarvestAssignmentLineId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(x => x.CheckedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.Property(x => x.Outcome)
                .HasConversion<string>();
            entity.Property(x => x.PendingCondition)
                .HasConversion<string>();
            entity.Property(x => x.PendingMoltingStage)
                .HasMaxLength(32);
            entity.Property(x => x.HarvestCarapaceLengthMm).HasPrecision(10, 2);
            entity.Property(x => x.HarvestCarapaceWidthMm).HasPrecision(10, 2);
            entity.Property(x => x.PendingMoltConfirmed).HasDefaultValue(false);
        });

        modelBuilder.Entity<CameraRail>(entity =>
        {
            entity.Property(x => x.OperationMode).HasMaxLength(16).HasDefaultValue(CameraRail.Hardware);
            entity.Property(x => x.OffsetXmm).HasPrecision(8, 2).HasDefaultValue(0m);
            entity.Property(x => x.OffsetYmm).HasPrecision(8, 2).HasDefaultValue(0m);
            entity.Property(x => x.OffsetZmm).HasPrecision(8, 2).HasDefaultValue(0m);
            entity.Property(x => x.CalibrationStatus).HasMaxLength(24).HasDefaultValue("Unverified");
            entity.ToTable(t => t.HasCheckConstraint("CK_CameraRails_Mode",
                """("OperationMode" = 'Hardware' OR ("OperationMode" = 'Simulation' AND "FarmingRowId" IS NOT NULL AND "ControllerDeviceId" IS NULL AND "CameraDeviceId" IS NULL AND "KioskId" IS NULL))"""));
            entity.Property(x => x.Code).HasMaxLength(40);
            // 2026-11-30 23:39 (+07): mỗi trại đặt mã khung riêng, chỉ không trùng trong cùng một khu.
            entity.HasIndex(x => new { x.FarmingAreaId, x.Code }).IsUnique();
            entity.HasIndex(x => x.ControllerDeviceId).IsUnique();
            entity.HasIndex(x => x.FarmingRowId).IsUnique().HasFilter("\"FarmingRowId\" IS NOT NULL");
            entity.Property(x => x.MaxXmm).HasPrecision(8, 2);
            entity.Property(x => x.MaxZmm).HasPrecision(8, 2);
            entity.Property(x => x.CaptureRetries).HasDefaultValue(2);
            // 2026-11-30 22:47 (+07): tốc độ phần trăm, dữ liệu cũ mặc định 20 %.
            entity.Property(x => x.SpeedPercent).HasDefaultValue(20);
            entity.Property(x => x.JogAxis).HasMaxLength(1);
            entity.Property(x => x.ScheduleRound).HasMaxLength(80);
            entity.Property(x => x.FaultReason).HasMaxLength(500);
            entity.Property(x => x.JogDistanceMm).HasPrecision(8, 2);
            // 2026-12-01 10:33 (+07): điểm đến của lệnh đưa camera tới điểm.
            entity.Property(x => x.TargetXmm).HasPrecision(8, 2);
            entity.Property(x => x.TargetZmm).HasPrecision(8, 2);
            // 2026-11-29 20:15 (+07): vị trí khung và camera gắn trên khung.
            entity.Property(x => x.PositionXmm).HasPrecision(8, 2);
            entity.Property(x => x.PositionZmm).HasPrecision(8, 2);
            entity.HasOne<Device>().WithMany().HasForeignKey(x => x.CameraDeviceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<FarmingArea>().WithMany().HasForeignKey(x => x.FarmingAreaId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<FarmingRow>().WithMany().HasForeignKey(x => x.FarmingRowId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Device>().WithMany().HasForeignKey(x => x.ControllerDeviceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<FarmKiosk>().WithMany().HasForeignKey(x => x.KioskId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<RailBoxSlot>(entity =>
        {
            entity.HasIndex(x => new { x.CameraRailId, x.BoxId }).IsUnique();
            entity.HasIndex(x => new { x.CameraRailId, x.Tier, x.Column }).IsUnique();
            entity.Property(x => x.StopXmm).HasPrecision(8, 2);
            entity.Property(x => x.StopZmm).HasPrecision(8, 2);
            entity.Property(x => x.StopStatus).HasMaxLength(20);
            entity.Property(x => x.PauseReason).HasMaxLength(200);
            entity.HasOne<CameraRail>().WithMany().HasForeignKey(x => x.CameraRailId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Box>().WithMany().HasForeignKey(x => x.BoxId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<RailCaptureRequest>(entity =>
        {
            entity.Property(x => x.Status).HasMaxLength(20);
            entity.HasIndex(x => new { x.CameraRailId, x.Status });
            entity.HasOne<CameraRail>().WithMany().HasForeignKey(x => x.CameraRailId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Box>().WithMany().HasForeignKey(x => x.BoxId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<RailCaptureSchedule>(entity =>
        {
            entity.Property(x => x.Days).HasMaxLength(7);
            entity.HasIndex(x => x.CameraRailId);
            entity.HasOne<CameraRail>().WithMany().HasForeignKey(x => x.CameraRailId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RailCaptureRun>(entity =>
        {
            entity.Property(x => x.Kind).HasMaxLength(20);
            entity.Property(x => x.Phase).HasMaxLength(20);
            entity.Property(x => x.Reason).HasMaxLength(200);
            entity.HasIndex(x => new { x.CameraRailId, x.FinishedAt });
            entity.HasOne<CameraRail>().WithMany().HasForeignKey(x => x.CameraRailId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Box>().WithMany().HasForeignKey(x => x.BoxId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<MediaAsset>().WithMany().HasForeignKey(x => x.MediaAssetId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<HarvestVoucher>(entity =>
        {
            entity.Property(x => x.ReviewStatus)
                .HasConversion<string>();
        });

        modelBuilder.Entity<HarvestLine>(entity =>
        {
            // Một assignment line tối đa nối tới một kết quả HarvestLine.
            entity.HasIndex(x => x.HarvestAssignmentLineId)
                .IsUnique()
                .HasFilter("\"HarvestAssignmentLineId\" IS NOT NULL");
            entity.Property(x => x.CarapaceLengthMm).HasPrecision(10, 2);
            entity.Property(x => x.CarapaceWidthMm).HasPrecision(10, 2);
        });
    }


/// <summary>
/// Starts persistence failure tracking for a single
/// serializable operation.
/// </summary>
internal void BeginSerializablePersistenceScope()
{
    EnsurePersistenceContextUsable();

    if (_serializablePersistenceScopeActive)
    {
        throw new InvalidOperationException(
            "A serializable persistence scope is already active.");
    }

    _serializablePersistenceFailure = null;

    _serializablePersistenceScopeActive = true;
}



/// <summary>
/// Records the first persistence failure within the
/// active serializable operation.
///
/// Later failures must not replace the original
/// persistence exception.
/// </summary>
internal void RecordSerializablePersistenceFailure(
    Exception exception)
{
    ArgumentNullException.ThrowIfNull(exception);

    if (!_serializablePersistenceScopeActive)
    {
        return;
    }

    _serializablePersistenceFailure ??=
        ExceptionDispatchInfo.Capture(exception);
}



/// <summary>
/// Rejects commit or further persistence when an
/// earlier persistence attempt failed.
///
/// Rethrows the original exception while preserving
/// its captured stack trace.
/// </summary>
internal void ThrowIfSerializablePersistenceFailed()
{
    if (_serializablePersistenceScopeActive)
    {
        _serializablePersistenceFailure?.Throw();
    }
}



/// <summary>
/// Ends transaction-scoped persistence tracking.
///
/// Only the transaction owner may end the scope,
/// after commit or rollback cleanup has been attempted.
/// </summary>
internal void EndSerializablePersistenceScope()
{
    _serializablePersistenceScopeActive = false;

    _serializablePersistenceFailure = null;
}



/// <summary>
/// Marks the context as unsafe for further persistence
/// after transaction cleanup has failed.
/// </summary>
internal void MarkPersistenceCleanupFailed()
{
    _persistenceCleanupFailed = true;
}

/// <summary>
/// Rejects persistence operations on a context whose
/// transaction cleanup did not complete successfully.
/// </summary>
internal void EnsurePersistenceContextUsable()
{
    if (_persistenceCleanupFailed)
    {
        throw new InvalidOperationException(
            "The database context cannot be reused for " +
            "persistence after a transaction cleanup failure.");
    }
}



/// <summary>
/// Validates that a new persistence attempt is allowed.
/// </summary>
private void EnsurePersistenceAllowed()
{
    EnsurePersistenceContextUsable();

    EnsureStaffCommitAuthorizationUsable();

    ThrowIfSerializablePersistenceFailed();
}



public override int SaveChanges()
{
    return SaveChanges(
        acceptAllChangesOnSuccess: true);
}

public override int SaveChanges(
    bool acceptAllChangesOnSuccess)
{
    EnsurePersistenceAllowed();

    try
    {
        return base.SaveChanges(
            acceptAllChangesOnSuccess);
    }
    catch (Exception exception)
    {
        RecordSerializablePersistenceFailure(
            exception);

        throw;
    }
}

public override Task<int> SaveChangesAsync(
    CancellationToken cancellationToken = default)
{
    return SaveChangesProtectedAsync(
        acceptAllChangesOnSuccess: true,
        applyUpdatedAt: true,
        cancellationToken: cancellationToken);
}

public override Task<int> SaveChangesAsync(
    bool acceptAllChangesOnSuccess,
    CancellationToken cancellationToken = default)
{
    return SaveChangesProtectedAsync(
        acceptAllChangesOnSuccess:
            acceptAllChangesOnSuccess,
        applyUpdatedAt: false,
        cancellationToken: cancellationToken);
}

/// <summary>
/// Protects the complete asynchronous persistence
/// operation, including application-level processing
/// that occurs before EF Core executes database commands.
/// </summary>
private async Task<int> SaveChangesProtectedAsync(
    bool acceptAllChangesOnSuccess,
    bool applyUpdatedAt,
    CancellationToken cancellationToken)
{
    EnsurePersistenceAllowed();

    try
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (applyUpdatedAt)
        {
            ApplyAutomaticUpdatedAt();
        }

        return await base.SaveChangesAsync(
            acceptAllChangesOnSuccess,
            cancellationToken);
    }
    catch (Exception exception)
    {
        RecordSerializablePersistenceFailure(
            exception);

        throw;
    }
}


private void ApplyAutomaticUpdatedAt()
{
    foreach (var entry in ChangeTracker
        .Entries<Domain.Common.BaseEntity>())
    {
        if (entry.State != EntityState.Modified)
        {
            continue;
        }

        // Canonical workflow services may explicitly assign
        // modification timestamps as part of an atomic
        // lifecycle transition.
        //
        // Preserve those timestamps when their values
        // actually differ from the original tracked values.
        //
        // Generic repository updates may mark every property
        // as modified, so IsModified alone is insufficient.
        if (entry.Entity is CrabLot
            or CrabLotInspectionAssignment
            or CrabLotInspectionReport
            or CrabLotStockingAssignment
            or CrabLotStockingSummary)
        {
            var updatedAtProperty =
                entry.Property(entity => entity.UpdatedAt);

            var currentUpdatedAt =
                updatedAtProperty.CurrentValue;

            var originalUpdatedAt =
                updatedAtProperty.OriginalValue;

            if (updatedAtProperty.IsModified &&
                currentUpdatedAt.HasValue &&
                currentUpdatedAt.Value != default &&
                currentUpdatedAt.Value.Kind ==
                    DateTimeKind.Utc &&
                currentUpdatedAt != originalUpdatedAt)
            {
                continue;
            }
        }

        // Preserve existing automatic timestamp behavior
        // for ordinary updates and unrelated entities.
        entry.Entity.UpdatedAt = DateTime.UtcNow;
    }
}


}
