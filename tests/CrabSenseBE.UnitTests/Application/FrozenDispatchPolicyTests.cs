using CrabSenseBE.Application.Common;

namespace CrabSenseBE.UnitTests.Application;

public sealed class DispatchConfirmationTests
{
    [Theory]
    [InlineData("Manual", null)]
    [InlineData("Manual", " ")]
    [InlineData("Manual", "CRAB-0167")]
    [InlineData("Group", "CRAB-0150")]
    [InlineData("Scan", "CRAB-0167")]
    public void RejectInvalidPair(string method, string? code) =>
        Assert.Throws<AppException>(() => FrozenDispatchPolicy.CheckMethod(method, code, "CRAB-0150"));

    [Fact]
    public void MatchAndPreserveLegacyScan()
    {
        Assert.Equal("Manual", FrozenDispatchPolicy.CheckMethod("Manual", " crab-0150 ", "CRAB-0150"));
        Assert.Equal("Scan", FrozenDispatchPolicy.CheckMethod(null, null, "CRAB-0150"));
    }
}

public sealed class FrozenDispatchPolicyTests
{
    [Fact]
    public void Group_allows_new_stock_at_another_position_but_not_in_the_same_position()
    {
        var held = Crab(1) with { StorageLocation = "Tủ A · Ngăn 1" };
        var newStock = Crab(2) with { StorageLocation = "Tủ A · Ngăn 2" };
        Assert.True(FrozenDispatchPolicy.CanConfirmByLocation([held], [held, newStock]));
        Assert.False(FrozenDispatchPolicy.CanConfirmByLocation([held], [held,
            newStock with { StorageLocation = " tủ A · Ngăn  1 " }]));
        Assert.False(FrozenDispatchPolicy.CanConfirmByLocation([held], [held,
            newStock with { StorageLocation = null }]));
        Assert.False(FrozenDispatchPolicy.CanConfirmByLocation(
            [held with { StorageLocation = null }], [held]));
    }

    private static FrozenDispatchPolicy.Candidate Crab(int number, bool? softshell = true,
        bool reserved = false) => new(Guid.NewGuid(), $"FC-{number}",
            new DateTime(2026, 10, 1).AddMinutes(number), softshell, reserved);

    [Fact]
    public void Selects_seventy_as_a_group_and_thirty_by_barcode()
    {
        var october = Enumerable.Range(1, 70).Select(i => Crab(i))
            .Append(Crab(71, false)).Append(Crab(72, null)).ToArray();
        var november = Enumerable.Range(100, 50).Select(i => Crab(i)).ToArray();
        var whole = FrozenDispatchPolicy.Select(october, true, 70);
        var partial = FrozenDispatchPolicy.Select(november, true, 30);
        Assert.True(whole.WholeTypeGroup);
        Assert.False(partial.WholeTypeGroup);
        Assert.Equal(100, whole.Items.Count + partial.Items.Count);
        FrozenDispatchPolicy.ValidateConfirmation(whole.Items, true, true, [],
            whole.Items.Select(x => x.Id));
        FrozenDispatchPolicy.ValidateConfirmation(partial.Items, false, false,
            partial.Items.Select(x => x.Barcode).ToArray(), []);
    }

    [Fact]
    public void Rejects_group_if_inventory_changes_and_accepts_scanning_the_same_reservations()
    {
        var item = Crab(1);
        var ids = new[] { item.Id, Crab(2).Id };
        Assert.Throws<AppException>(() =>
            FrozenDispatchPolicy.ValidateConfirmation([item], true, true, [], ids));
        FrozenDispatchPolicy.ValidateConfirmation([item], true, false, [item.Barcode], ids);
    }

    [Fact]
    public void Rejects_duplicate_foreign_or_missing_scans_and_preserves_other_reservations()
    {
        var held = Crab(1, reserved: true);
        var item = Crab(2);
        var plan = FrozenDispatchPolicy.Select([held, item], true, 1);
        Assert.False(plan.WholeTypeGroup);
        Assert.Equal(item.Id, Assert.Single(plan.Items).Id);
        foreach (var scans in new string[][] { [], [item.Barcode, item.Barcode], [held.Barcode] })
            Assert.Throws<AppException>(() =>
                FrozenDispatchPolicy.ValidateConfirmation(plan.Items, false, false, scans, []));
    }
}
