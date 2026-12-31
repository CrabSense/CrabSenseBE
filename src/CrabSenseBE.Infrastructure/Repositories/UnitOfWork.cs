using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
using System.Transactions;
using Npgsql;
namespace CrabSenseBE.Infrastructure.Repositories;

public class UnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _context;
    public bool HasSerializableTransaction =>
        _context.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel
            == System.Data.IsolationLevel.Serializable;
    // A failed transaction cleanup makes the current
    // unit of work unsafe for further transactional use.
    private bool _transactionCleanupFailed;

    public UnitOfWork(AppDbContext context)
    {
        _context = context;
    }

    // Auth
    private IRepository<AppUser>? _users;
    public IRepository<AppUser> Users => _users ??= new GenericRepository<AppUser>(_context);

    private IRepository<FarmingArea>? _farmingAreas;
    public IRepository<FarmingArea> FarmingAreas => _farmingAreas ??= new GenericRepository<FarmingArea>(_context);

    private IRepository<FarmingRow>? _farmingRows;
    public IRepository<FarmingRow> FarmingRows => _farmingRows ??= new GenericRepository<FarmingRow>(_context);

    private IRepository<Box>? _boxes;
    public IRepository<Box> Boxes => _boxes ??= new GenericRepository<Box>(_context);

    private IRepository<Crab>? _crabs;
    public IRepository<Crab> Crabs => _crabs ??= new GenericRepository<Crab>(_context);

    private IRepository<CrabLot>? _crabLots;
    public IRepository<CrabLot> CrabLots => _crabLots ??= new GenericRepository<CrabLot>(_context);

    private IRepository<CrabLotArea>? _crabLotAreas;
    public IRepository<CrabLotArea> CrabLotAreas => _crabLotAreas ??= new GenericRepository<CrabLotArea>(_context);

    private IRepository<CrabLotAreaInspection>? _crabLotAreaInspections;
    public IRepository<CrabLotAreaInspection> CrabLotAreaInspections =>
        _crabLotAreaInspections ??= new GenericRepository<CrabLotAreaInspection>(_context);

    private IRepository<CrabLotAreaReviewItem>? _crabLotAreaReviewItems;
    public IRepository<CrabLotAreaReviewItem> CrabLotAreaReviewItems =>
        _crabLotAreaReviewItems ??= new GenericRepository<CrabLotAreaReviewItem>(_context);

    // Crab lot inbound inspection.

    private IRepository<CrabLotInspectionAssignment>?
        _crabLotInspectionAssignments;

    public IRepository<CrabLotInspectionAssignment>
        CrabLotInspectionAssignments =>
            _crabLotInspectionAssignments ??=
                new GenericRepository<CrabLotInspectionAssignment>(_context);

    private IRepository<CrabLotInspectionReport>?
        _crabLotInspectionReports;

    public IRepository<CrabLotInspectionReport>
        CrabLotInspectionReports =>
            _crabLotInspectionReports ??=
                new GenericRepository<CrabLotInspectionReport>(_context);


    // Crab lot stocking authorization.

    private IRepository<CrabLotStockingAssignment>?
        _crabLotStockingAssignments;

    public IRepository<CrabLotStockingAssignment>
        CrabLotStockingAssignments =>
            _crabLotStockingAssignments ??=
                new GenericRepository<CrabLotStockingAssignment>(_context);

    // Canonical crab lot stocking summaries.

private IRepository<CrabLotStockingSummary>?
    _crabLotStockingSummaries;

