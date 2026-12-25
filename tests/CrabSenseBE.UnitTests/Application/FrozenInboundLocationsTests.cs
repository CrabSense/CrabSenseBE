using CrabSenseBE.Application.Common;

namespace CrabSenseBE.UnitTests.Application;

public sealed class FrozenInboundLocationsTests
{
    [Fact]
    public void Mixed_voucher_allocates_a_separate_location_to_each_type()
    {
        var result = FrozenInboundLocations.Resolve(
            [true, false, true], " Tủ A · Ngăn 1 ", "Tủ A · Ngăn 2", null);

        Assert.Equal("Tủ A · Ngăn 1", result.ForType(true));
        Assert.Equal("Tủ A · Ngăn 2", result.ForType(false));
    }

    [Fact]
    public void Mixed_voucher_rejects_missing_or_matching_locations()
    {
        Assert.Throws<AppException>(() =>
            FrozenInboundLocations.Resolve([true, false], "Ngăn 1", null, null));
        Assert.Throws<AppException>(() =>
            FrozenInboundLocations.Resolve([true, false], "Ngăn  1", " NGĂN 1 ", null));
        Assert.Throws<AppException>(() =>
            FrozenInboundLocations.Resolve([true, false], null, null, "Ngăn 1"));
    }

    [Fact]
    public void Single_type_accepts_legacy_location_and_leaves_other_type_empty()
    {
        var result = FrozenInboundLocations.Resolve([false], null, null, "Ngăn 2");

        Assert.Null(result.ForType(true));
        Assert.Equal("Ngăn 2", result.ForType(false));
    }
}
