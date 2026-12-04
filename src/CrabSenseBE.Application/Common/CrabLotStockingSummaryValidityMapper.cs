
using CrabSenseBE.Application.DTOs.Farm;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Maps internal stocking summary validity results
/// to the public Application response contract.
///
/// This mapper performs no authorization, persistence,
/// workflow transitions, or validity evaluation.
/// </summary>
internal static class CrabLotStockingSummaryValidityMapper
{
    internal static CrabLotStockingSummaryValidityDto Map(
        CrabLotStockingSummaryValidityResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var findings = result.Findings
            .Select(finding =>
                new CrabLotStockingSummaryFindingDto
                {
                    Code = finding.Issue.ToString(),

                    Message = finding.Message
                })
            .ToArray();

        return new CrabLotStockingSummaryValidityDto
        {
            Status = result.Status.ToString(),

            IsValid = result.IsValid,

            IsStale = result.IsStale,

            RequiresRegeneration =
                result.RequiresRegeneration,

            EvaluatedAt = result.EvaluatedAt,

            Findings = Array.AsReadOnly(findings)
        };
    }
}
