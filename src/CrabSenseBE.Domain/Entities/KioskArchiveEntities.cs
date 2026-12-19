using CrabSenseBE.Domain.Common;

namespace CrabSenseBE.Domain.Entities;

public sealed class KioskArchivePolicy : BaseEntity
{
    public bool Enabled { get; set; }
    public bool IncludeSensors { get; set; } = true;
    public bool IncludeUps { get; set; } = true;
    public bool IncludeWaterBench { get; set; }
    public int IntervalMinutes { get; set; } = 60;
    public int MaxFileMiB { get; set; } = 8;
    public int KeepLocalDays { get; set; } = 7;
    public Guid Version { get; set; }
    public Guid? AppliedVersion { get; set; }
    public DateTime? AppliedAt { get; set; }
    public Guid? RequestedSealId { get; set; }
    public int? PendingFiles { get; set; }
    public long? QueuedSamples { get; set; }
    public long? LocalFreeBytes { get; set; }
    public DateTime? OldestSampleAt { get; set; }
    public DateTime? LastUploadAt { get; set; }
    public DateTime? LastReportAt { get; set; }
    public Guid? FailedVersion { get; set; }
    public string? LastApplyError { get; set; }
    public DateTime? LastApplyErrorAt { get; set; }
}

public sealed class KioskHdf5File : BaseEntity
{
    public Guid FileId { get; set; }
    public Guid KioskId { get; set; }
    public Guid FarmingAreaId { get; set; }
    public string KioskCode { get; set; } = "";
    public string ObjectName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long FileSizeBytes { get; set; }
    public DateTime FromUtc { get; set; }
    public DateTime ToUtc { get; set; }
    public int SampleCount { get; set; }
    public int? SourceMask { get; set; }
    public DateTime? SourceScanAttemptedAt { get; set; }
    public string? DriveStorageKey { get; set; }
    public DateTime? BackupAttemptedAt { get; set; }
    public DateTime? BackedUpAt { get; set; }
    public bool BackupFailed { get; set; }
}
