using FluentAssertions;
using PsaScan.Core.Database;
using PsaScan.Core.Protocols;

namespace PsaScan.Core.Tests.Database;

public class DtcCatalogTests
{
    private static string Generic => Path.Combine(AppContext.BaseDirectory, "data", "dtc", "generic.json");

    private static ModuleDefinition Module(Dictionary<string, string> dtcs) =>
        new("m", "M", ProtocolKind.Auto, 0x752, 0x652, 500, false, "test", dtcs);

    private static Dtc D(string code) => new(code, null, 0x09, "000000");

    [Fact]
    public void Describe_ModuleSpecificWinsOverGeneric()
    {
        var catalog = DtcCatalog.Load(Generic);
        var module = Module(new() { ["P0087"] = "Module-specific text" });
        catalog.Describe(D("P0087"), module).Should().Be("Module-specific text");
        catalog.Describe(D("p0087"), module).Should().Be("Module-specific text");
    }

    [Fact]
    public void Describe_FallsBackToGeneric()
    {
        var catalog = DtcCatalog.Load(Generic);
        catalog.Describe(D("P0087"), Module(new())).Should().NotBe("No description yet").And.NotBeNullOrWhiteSpace();
        catalog.Describe(D("p0087"), Module(new())).Should().NotBe("No description yet");
    }

    [Fact]
    public void Describe_UnknownCode_ReturnsNoDescription()
    {
        var catalog = DtcCatalog.Load(Generic);
        catalog.Describe(D("U9999"), Module(new())).Should().Be("No description yet");
    }

    [Theory]
    [InlineData("P0087"), InlineData("P0093"), InlineData("P0101"), InlineData("P0102"), InlineData("P0201"),
     InlineData("P0202"), InlineData("P0203"), InlineData("P0204"), InlineData("P0234"), InlineData("P0299"),
     InlineData("P0380"), InlineData("P0401"), InlineData("P0403"), InlineData("P0420"), InlineData("P0470"),
     InlineData("P0560"), InlineData("P2002"), InlineData("P2463")]
    public void GenericFile_HasSeededCodes(string code)
    {
        DtcCatalog.Load(Generic).Describe(D(code), Module(new())).Should().NotBe("No description yet");
    }
}
