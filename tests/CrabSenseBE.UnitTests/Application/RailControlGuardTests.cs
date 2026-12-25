using CrabSenseBE.Application.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public class RailControlGuardTests
{
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void Rail_override_only_allows_linked_hardware_rails(bool railEnabled, bool linked, bool blocked)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EdgeSync:ControlDisabled"] = "true",
            ["EdgeSync:RailControlEnabled"] = railEnabled.ToString()
        }).Build();

        Assert.Equal(blocked, HardwareControlGuard.IsRailDisabled(config, linked));
        Assert.True(HardwareControlGuard.IsDisabled(config));
    }
}
