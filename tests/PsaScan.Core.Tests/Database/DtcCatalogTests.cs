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

    private static string Folder => Path.Combine(AppContext.BaseDirectory, "data", "dtc");

    [Fact]
    public void LoadFolder_ReadsEveryFile_GenericFirst()
    {
        var catalog = DtcCatalog.LoadFolder(Folder);
        catalog.Count.Should().BeGreaterThan(600);
        // generic.json's own wording wins over the larger lists
        catalog.Describe(D("P0087"), Module(new())).Should().Be("Fuel rail pressure too low");
        catalog.Describe(D("P0335"), Module(new())).Should().Contain("Crankshaft");
        catalog.Describe(D("U0121"), Module(new())).Should().Contain("ABS");
        catalog.Describe(D("C0035"), Module(new())).Should().Contain("wheel speed");
    }

    [Fact]
    public void LoadFolder_AcceptsPlainAndWrappedFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "psa-dtc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "generic.json"), "{\"P0001\":\"From generic\"}");
            File.WriteAllText(Path.Combine(dir, "a-more.json"), "{\"source\":\"test\",\"codes\":{\"P0001\":\"Loses\",\"P0002\":\"From more\"}}");
            var catalog = DtcCatalog.LoadFolder(dir);
            catalog.Describe(D("P0001"), Module(new())).Should().Be("From generic");
            catalog.Describe(D("p0002"), Module(new())).Should().Be("From more");
            catalog.Count.Should().Be(2);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void LoadFolder_BadJson_NamesTheFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "psa-dtc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "broken.json"), "{ nope");
            var act = () => DtcCatalog.LoadFolder(dir);
            act.Should().Throw<DatabaseException>().WithMessage("*broken.json*");
        }
        finally { Directory.Delete(dir, true); }
    }
}
