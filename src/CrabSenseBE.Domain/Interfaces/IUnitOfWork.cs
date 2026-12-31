using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Interfaces;

/// <summary>Unit of Work pattern — wraps all repositories + SaveChanges</summary>
public interface IUnitOfWork : IDisposable
{
    bool HasSerializableTransaction => false;
    IRepository<AppUser> Users { get; }
    IRepository<FarmingArea> FarmingAreas { get; }
    IRepository<FarmingRow> FarmingRows { get; }
    IRepository<Box> Boxes { get; }
    IRepository<Crab> Crabs { get; }
    IRepository<CrabLot> CrabLots { get; }
    IRepository<CrabLotCreateReceipt> CrabLotCreateReceipts { get; }
    IRepository<CrabLotArea> CrabLotAreas { get; }
    IRepository<CrabLotAreaInspection> CrabLotAreaInspections { get; }
    IRepository<CrabLotAreaReviewItem> CrabLotAreaReviewItems { get; }

    /// <summary>
    /// Repository for inbound crab lot inspection assignments.
    /// </summary>
    IRepository<CrabLotInspectionAssignment> CrabLotInspectionAssignments { get; }

    /// <summary>
    /// Repository for inbound crab lot inspection reports.
    /// </summary>
    IRepository<CrabLotInspectionReport> CrabLotInspectionReports { get; }

    /// <summary>
    /// Repository for canonical crab lot stocking assignments.
    /// </summary>
    IRepository<CrabLotStockingAssignment> CrabLotStockingAssignments { get; }

    /// <summary>
    /// Repository for canonical crab lot stocking summaries.
    /// </summary>
    IRepository<CrabLotStockingSummary> CrabLotStockingSummaries { get; }
    IRepository<CrabMortalityRecord> CrabMortalityRecords { get; }
    IRepository<OperationLog> OperationLogs { get; }
    IRepository<CrabBoxAllocation> CrabBoxAllocations { get; }
    IRepository<MoltingRecord> MoltingRecords { get; }
    IRepository<BoxStatusHistory> BoxStatusHistories { get; }
    IRepository<CrabStatusHistory> CrabStatusHistories { get; }
    IRepository<CrabEventCorrection> CrabEventCorrections { get; }
    IRepository<CrabWeightHistory> CrabWeightHistories { get; }
    IRepository<CrabAiAnalysis> CrabAiAnalyses { get; }
    IRepository<CrabHarvestHistory> CrabHarvestHistories { get; }
    IRepository<WaterSystem> WaterSystems { get; }
    IRepository<RasComponent> RasComponents { get; }
    IRepository<RasEquipment> RasEquipment { get; }
    IRepository<RasEquipmentCatalogItem> RasEquipmentCatalog { get; }
    IRepository<WaterFlow> WaterFlows { get; }
    IRepository<Sensor> Sensors { get; }
    IRepository<Device> Devices { get; }
    IRepository<DeviceMonitoringPolicy> DeviceMonitoringPolicies { get; }
    IRepository<DeviceConnectionEvent> DeviceConnectionEvents { get; }
    IRepository<ControllerPort> ControllerPorts { get; }
    IRepository<ControllerEvent> ControllerEvents { get; }
    IRepository<WaterMeasurement> WaterMeasurements { get; }
    IRepository<WaterAnalysisRun> WaterAnalysisRuns { get; }
    IRepository<Hdf5Upload> Hdf5Uploads { get; }
    IRepository<AlertThreshold> AlertThresholds { get; }
    IRepository<Alert> Alerts { get; }
    IRepository<Notification> Notifications { get; }
    IRepository<NotificationChannel> NotificationChannels { get; }
    IRepository<NotificationRule> NotificationRules { get; }
    IRepository<NotificationDelivery> NotificationDeliveries { get; }
    IRepository<UserPushToken> UserPushTokens { get; }
    IRepository<MediaAsset> MediaAssets { get; }
    IRepository<WaterBenchEvidence> WaterBenchEvidence { get; }
    IRepository<CameraScheduleAssignment> CameraScheduleAssignments { get; }
    IRepository<CameraRecordingExecution> CameraRecordingExecutions { get; }
    IRepository<CameraRecordingAgent> CameraRecordingAgents { get; }
    IRepository<HarvestVoucher> HarvestVouchers { get; }
    IRepository<HarvestLine> HarvestLines { get; }
    IRepository<HarvestApprovedLine> HarvestApprovedLines { get; }
    IRepository<FrozenLot> FrozenLots { get; }
    IRepository<FrozenStorageTransaction> FrozenStorageTransactions { get; }
    IRepository<FrozenInventoryAdjustment> FrozenInventoryAdjustments { get; }
    IRepository<FrozenInventoryOpeningBalance> FrozenInventoryOpeningBalances { get; }
    IRepository<QrCode> QrCodes { get; }
    IRepository<TraceabilityLink> TraceabilityLinks { get; }
    IRepository<Customer> Customers { get; }
    IRepository<PriceList> PriceLists { get; }
    IRepository<SalesOrder> SalesOrders { get; }
    IRepository<SalesOrderLine> SalesOrderLines { get; }
    IRepository<Delivery> Deliveries { get; }
    IRepository<Payment> Payments { get; }
    IRepository<Invoice> Invoices { get; }
    IRepository<FarmSettings> FarmSettings { get; }
    IRepository<AiDetection> AiDetections { get; }
    IRepository<AiFeedback> AiFeedbacks { get; }
    IRepository<AiRecommendation> AiRecommendations { get; }
    IRepository<Inspection> Inspections { get; }
    IRepository<FarmOperation> FarmOperations { get; }
    IRepository<SaleTransaction> SaleTransactions { get; }
    IRepository<ScheduledFarmTask> ScheduledFarmTasks { get; }
    IRepository<FeedingEvent> FeedingEvents { get; }
    IRepository<ObservationEvent> ObservationEvents { get; }
    IRepository<TrainingLabel> TrainingLabels { get; }
    IRepository<EdgeCommand> EdgeCommands { get; }
    IRepository<CameraRail> CameraRails { get; }
    IRepository<RailBoxSlot> RailBoxSlots { get; }
    IRepository<RailCaptureRequest> RailCaptureRequests { get; }
    IRepository<RailCaptureSchedule> RailCaptureSchedules { get; }
    IRepository<RailCaptureRun> RailCaptureRuns { get; }
    IRepository<FrozenCabinet> FrozenCabinets { get; }
    IRepository<FrozenBin> FrozenBins { get; }
    IRepository<FrozenCrabItem> FrozenCrabItems { get; }
    IRepository<FarmManagerAssignment> FarmManagerAssignments { get; }
    IRepository<FarmStaffAssignment> FarmStaffAssignments { get; }
    IRepository<FarmKiosk> FarmKiosks { get; }
    IRepository<WaterBenchStation> WaterBenchStations { get; }
    IRepository<KioskProvisioningCode> KioskProvisioningCodes { get; }
    IRepository<KioskCredential> KioskCredentials { get; }

