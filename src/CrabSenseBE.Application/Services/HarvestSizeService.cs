using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public sealed record HarvestSizeThresholds(decimal SmallMinGram, decimal SmallMaxGram,
    decimal MediumMaxGram, decimal LargeMaxGram, decimal ExtraLargeMaxGram)
{
    public static HarvestSizeThresholds Default { get; } = new(70, 100, 120, 150, 200);

    internal bool IsValid() =>
        0 < SmallMinGram && SmallMinGram < SmallMaxGram && SmallMaxGram < MediumMaxGram
        && MediumMaxGram < LargeMaxGram && LargeMaxGram < ExtraLargeMaxGram
        && ExtraLargeMaxGram <= 99999999.99m
        && new[] { SmallMinGram, SmallMaxGram, MediumMaxGram, LargeMaxGram, ExtraLargeMaxGram }
            .All(value => decimal.Round(value, 2) == value);
}

public sealed record HarvestSizeConfig(int Version, Guid? VersionId,
    HarvestSizeThresholds Thresholds, DateTimeOffset? AppliedAtUtc = null);

public sealed class HarvestSizeConfiguration(IUnitOfWork uow)
{
    public const string ChangedMessage = "Bảng cỡ đã thay đổi. Hãy kiểm tra lại cỡ trước khi lưu.";

    public async Task<IReadOnlyList<HarvestSizeConfig>> HistoryAsync(Guid farmId, CancellationToken ct)
    {
        var rows = await uow.FarmHarvestSizeVersions.FindAsync(x => x.FarmId == farmId, ct);
        return rows.OrderByDescending(x => x.Version).Select(Map).ToList();
    }

    public async Task<HarvestSizeConfig> CurrentAsync(Guid farmId, CancellationToken ct)
    {
        var rows = await HistoryAsync(farmId, ct);
        return rows.FirstOrDefault() ?? new(0, null, HarvestSizeThresholds.Default);
    }

    internal static void VerifyVersion(HarvestSizeConfig config, int? expected)
    {
        // Phiên bản mặc định hỗ trợ thiết bị cũ cho tới khi farm tùy chỉnh.
        if ((expected ?? 0) != config.Version)
            throw AppException.Conflict(ChangedMessage);
    }

    public async Task<HarvestSizeConfig> ApplyAsync(Guid farmId, Guid userId, int expectedVersion,
        HarvestSizeThresholds thresholds, CancellationToken ct)
    {
        if (!thresholds.IsValid())
            throw AppException.BadRequest("Nhập năm mốc tăng dần, lớn hơn 0 và tối đa hai chữ số thập phân.");

        var current = await CurrentAsync(farmId, ct);
        VerifyVersion(current, expectedVersion);
        var version = new FarmHarvestSizeVersion
        {
            FarmId = farmId,
            Version = current.Version + 1,
            SmallMinGram = thresholds.SmallMinGram,
            SmallMaxGram = thresholds.SmallMaxGram,
            MediumMaxGram = thresholds.MediumMaxGram,
            LargeMaxGram = thresholds.LargeMaxGram,
            ExtraLargeMaxGram = thresholds.ExtraLargeMaxGram,
            AppliedAtUtc = DateTimeOffset.UtcNow,
            AppliedByUserId = userId
        };
        await uow.FarmHarvestSizeVersions.AddAsync(version, ct);
        await uow.SaveChangesAsync(ct);
        return Map(version);
    }

    private static HarvestSizeConfig Map(FarmHarvestSizeVersion row) =>
        new(row.Version, row.Id, new(row.SmallMinGram, row.SmallMaxGram, row.MediumMaxGram,
            row.LargeMaxGram, row.ExtraLargeMaxGram), row.AppliedAtUtc);
}

internal static class HarvestSize
{
    internal static string FromWeightGram(decimal grams, HarvestSizeThresholds? thresholds = null)
    {
        var limits = thresholds ?? HarvestSizeThresholds.Default;
        return grams switch
        {
            <= 0m => throw new ArgumentOutOfRangeException(nameof(grams)),
            _ when grams < limits.SmallMinGram => "XS",
            _ when grams <= limits.SmallMaxGram => "S",
            _ when grams <= limits.MediumMaxGram => "M",
            _ when grams <= limits.LargeMaxGram => "L",
            _ when grams <= limits.ExtraLargeMaxGram => "XL",
            _ => "XXL"
        };
    }
}