public IRepository<CrabLotStockingSummary>
    CrabLotStockingSummaries =>
        _crabLotStockingSummaries ??=
            new GenericRepository<CrabLotStockingSummary>(_context);



    private IRepository<OperationLog>? _operationLogs;
    public IRepository<OperationLog> OperationLogs => _operationLogs ??= new GenericRepository<OperationLog>(_context);

    private IRepository<CrabBoxAllocation>? _crabBoxAllocations;
    public IRepository<CrabBoxAllocation> CrabBoxAllocations =>
        _crabBoxAllocations ??= new GenericRepository<CrabBoxAllocation>(_context);

    private IRepository<MoltingRecord>? _moltingRecords;
    public IRepository<MoltingRecord> MoltingRecords =>
        _moltingRecords ??= new GenericRepository<MoltingRecord>(_context);

    private IRepository<BoxStatusHistory>? _boxStatusHistories;
    public IRepository<BoxStatusHistory> BoxStatusHistories =>
        _boxStatusHistories ??= new GenericRepository<BoxStatusHistory>(_context);

    private IRepository<CrabStatusHistory>? _crabStatusHistories;
    public IRepository<CrabStatusHistory> CrabStatusHistories =>
        _crabStatusHistories ??= new GenericRepository<CrabStatusHistory>(_context);

    private IRepository<CrabEventCorrection>? _crabEventCorrections;
    public IRepository<CrabEventCorrection> CrabEventCorrections =>
        _crabEventCorrections ??= new GenericRepository<CrabEventCorrection>(_context);

    private IRepository<CrabWeightHistory>? _crabWeightHistories;
    public IRepository<CrabWeightHistory> CrabWeightHistories =>
        _crabWeightHistories ??= new GenericRepository<CrabWeightHistory>(_context);

    private IRepository<CrabAiAnalysis>? _crabAiAnalyses;
    public IRepository<CrabAiAnalysis> CrabAiAnalyses =>
        _crabAiAnalyses ??= new GenericRepository<CrabAiAnalysis>(_context);

    private IRepository<CrabHarvestHistory>? _crabHarvestHistories;
    public IRepository<CrabHarvestHistory> CrabHarvestHistories =>
        _crabHarvestHistories ??= new GenericRepository<CrabHarvestHistory>(_context);


    private IRepository<CrabMortalityRecord>? _crabMortalityRecords;
    public IRepository<CrabMortalityRecord> CrabMortalityRecords =>
    _crabMortalityRecords ??= new GenericRepository<CrabMortalityRecord>(_context);
    private IRepository<FrozenCabinet>? _frozenCabinets;
    private IRepository<FrozenBin>? _frozenBins;
    public IRepository<FrozenCabinet> FrozenCabinets =>
        _frozenCabinets ??= new GenericRepository<FrozenCabinet>(_context);
    public IRepository<FrozenBin> FrozenBins =>
        _frozenBins ??= new GenericRepository<FrozenBin>(_context);
    private IRepository<FrozenCrabItem>? _frozenCrabItems;

    public IRepository<FrozenCrabItem> FrozenCrabItems =>
        _frozenCrabItems ??= new GenericRepository<FrozenCrabItem>(_context);

    // IoT
    private IRepository<WaterSystem>? _waterSystems;
    public IRepository<WaterSystem> WaterSystems => _waterSystems ??= new GenericRepository<WaterSystem>(_context);

    private IRepository<RasComponent>? _rasComponents;
    public IRepository<RasComponent> RasComponents =>
        _rasComponents ??= new GenericRepository<RasComponent>(_context);

    private IRepository<RasEquipment>? _rasEquipment;
    public IRepository<RasEquipment> RasEquipment =>
        _rasEquipment ??= new GenericRepository<RasEquipment>(_context);

    private IRepository<RasEquipmentCatalogItem>? _rasEquipmentCatalog;
    public IRepository<RasEquipmentCatalogItem> RasEquipmentCatalog =>
        _rasEquipmentCatalog ??= new GenericRepository<RasEquipmentCatalogItem>(_context);

    private IRepository<WaterFlow>? _waterFlows;
    public IRepository<WaterFlow> WaterFlows => _waterFlows ??= new GenericRepository<WaterFlow>(_context);

    private IRepository<Sensor>? _sensors;
    public IRepository<Sensor> Sensors => _sensors ??= new GenericRepository<Sensor>(_context);

    private IRepository<ControllerEvent>? _controllerEvents;
    public IRepository<ControllerEvent> ControllerEvents => _controllerEvents ??= new GenericRepository<ControllerEvent>(_context);

    private IRepository<ControllerPort>? _controllerPorts;
    public IRepository<ControllerPort> ControllerPorts => _controllerPorts ??= new GenericRepository<ControllerPort>(_context);
    private IRepository<Device>? _devices;
    public IRepository<Device> Devices => _devices ??= new GenericRepository<Device>(_context);
    private IRepository<DeviceMonitoringPolicy>? _deviceMonitoringPolicies;
    public IRepository<DeviceMonitoringPolicy> DeviceMonitoringPolicies =>
        _deviceMonitoringPolicies ??= new GenericRepository<DeviceMonitoringPolicy>(_context);
    private IRepository<DeviceConnectionEvent>? _deviceConnectionEvents;
    public IRepository<DeviceConnectionEvent> DeviceConnectionEvents =>
        _deviceConnectionEvents ??= new GenericRepository<DeviceConnectionEvent>(_context);

    private IRepository<WaterMeasurement>? _waterMeasurements;
    public IRepository<WaterMeasurement> WaterMeasurements => _waterMeasurements ??= new GenericRepository<WaterMeasurement>(_context);

    private IRepository<WaterAnalysisRun>? _waterAnalysisRuns;
    public IRepository<WaterAnalysisRun> WaterAnalysisRuns =>
        _waterAnalysisRuns ??= new GenericRepository<WaterAnalysisRun>(_context);

    private IRepository<Hdf5Upload>? _hdf5Uploads;
    public IRepository<Hdf5Upload> Hdf5Uploads => _hdf5Uploads ??= new GenericRepository<Hdf5Upload>(_context);

    // Alerts
    private IRepository<AlertThreshold>? _alertThresholds;
    public IRepository<AlertThreshold> AlertThresholds => _alertThresholds ??= new GenericRepository<AlertThreshold>(_context);

    private IRepository<Alert>? _alerts;
    public IRepository<Alert> Alerts => _alerts ??= new GenericRepository<Alert>(_context);

    private IRepository<Notification>? _notifications;
    public IRepository<Notification> Notifications => _notifications ??= new GenericRepository<Notification>(_context);

    private IRepository<NotificationChannel>? _notificationChannels;
    public IRepository<NotificationChannel> NotificationChannels =>
        _notificationChannels ??= new GenericRepository<NotificationChannel>(_context);

    private IRepository<NotificationRule>? _notificationRules;
    public IRepository<NotificationRule> NotificationRules =>
        _notificationRules ??= new GenericRepository<NotificationRule>(_context);

    private IRepository<NotificationDelivery>? _notificationDeliveries;
    public IRepository<NotificationDelivery> NotificationDeliveries =>
        _notificationDeliveries ??= new GenericRepository<NotificationDelivery>(_context);

    private IRepository<UserPushToken>? _userPushTokens;
    public IRepository<UserPushToken> UserPushTokens =>
        _userPushTokens ??= new GenericRepository<UserPushToken>(_context);

    private IRepository<CameraScheduleAssignment>? _cameraAssignments;
    public IRepository<CameraScheduleAssignment> CameraScheduleAssignments=>_cameraAssignments??=new GenericRepository<CameraScheduleAssignment>(_context);
    private IRepository<CameraRecordingExecution>? _cameraExecutions;
    public IRepository<CameraRecordingExecution> CameraRecordingExecutions=>_cameraExecutions??=new GenericRepository<CameraRecordingExecution>(_context);
    private IRepository<CameraRecordingAgent>? _cameraAgents;
    public IRepository<CameraRecordingAgent> CameraRecordingAgents=>_cameraAgents??=new GenericRepository<CameraRecordingAgent>(_context);
    private IRepository<WaterBenchEvidence>? _waterBenchEvidence;
    public IRepository<WaterBenchEvidence> WaterBenchEvidence =>
        _waterBenchEvidence ??= new GenericRepository<WaterBenchEvidence>(_context);
    private IRepository<CrabLotCreateReceipt>? _crabLotCreateReceipts;
    public IRepository<CrabLotCreateReceipt> CrabLotCreateReceipts =>
        _crabLotCreateReceipts ??= new GenericRepository<CrabLotCreateReceipt>(_context);
    private IRepository<MediaAsset>? _mediaAssets;
    public IRepository<MediaAsset> MediaAssets =>
        _mediaAssets ??= new GenericRepository<MediaAsset>(_context);

    // Harvest / Frozen / QR
    private IRepository<HarvestVoucher>? _harvestVouchers;
    public IRepository<HarvestVoucher> HarvestVouchers => _harvestVouchers ??= new GenericRepository<HarvestVoucher>(_context);

    private IRepository<HarvestLine>? _harvestLines;
    public IRepository<HarvestLine> HarvestLines => _harvestLines ??= new GenericRepository<HarvestLine>(_context);

    private IRepository<HarvestApprovedLine>? _harvestApprovedLines;
    public IRepository<HarvestApprovedLine> HarvestApprovedLines =>
        _harvestApprovedLines ??= new GenericRepository<HarvestApprovedLine>(_context);

    private IRepository<FrozenLot>? _frozenLots;
    public IRepository<FrozenLot> FrozenLots => _frozenLots ??= new GenericRepository<FrozenLot>(_context);

    private IRepository<FrozenStorageTransaction>? _frozenStorageTransactions;
    public IRepository<FrozenStorageTransaction> FrozenStorageTransactions =>
        _frozenStorageTransactions ??= new GenericRepository<FrozenStorageTransaction>(_context);

    private IRepository<FrozenInventoryAdjustment>? _frozenInventoryAdjustments;
    public IRepository<FrozenInventoryAdjustment> FrozenInventoryAdjustments =>
        _frozenInventoryAdjustments ??= new GenericRepository<FrozenInventoryAdjustment>(_context);

    private IRepository<FrozenInventoryOpeningBalance>? _frozenInventoryOpeningBalances;
    public IRepository<FrozenInventoryOpeningBalance> FrozenInventoryOpeningBalances =>
        _frozenInventoryOpeningBalances ??=
            new GenericRepository<FrozenInventoryOpeningBalance>(_context);

    private IRepository<QrCode>? _qrCodes;
    public IRepository<QrCode> QrCodes => _qrCodes ??= new GenericRepository<QrCode>(_context);

    private IRepository<TraceabilityLink>? _traceabilityLinks;
    public IRepository<TraceabilityLink> TraceabilityLinks => _traceabilityLinks ??= new GenericRepository<TraceabilityLink>(_context);

    // Sales
    private IRepository<Customer>? _customers;
    public IRepository<Customer> Customers => _customers ??= new GenericRepository<Customer>(_context);

    private IRepository<PriceList>? _priceLists;
    public IRepository<PriceList> PriceLists => _priceLists ??= new GenericRepository<PriceList>(_context);

    private IRepository<SalesOrder>? _salesOrders;
    public IRepository<SalesOrder> SalesOrders => _salesOrders ??= new GenericRepository<SalesOrder>(_context);

    private IRepository<SalesOrderLine>? _salesOrderLines;
    public IRepository<SalesOrderLine> SalesOrderLines => _salesOrderLines ??= new GenericRepository<SalesOrderLine>(_context);

    private IRepository<Delivery>? _deliveries;
    public IRepository<Delivery> Deliveries => _deliveries ??= new GenericRepository<Delivery>(_context);

    private IRepository<Payment>? _payments;
    public IRepository<Payment> Payments => _payments ??= new GenericRepository<Payment>(_context);

    private IRepository<Invoice>? _invoices;
    public IRepository<Invoice> Invoices => _invoices ??= new GenericRepository<Invoice>(_context);

    private IRepository<FarmSettings>? _farmSettings;
    public IRepository<FarmSettings> FarmSettings => _farmSettings ??= new GenericRepository<FarmSettings>(_context);

    // AI
    private IRepository<AiDetection>? _aiDetections;
    public IRepository<AiDetection> AiDetections => _aiDetections ??= new GenericRepository<AiDetection>(_context);

    private IRepository<AiFeedback>? _aiFeedbacks;
    public IRepository<AiFeedback> AiFeedbacks => _aiFeedbacks ??= new GenericRepository<AiFeedback>(_context);

    private IRepository<AiRecommendation>? _aiRecommendations;
    public IRepository<AiRecommendation> AiRecommendations => _aiRecommendations ??= new GenericRepository<AiRecommendation>(_context);

    private IRepository<Inspection>? _inspections;
    public IRepository<Inspection> Inspections => _inspections ??= new GenericRepository<Inspection>(_context);

    private IRepository<FarmOperation>? _farmOperations;
    public IRepository<FarmOperation> FarmOperations =>
        _farmOperations ??= new GenericRepository<FarmOperation>(_context);

    private IRepository<SaleTransaction>? _saleTransactions;
    public IRepository<SaleTransaction> SaleTransactions =>
        _saleTransactions ??= new GenericRepository<SaleTransaction>(_context);

    private IRepository<ScheduledFarmTask>? _scheduledFarmTasks;
    public IRepository<ScheduledFarmTask> ScheduledFarmTasks =>
        _scheduledFarmTasks ??= new GenericRepository<ScheduledFarmTask>(_context);

    private IRepository<FeedingEvent>? _feedingEvents;
    public IRepository<FeedingEvent> FeedingEvents =>
        _feedingEvents ??= new GenericRepository<FeedingEvent>(_context);

    private IRepository<ObservationEvent>? _observationEvents;
    public IRepository<ObservationEvent> ObservationEvents =>
        _observationEvents ??= new GenericRepository<ObservationEvent>(_context);

    private IRepository<TrainingLabel>? _trainingLabels;
    public IRepository<TrainingLabel> TrainingLabels =>
        _trainingLabels ??= new GenericRepository<TrainingLabel>(_context);

    private IRepository<EdgeCommand>? _edgeCommands;
    public IRepository<EdgeCommand> EdgeCommands =>
        _edgeCommands ??= new GenericRepository<EdgeCommand>(_context);

    private IRepository<CameraRail>? _cameraRails;
    public IRepository<CameraRail> CameraRails =>
        _cameraRails ??= new GenericRepository<CameraRail>(_context);

    private IRepository<RailBoxSlot>? _railBoxSlots;
    public IRepository<RailBoxSlot> RailBoxSlots =>
        _railBoxSlots ??= new GenericRepository<RailBoxSlot>(_context);

    private IRepository<RailCaptureRequest>? _railCaptureRequests;
    public IRepository<RailCaptureRequest> RailCaptureRequests =>
        _railCaptureRequests ??= new GenericRepository<RailCaptureRequest>(_context);

    private IRepository<RailCaptureSchedule>? _railCaptureSchedules;
    public IRepository<RailCaptureSchedule> RailCaptureSchedules =>
        _railCaptureSchedules ??= new GenericRepository<RailCaptureSchedule>(_context);

    private IRepository<RailCaptureRun>? _railCaptureRuns;
    public IRepository<RailCaptureRun> RailCaptureRuns =>
        _railCaptureRuns ??= new GenericRepository<RailCaptureRun>(_context);

    private IRepository<FarmManagerAssignment>? _farmManagerAssignments;
    public IRepository<FarmManagerAssignment> FarmManagerAssignments =>
        _farmManagerAssignments ??= new GenericRepository<FarmManagerAssignment>(_context);

    private IRepository<FarmStaffAssignment>? _farmStaffAssignments;
    public IRepository<FarmStaffAssignment> FarmStaffAssignments =>
        _farmStaffAssignments ??= new GenericRepository<FarmStaffAssignment>(_context);

    private IRepository<FarmKiosk>? _farmKiosks;
    public IRepository<FarmKiosk> FarmKiosks =>
        _farmKiosks ??= new GenericRepository<FarmKiosk>(_context);

    private IRepository<WaterBenchStation>? _waterBenchStations;
    public IRepository<WaterBenchStation> WaterBenchStations =>
        _waterBenchStations ??= new GenericRepository<WaterBenchStation>(_context);

    private IRepository<KioskProvisioningCode>? _kioskProvisioningCodes;
    public IRepository<KioskProvisioningCode> KioskProvisioningCodes =>
        _kioskProvisioningCodes ??= new GenericRepository<KioskProvisioningCode>(_context);

    private IRepository<KioskCredential>? _kioskCredentials;
    public IRepository<KioskCredential> KioskCredentials =>
        _kioskCredentials ??= new GenericRepository<KioskCredential>(_context);

    private IRepository<HarvestAssignment>? _harvestAssignments;
    public IRepository<HarvestAssignment> HarvestAssignments =>
        _harvestAssignments ??= new GenericRepository<HarvestAssignment>(_context);

    private IRepository<HarvestAssignmentLine>? _harvestAssignmentLines;
    private IRepository<HarvestWeightReview>? _harvestWeightReviews;
    public IRepository<HarvestWeightReview> HarvestWeightReviews =>
        _harvestWeightReviews ??= new GenericRepository<HarvestWeightReview>(_context);
    private IRepository<FarmHarvestSizeVersion>? _farmHarvestSizeVersions;
    public IRepository<FarmHarvestSizeVersion> FarmHarvestSizeVersions =>
        _farmHarvestSizeVersions ??= new GenericRepository<FarmHarvestSizeVersion>(_context);

    public IRepository<HarvestAssignmentLine> HarvestAssignmentLines =>
        _harvestAssignmentLines ??= new GenericRepository<HarvestAssignmentLine>(_context);

    // Box inspection assignments.
    private IRepository<BoxInspectionAssignment>? _boxInspectionAssignments;

    public IRepository<BoxInspectionAssignment> BoxInspectionAssignments =>
        _boxInspectionAssignments ??=
            new GenericRepository<BoxInspectionAssignment>(_context);

