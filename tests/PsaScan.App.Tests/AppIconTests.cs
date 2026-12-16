using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using PsaScan.App.Views;

namespace PsaScan.App.Tests;

public class AppIconTests
{
    private static readonly Uri IconUri = new("avares://PsaScan/Assets/psascan.ico");

    [AvaloniaFact]
    public void Icon_is_bundled_with_every_size_from_16_to_256()
    {
        AssetLoader.Exists(IconUri).Should().BeTrue();
        using var stream = AssetLoader.Open(IconUri);
        using var reader = new BinaryReader(stream);
        reader.ReadUInt16().Should().Be(0);  // reserved
        reader.ReadUInt16().Should().Be(1);  // type: icon
        var count = reader.ReadUInt16();
        var sizes = new List<int>();
        for (var i = 0; i < count; i++)
        {
            var width = reader.ReadByte();
            sizes.Add(width == 0 ? 256 : width);
            reader.ReadBytes(15);
        }
        sizes.Should().Contain(new[] { 16, 24, 32, 48, 256 });
    }

    [AvaloniaFact]
    public void Every_window_shows_the_app_icon()
    {
        Window[] windows =
        {
            new MainWindow(TestShell.Build()),
            new ConfirmDialog("Test", ConfirmDialog.Kind.YesNo),
            new RecordingNameDialog("Test"),
            new AddReadingsDialog(),
        };
        foreach (var window in windows)
            window.Icon.Should().NotBeNull(because: $"{window.GetType().Name} should carry the PSA Scan icon");
    }
}
