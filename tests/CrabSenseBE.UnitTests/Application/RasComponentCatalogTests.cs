using CrabSenseBE.Domain;
using FluentAssertions;

namespace CrabSenseBE.UnitTests.Application;

public class RasComponentCatalogTests
{
    [Theory]
    [InlineData("drum", RasComponentCatalog.Filter)]
    [InlineData("skimmer", RasComponentCatalog.Skimmer)]
    [InlineData("bio", RasComponentCatalog.Biofilter)]
    [InlineData("crab_boxes", RasComponentCatalog.Culture)]
    [InlineData("settling", RasComponentCatalog.SettlingTank)]
    [InlineData("source", RasComponentCatalog.SourceTank)]
    [InlineData("waste_pit", RasComponentCatalog.WastePit)]
    [InlineData("uv", RasComponentCatalog.Uv)]
    public void TypeFromCode_MapsKnownCodes(string code, string expected)
        => RasComponentCatalog.TypeFromCode(code).Should().Be(expected);

    [Fact]
    public void SimulationTemplate_HasClosedLoopAndSeparateDrain()
    {
        var template = RasComponentCatalog.SimulationTemplate;
        template.Nodes.Should().HaveCount(8);
        template.Nodes.Count(n => n.Capacity == 200).Should().Be(5);
        template.Flows.Select(f => $"{f.From}>{f.To}").Should().Equal(
            "source>crab_boxes", "crab_boxes>drum", "drum>bio", "bio>skimmer",
            "skimmer>settling", "settling>sand_coral_200", "sand_coral_200>source", "drum>waste_pit");
        template.Nodes.Single(n => n.Code == "crab_boxes").Equipment.Should().HaveCount(6);
        template.Nodes.Single(n => n.Code == "bio").Equipment.Single().Type.Should().Be("AIR_PUMP");
        template.Nodes.Where(n => n.Equipment.Any(e => e.SpeedLevels == 5)).Select(n => n.Code)
            .Should().Equal("source", "settling");
    }
}