public async Task<int> SaveChangesAsync(
    CancellationToken ct = default)
{
    _context.EnsurePersistenceContextUsable();

    _context.ThrowIfSerializablePersistenceFailed();

    try
    {
        return await _context.SaveChangesAsync(ct);
    }
    catch (Exception exception)
    {
        // Defense in depth: capture failures even if
        // a derived context overrides SaveChangesAsync
        // and throws before calling the base implementation.
        _context.RecordSerializablePersistenceFailure(
            exception);

        // Standalone persistence operations do not pass
        // through the serializable transaction exception mapper.
        if (!_context.HasActiveSerializablePersistenceScope &&
            IsCrabRegistrationConflict(exception))
        {
            throw new DbUpdateConcurrencyException(
                "The operation conflicted with an existing crab identity, " +
                "QR code, or box allocation. Reload the data before retrying.",
                exception);
        }

        throw;
    }
}


/// <inheritdoc />
public void EnsureActiveDatabaseTransaction()
{
    _context.EnsurePersistenceContextUsable();

    if (!_context.Database.IsRelational() ||
        _context.Database.CurrentTransaction is null)
    {
        throw new InvalidOperationException(
            "An active caller-owned database transaction is required.");
    }

    _context.ThrowIfSerializablePersistenceFailed();
}



