using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Domain.Interfaces;

/// <summary>Unit of Work pattern — wraps all repositories + SaveChanges</summary>
public interface IUnitOfWork : IDisposable
{
    IRepository<AppUser> Users { get; }
    IRepository<FarmingArea> FarmingAreas { get; }
    IRepository<FarmingRow> FarmingRows { get; }
    IRepository<Box> Boxes { get; }
    IRepository<Crab> Crabs { get; }
    IRepository<CrabLot> CrabLots { get; }
    IRepository<CrabLotArea> CrabLotAreas { get; }
    IRepository<CrabLotAreaReviewItem> CrabLotAreaReviewItems { get; }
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
    IRepository<WaterFlow> WaterFlows { get; }
    IRepository<Sensor> Sensors { get; }
    IRepository<Device> Devices { get; }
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
    IRepository<FrozenCrabItem> FrozenCrabItems { get; }
    IRepository<FarmManagerAssignment> FarmManagerAssignments { get; }
    IRepository<FarmStaffAssignment> FarmStaffAssignments { get; }
    IRepository<FarmKiosk> FarmKiosks { get; }
    IRepository<KioskProvisioningCode> KioskProvisioningCodes { get; }
    IRepository<KioskCredential> KioskCredentials { get; }

    IRepository<HarvestAssignment> HarvestAssignments { get; }
    IRepository<HarvestAssignmentLine> HarvestAssignmentLines { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// Executes a complete operation inside a serializable transaction.
    /// The operation is responsible for calling SaveChangesAsync.
    /// The transaction is committed only after the operation succeeds.
    /// Failed operations must be rolled back.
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