    IRepository<FarmHarvestSizeVersion> FarmHarvestSizeVersions { get; }
    IRepository<HarvestAssignment> HarvestAssignments { get; }
    IRepository<HarvestAssignmentLine> HarvestAssignmentLines { get; }
    IRepository<HarvestWeightReview> HarvestWeightReviews { get; }
    // 2026-12-01 10:03 (+07): việc kiểm tra hộp.
    IRepository<BoxInspectionAssignment> BoxInspectionAssignments { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
    void AbandonChanges();

    /// <summary>
/// Requires an active database transaction owned by the caller.
/// This method does not create, commit, or roll back a transaction.
/// </summary>
void EnsureActiveDatabaseTransaction();

/// <summary>
/// Executes a complete operation inside a serializable transaction.
///
/// The operation is responsible for explicitly persisting
/// its changes through SaveChangesAsync.
///
/// Any SaveChanges failure marks the operation as rollback-only.
/// Catching a persistence exception, clearing tracked entities,
/// or attempting another save cannot restore commit eligibility.
///
/// Nested and ambient transactions are not supported.
/// The operation must not directly commit, roll back, dispose,
/// or otherwise replace the transaction owned by this method.
///
/// All persistence work must be awaited before the operation
/// returns. Concurrent use of the same unit of work or database
/// context is not supported.
///
/// The transaction is committed only after successful operation
/// completion, persistence validation, and cancellation checks.
///
/// Failed operations must be rolled back. Automatic retries
/// are not performed by this method.
/// </summary>

Task<TResult> ExecuteSerializableAsync<TResult>(
    Func<CancellationToken, Task<TResult>> operation,
    CancellationToken ct = default);


    /// <summary>Lấy các ID khu được gán cho từng Farm Administrator trong danh sách đầu vào.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>>> GetFarmAdministratorAreaAssignmentsAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken ct = default);
    Task<List<CrabMortalityRecord>> GetMortalityRecordsWithDetailsAsync(CancellationToken ct = default);
    Task<Crab?> GetCrabWithDetailsAsync(Guid crabId, CancellationToken cancellationToken = default);
    /// <summary>Số tiếp theo trong dãy UserCode của đúng role.</summary>
    Task<long> GetNextUserCodeNumberAsync(UserRole role, CancellationToken ct = default);
}