public async Task<TResult> ExecuteSerializableAsync<TResult>(
    Func<CancellationToken, Task<TResult>> operation,
    CancellationToken ct = default)
{
    ArgumentNullException.ThrowIfNull(operation);

    ct.ThrowIfCancellationRequested();

    if (_transactionCleanupFailed)
    {
        throw new InvalidOperationException(
            "The unit of work cannot execute another " +
            "transaction after a transaction cleanup failure.");
    }

    _context.EnsurePersistenceContextUsable();

    if (!_context.Database.IsRelational())
    {
        throw new InvalidOperationException(
            "Serializable operations require a relational database.");
    }

    if (_context.HasActiveSerializablePersistenceScope
        || _context.Database.CurrentTransaction is not null
        || Transaction.Current is not null)
    {
        throw new InvalidOperationException(
            "Nested transactions are not supported " +
            "for serializable operations.");
    }

    if (_context.ChangeTracker.HasChanges())
    {
        throw new InvalidOperationException(
            "A serializable operation cannot start " +
            "with pending tracked changes.");
    }

    _context.ChangeTracker.Clear();

    IDbContextTransaction? transaction = null;
    Exception? primaryFailure = null;

    var committed = false;
    var commitAttempted = false;

    _context.BeginSerializablePersistenceScope();

    try
    {
        transaction =
            await _context.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable,
                ct);

        var result = await operation(ct);

        // A swallowed persistence failure must prevent commit.
        _context.ThrowIfSerializablePersistenceFailed();

        if (_context.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException(
                "The serializable operation completed " +
                "with unsaved changes.");
        }

        ct.ThrowIfCancellationRequested();

        // Final rollback-only gate.
        _context.ThrowIfSerializablePersistenceFailed();

        commitAttempted = true;

        await transaction.CommitAsync(ct);

        committed = true;

        return result;
    }
    catch (Exception ex)
    {
        primaryFailure = ex;

        // A failed commit attempt may have an uncertain
        // database outcome. Prevent unsafe context reuse.
        if (commitAttempted && !committed)
        {
            _transactionCleanupFailed = true;
        }

        if (transaction is not null && !committed)
        {
            try
            {
                await transaction.RollbackAsync(
                    CancellationToken.None);
            }
            catch (Exception rollbackFailure)
            {
                _transactionCleanupFailed = true;

                RecordTransactionCleanupFailure(
                    ex,
                    "Rollback",
                    rollbackFailure);
            }
        }

        try
        {
            _context.ChangeTracker.Clear();
        }
        catch (Exception trackerFailure)
        {
            _transactionCleanupFailed = true;

            RecordTransactionCleanupFailure(
                ex,
                "ChangeTrackerClear",
                trackerFailure);
        }


        if (IsCrabLotCodeConflict(ex))
        {
            throw new DbUpdateConcurrencyException(
                "The crab lot code already exists. " +
                "Refresh the lot code before submitting again.",
                ex);
        }

        if (IsCrabLotInspectionConflict(ex))
        {
            throw new DbUpdateConcurrencyException(
                "An inspection already exists or was concurrently created " +
                "for this crab lot. Reload the current inspection state.",
                ex);
        }

        if (IsCrabLotStockingAssignmentConflict(ex))
        {
            throw new DbUpdateConcurrencyException(
                "A stocking assignment already exists or was " +
                "concurrently created for this crab lot. " +
                "Reload the current stocking assignment state.",
                ex);
        }


if (IsCrabLotStockingSummaryConflict(ex))
{
    throw new DbUpdateConcurrencyException(
        "A stocking summary already exists or was " +
        "concurrently created for this stocking assignment. " +
        "Reload the current stocking summary before retrying.",
        ex);
}


        if (IsCrabRegistrationConflict(ex))
{
    throw new DbUpdateConcurrencyException(
        "The crab registration conflicted with an existing " +
        "crab identity, QR code, or box allocation. " +
        "Reload the current registration state before retrying.",
        ex);
}

        if (IsSerializableConflict(ex))

        {
            throw new DbUpdateConcurrencyException(
                "The operation conflicted with a concurrent " +
                "database transaction. Reload the data and retry.",
                ex);
        }

        throw;
    }
    finally
    {
        try
        {
            if (transaction is not null)
            {
                try
                {
                    await transaction.DisposeAsync();
                }
                catch (Exception disposalFailure)
                {
                    _transactionCleanupFailed = true;

                    if (primaryFailure is not null)
                    {
                        RecordTransactionCleanupFailure(
                            primaryFailure,
                            "Dispose",
                            disposalFailure);
                    }
                    else if (committed)
                    {
                        throw new InvalidOperationException(
                            "The transaction committed successfully, " +
                            "but transaction disposal failed. " +
                            "Do not retry the operation blindly.",
                            disposalFailure);
                    }
                    else
                    {
                        throw;
                    }
                }
            }
        }
        finally
        {
            if (_transactionCleanupFailed)
            {
                _context.MarkPersistenceCleanupFailed();
            }

            _context.EndSerializablePersistenceScope();
        }
    }
}




