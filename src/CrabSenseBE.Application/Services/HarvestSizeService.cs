namespace CrabSenseBE.Application.Services;

internal static class HarvestSize
{
    // Áp dụng các mốc TAS 7021-2010, bổ sung XS cho cua dưới 70 g.
    internal static string FromWeightGram(decimal grams) => grams switch
    {
        <= 0m => throw new ArgumentOutOfRangeException(nameof(grams)),
        < 70m => "XS",
        <= 100m => "S",
        <= 120m => "M",
        <= 150m => "L",
        <= 200m => "XL",
        _ => "XXL"
    };
}
