using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public class CrabLotAreaPlanValidatorTests
{
    private static readonly Guid A = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid B = Guid.Parse("10000000-0000-0000-0000-000000000002");

    [Fact]
    public void AcceptsBalancedPlanAndLegacyRequests()
    {
        CrabLotAreaPlanValidator.Validate(null, [A], 100);
        CrabLotAreaPlanValidator.Validate([new(A, 40), new(B, 60)], [A, B], 100);
    }

    [Fact]
    public void RejectsInvalidPlans()
    {
        Assert.Throws<AppException>(() => CrabLotAreaPlanValidator.Validate([], [A], 100));
        Assert.Throws<AppException>(() => CrabLotAreaPlanValidator.Validate([new(A, 50), new(A, 50)], [A, B], 100));
        Assert.Throws<AppException>(() => CrabLotAreaPlanValidator.Validate([new(A, 100), new(B, 0)], [A, B], 100));
        Assert.Throws<AppException>(() => CrabLotAreaPlanValidator.Validate([new(A, 40), new(B, 59)], [A, B], 100));
        Assert.Throws<AppException>(() => CrabLotAreaPlanValidator.Validate([new(A, 100)], [A, B], 100));
    }
}