/// <summary>
/// Retains transaction cleanup diagnostics without
/// replacing the primary operation exception.
/// </summary>
private static void RecordTransactionCleanupFailure(
    Exception primaryFailure,
    string phase,
    Exception cleanupFailure)
{
    var key = $"CrabSense.TransactionCleanup.{phase}";

    primaryFailure.Data[key] = cleanupFailure;
}


    private static bool IsSerializableConflict(Exception exception)
    {
        for (
            Exception? current = exception;
            current is not null;
            current = current.InnerException)
        {
            if (current is PostgresException postgresException
                && postgresException.SqlState is "40001" or "40P01")
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCrabLotCodeConflict(
    Exception exception)
{
    for (
        Exception? current = exception;
        current is not null;
        current = current.InnerException)
    {
        if (current is PostgresException postgresException
            && postgresException.SqlState == "23505"
            && string.Equals(
                postgresException.ConstraintName,
                "IX_CrabLots_LotCode",
                StringComparison.Ordinal))
        {
            return true;
        }
    }

    return false;
}


private static bool IsCrabLotInspectionConflict(
    Exception exception)
{
    for (
        Exception? current = exception;
        current is not null;
        current = current.InnerException)
    {
        if (current is not PostgresException postgresException ||
            postgresException.SqlState != "23505")
        {
            continue;
        }

        if (!string.Equals(
                postgresException.SchemaName,
                "be",
                StringComparison.Ordinal))
        {
            continue;
        }

        if (postgresException.ConstraintName is
            "IX_CrabLotInspectionAssignments_CrabLotId" or
            "UX_CrabLotInspectionReports_AssignmentRevision" or
            "UX_CrabLotInspectionReports_CurrentReport")
        {
            return true;
        }
    }

    return false;
}


/// <summary>
/// Identifies a unique constraint violation caused by
/// concurrent creation of a canonical stocking assignment.
///
/// Only the explicitly recognized stocking assignment
/// unique index is mapped to this business conflict.
/// Unrelated persistence failures must remain unchanged.
/// </summary>
private static bool IsCrabLotStockingAssignmentConflict(
    Exception exception)
{
    for (
        Exception? current = exception;
        current is not null;
        current = current.InnerException)
    {
        if (current is not PostgresException
                postgresException ||
            postgresException.SqlState != "23505")
        {
            continue;
        }

        if (!string.Equals(
                postgresException.SchemaName,
                "be",
                StringComparison.Ordinal))
        {
            continue;
        }

        if (string.Equals(
                postgresException.ConstraintName,
                "UX_CrabLotStockingAssignments_CrabLotId",
                StringComparison.Ordinal))
        {
            return true;
        }
    }

    return false;
}

/// <summary>
/// Identifies database uniqueness conflicts involving
/// crab registration identities and open box allocations.
/// </summary>
private static bool IsCrabRegistrationConflict(
    Exception exception)
{
    for (
        Exception? current = exception;
        current is not null;
        current = current.InnerException)
    {
        if (current is not PostgresException postgresException ||
            postgresException.SqlState != "23505")
        {
            continue;
        }

        if (!string.Equals(
                postgresException.SchemaName,
                "be",
                StringComparison.Ordinal))
        {
            continue;
        }

        if (postgresException.ConstraintName is
            "IX_Crabs_Code" or
            "UX_Crabs_QrCode" or
            "UX_QrCodes_Code" or
            "UX_CrabBoxAllocations_OpenBox" or
            "UX_CrabBoxAllocations_OpenCrab")
        {
            return true;
        }
    }

    return false;
}



/// <summary>
/// Identifies PostgreSQL uniqueness conflicts involving
/// canonical stocking summary identities.
///
/// Only explicitly recognized summary indexes in the
/// application schema are mapped to workflow conflicts.
/// Unrelated persistence failures remain unchanged.
/// </summary>
private static bool IsCrabLotStockingSummaryConflict(
    Exception exception)
{
    for (
        Exception? current = exception;
        current is not null;
        current = current.InnerException)
    {
        if (current is not PostgresException postgresException ||
            postgresException.SqlState != "23505")
        {
            continue;
        }

        if (!string.Equals(
                postgresException.SchemaName,
                "be",
                StringComparison.Ordinal))
        {
            continue;
        }

        if (postgresException.ConstraintName is
            "UX_CrabLotStockingSummaries_WorkingAssignment" or
            "IX_CrabLotStockingSummaries_CrabLotId_FarmingAreaId_Revision")
        {
            return true;
        }
    }

    return false;
}




    public void AbandonChanges() => _context.ChangeTracker.Clear();

    /// <summary>Đọc các liên kết Admin–khu trong một truy vấn rồi nhóm theo tài khoản.</summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>>> GetFarmAdministratorAreaAssignmentsAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken ct = default)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, IReadOnlyCollection<Guid>>();

        var rows = await _context.FarmingAreas
            .SelectMany(
                area => area.Administrators.Where(admin => userIds.Contains(admin.Id)),
                (area, admin) => new { UserId = admin.Id, FarmingAreaId = area.Id })
            .ToListAsync(ct);

        return rows
            .GroupBy(row => row.UserId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyCollection<Guid>)group.Select(row => row.FarmingAreaId).ToList());
    }

    public Task<long> GetNextUserCodeNumberAsync(UserRole role, CancellationToken ct = default)
    {
        // Tên sequence cố định theo role, không ghép từ input.
        var sql = role switch
        {
            UserRole.SystemAdministrator => "SELECT nextval('be.user_code_sad_seq') AS \"Value\"",
            UserRole.FarmAdministrator => "SELECT nextval('be.user_code_fad_seq') AS \"Value\"",
            UserRole.FarmManager => "SELECT nextval('be.user_code_fmn_seq') AS \"Value\"",
            UserRole.FarmStaff => "SELECT nextval('be.user_code_fst_seq') AS \"Value\"",
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Role không có dãy mã tài khoản.")
        };
        return _context.Database.SqlQueryRaw<long>(sql).SingleAsync(ct);
    }

    public async Task<List<CrabMortalityRecord>> GetMortalityRecordsWithDetailsAsync(CancellationToken ct = default)
    {
        return await _context.CrabMortalityRecords
            .AsNoTracking()
            .Include(x => x.Crab)
            .Include(x => x.Box!)
                .ThenInclude(b => b.FarmingRow!)
                    .ThenInclude(r => r.FarmingArea)
            .OrderByDescending(x => x.MortalityDate)
            .ToListAsync(ct);
    }

    public async Task<Crab?> GetCrabWithDetailsAsync(Guid crabId, CancellationToken ct = default)
    {
        return await _context.Crabs
            .Include(c => c.BoxAllocations)
            .Include(c => c.MoltingRecords)
            .FirstOrDefaultAsync(c => c.Id == crabId, ct);
    }

    public void Dispose() => _context.Dispose();


}
