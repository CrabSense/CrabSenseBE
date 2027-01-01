using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Options;
using CrabSenseBE.Application.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CrabSenseBE.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(ICurrentUserService)))
        {
            throw new InvalidOperationException(
                "ICurrentUserService must be registered before AddApplication. "
                + "Area-scoped services must not run without an authenticated user context.");
        }

        services.Configure<FcmOptions>(configuration.GetSection(FcmOptions.SectionName));
        services.Configure<WaterAnalysisOptions>(configuration.GetSection(WaterAnalysisOptions.SectionName));
        services.Configure<NotificationOptions>(configuration.GetSection(NotificationOptions.SectionName));
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserAdminService, UserAdminService>();
        services.AddScoped<IFarmingService, FarmingService>();
        services.AddScoped<IFarmLotService, FarmLotService>();

        // WF-01: Direct and delegated inbound crab lot inspection.
        services.AddScoped<CrabLotInspectionService>();

        services.AddScoped<ICrabLotInspectionService>(
            provider => provider
                .GetRequiredService<CrabLotInspectionService>());

        services.AddScoped<ICrabLotStaffInspectionService>(
            provider => provider
                .GetRequiredService<CrabLotInspectionService>());

        // WF-01: Independent crab lot stocking authorization.
        services.AddScoped<
            ICrabLotStockingService,
            CrabLotStockingService>();

        services.AddScoped<IHarvestService, HarvestService>();
        services.AddScoped<IFrozenStorageService, FrozenStorageService>();
        services.AddScoped<IFarmHistoryService, FarmHistoryService>();
        services.AddScoped<IMortalityService, MortalityService>();
        services.AddScoped<IBoxQrService, BoxQrService>();
        services.AddScoped<ITraceabilityService, TraceabilityService>();
        services.AddScoped<IIotService, IotService>();
        services.AddScoped<IEdgeCommandService, EdgeCommandService>();
        services.AddScoped<RailDesk>();
        // 2026-11-30 23:00 (+07): hình xem trực tiếp từ camera khung ray, giữ trong bộ nhớ.
        services.AddSingleton<RailPreviewStore>();
        // 2026-12-01 22:00 (+07): chuyển hộ bốn góc vùng chạy giữa web và controller.
        services.AddSingleton<RailCornerStore>();
        services.AddScoped<RailImageReconciler>();
        services.AddScoped<IKioskProvisioningService, KioskProvisioningService>();
        services.AddScoped<IRasFlowService, RasFlowService>();
        services.AddScoped<IWaterAnalysisService, WaterAnalysisService>();
        // Notification trước Alert vì AlertService phụ thuộc INotificationService
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IAlertService, AlertService>();
        services.AddScoped<IMediaService, MediaService>();
        services.AddScoped<ICrabImageService, CrabImageService>();
        services.AddScoped<ICrabLotComparisonReportService, CrabLotComparisonReportService>();
        services.AddScoped<IHarvestReportService, HarvestReportService>();
        services.AddScoped<IInventoryReportService, InventoryReportService>();
        services.AddScoped<ISurvivalRateReportService, SurvivalRateReportService>();
        services.AddScoped<IMoltingReportService, MoltingReportService>();
        services.AddScoped<IOperationalEfficiencyReportService, OperationalEfficiencyReportService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<FarmMonitoringService>();
        services.AddScoped<IBoxOverviewService, BoxOverviewService>();
        services.AddScoped<IBoxDetailService, BoxDetailService>();
        services.AddScoped<IFarmOperationService, FarmOperationService>();
        services.AddScoped<IManualInspectionService, ManualInspectionService>();
        services.AddScoped<ICrabConditionService, CrabConditionService>();
        services.AddScoped<IAiOpsService, AiOpsService>();
        services.AddScoped<ITrainingDataService, TrainingDataService>();
        services.AddScoped<TrainingImageService>(); // 2026-12-03 18:45 (+07): ảnh huấn luyện cua lột
        services.AddScoped<IOperationLogService, OperationLogService>();
        services.AddScoped<IScheduledTaskService, ScheduledTaskService>();
        services.AddScoped<ISalesService, SalesService>();
        services.AddScoped<ISalesOrderService, SalesOrderService>();
        services.AddScoped<IBoxCameraService, BoxCameraService>();
        services.AddScoped<IOperationalEfficiencyReportService, OperationalEfficiencyReportService>();
        services.AddScoped<IHarvestAssignmentService, HarvestAssignmentService>();
        services.AddScoped<HarvestRecorder>();
        services.AddScoped<HarvestWeightReviewService>();
        services.AddScoped<HarvestSizeConfiguration>();
        // 2026-12-01 10:03 (+07): giao việc kiểm tra hộp.
        services.AddScoped<IBoxInspectionService, BoxInspectionService>();

        services.AddHttpClient("telegram");
        services.AddHttpClient("zalo");
        services.AddHttpClient("fcm");
        services.AddHostedService<DisconnectCheckHostedService>();
        services.AddHostedService<WaterAnalysisProgressHostedService>();
        services.AddScoped<AreaInspectionReminderService>();
        services.AddHostedService<AreaInspectionReminderWorker>();
        services.AddHostedService<StockingStartReminderWorker>();
        services.AddHostedService<FrozenMonthReminderWorker>();
        services.AddHostedService<FrozenInboundReminderWorker>();
        services.AddHostedService<FrozenDispatchReminderWorker>();
        services.AddHostedService<HarvestRearingLimitWorker>();
        return services;
    }
}
