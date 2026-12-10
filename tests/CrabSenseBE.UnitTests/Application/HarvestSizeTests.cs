using CrabSenseBE.Application.Services;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public class HarvestSizeTests
{
    [Theory]
    [InlineData(69.99, "XS")]
    [InlineData(70, "S")]
    [InlineData(100, "S")]
    [InlineData(100.01, "M")]
    [InlineData(120, "M")]
    [InlineData(120.01, "L")]
    [InlineData(150, "L")]
    [InlineData(150.01, "XL")]
    [InlineData(200, "XL")]
    [InlineData(200.01, "XXL")]
    public void FromWeightGram_ClassifiesWithoutRounding(double grams, string expected)
    {
        Assert.Equal(expected, HarvestSize.FromWeightGram((decimal)grams));
    }
}
