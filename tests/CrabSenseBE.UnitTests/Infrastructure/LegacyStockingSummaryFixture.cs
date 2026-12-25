using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.UnitTests.Infrastructure;

/// <summary>Seeds historical records for read, review and closure tests.</summary>
internal static class LegacyStockingSummaryFixture
{
    internal static async Task<CrabLotStockingSummary> SeedDraftAsync(
        AppDbContext db, Guid lotId, Guid staffId, CancellationToken ct)
    {
        var lot = await db.Set<CrabLot>().SingleAsync(row => row.Id == lotId, ct);
        var assignment = await db.Set<CrabLotStockingAssignment>().SingleAsync(
            row => row.CrabLotId == lotId && row.AssignedStaffUserId == staffId, ct);
        var revisions = await db.Set<CrabLotStockingSummary>()
            .Where(row => row.CrabLotId == lotId).ToListAsync(ct);
        var source = await new CrabLotStockingSummarySourceResolver(new UnitOfWork(db))
            .ResolveAsync(lot, assignment, ct);
        var snapshot = CrabLotStockingSummaryFingerprint.CreateSnapshot(source);
        var now = DateTime.UtcNow;
        var summary = revisions.SingleOrDefault(row => row.Status == CrabLotStockingSummaryStatuses.Draft);
        if (summary is null)
        {
            summary = new CrabLotStockingSummary
            {
                CrabLotId = lotId,
                StockingAssignmentId = assignment.Id,
                FarmingAreaId = assignment.FarmingAreaId,
                ResponsibleManagerId = assignment.AssignedByUserId,
                Revision = revisions.Select(row => row.Revision).DefaultIfEmpty(0).Max() + 1,
                Status = CrabLotStockingSummaryStatuses.Draft,
                CreatedAt = now
            };
            db.Add(summary);
        }
        else
        {
            summary.ConcurrencyVersion++;
            summary.UpdatedAt = now;
        }

        summary.GeneratedByUserId = staffId;
        summary.GeneratedAt = now;
        summary.RegisteredCount = source.RegisteredQuantity;
        summary.BoxCount = snapshot.DistinctInitialBoxCount;
        summary.TotalInitialWeightGram = snapshot.Measurements.TotalInitialWeightGram;
        summary.SnapshotJson = CrabLotStockingSummaryFingerprint.SerializeSnapshot(snapshot);
        summary.SourceFingerprint = CrabLotStockingSummaryFingerprint.ComputeFingerprint(snapshot.Source);
        summary.InvalidatedAt = null;
        summary.Notes = "Legacy summary fixture";
        await db.SaveChangesAsync(ct);
        return summary;
    }

    internal static async Task<CrabLotStockingSummaryWorkflowResultDto> SeedSubmittedAsync(
        AppDbContext db, Guid summaryId, CancellationToken ct)
    {
        var summary = await db.Set<CrabLotStockingSummary>().SingleAsync(row => row.Id == summaryId, ct);
        var lot = await db.Set<CrabLot>().SingleAsync(row => row.Id == summary.CrabLotId, ct);
        var assignments = await db.Set<CrabLotStockingAssignment>()
            .Where(row => row.CrabLotId == lot.Id).ToListAsync(ct);
        var anchor = assignments.Single(row => row.Id == summary.StockingAssignmentId);
        var now = DateTime.UtcNow;
        summary.Status = CrabLotStockingSummaryStatuses.Submitted;
        summary.SubmittedAt = now;
        summary.SubmittedByUserId = anchor.AssignedStaffUserId;
        summary.UpdatedAt = now;
        summary.ConcurrencyVersion++;
        lot.Status = CrabLotStatuses.PendingApproval;
        lot.ConcurrencyVersion++;
        lot.UpdatedAt = now;
        foreach (var assignment in assignments)
        {
            db.Entry(assignment).Property(row => row.Status).CurrentValue =
                CrabLotStockingAssignmentStatus.SummarySubmitted;
            db.Entry(assignment).Property(row => row.ConcurrencyVersion).CurrentValue =
                assignment.ConcurrencyVersion + 1;
            db.Entry(assignment).Property(row => row.UpdatedAt).CurrentValue = now;
        }
        await db.SaveChangesAsync(ct);
        return new CrabLotStockingSummaryWorkflowResultDto
        {
            CrabLotId = lot.Id,
            StockingAssignmentId = anchor.Id,
            SummaryId = summary.Id,
            Revision = summary.Revision,
            SummaryStatus = summary.Status,
            LotStatus = lot.Status,
            AssignmentStatus = anchor.Status.ToString(),
            StockedAt = lot.StockedAt,
            ClosedAt = lot.ClosedAt,
            LotConcurrencyVersion = lot.ConcurrencyVersion,
            AssignmentConcurrencyVersion = anchor.ConcurrencyVersion,
            SummaryConcurrencyVersion = summary.ConcurrencyVersion,
            SubmittedByUserId = summary.SubmittedByUserId,
            SubmittedAt = summary.SubmittedAt,
            UpdatedAt = summary.UpdatedAt
        };
    }
}
