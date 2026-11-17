using System.IO;
using ScreenshotApp.Core.Settings;
using Xunit;

namespace ScreenshotApp.Core.Tests;

public sealed class SettingsServiceTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsValues()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");

        var service = new SettingsService(path);
        service.Save(new AppSettings
        {
            SaveFolder = temp.Combine("shots"),
            Format = ScreenshotFormat.Jpeg,
            JpegQuality = 77,
            FileNameTemplate = "shot_{yyyyMMdd}",
            HotkeyRegion = "Ctrl+Alt+1",
            HotkeyWindow = "Ctrl+Alt+2",
            HistoryLimit = 42,
            CopyToClipboardAfterCapture = false,
            OpenEditorAfterCapture = false,
        });

        var reloaded = new SettingsService(path).Current;

        Assert.Equal(temp.Combine("shots"), reloaded.SaveFolder);
        Assert.Equal(ScreenshotFormat.Jpeg, reloaded.Format);
        Assert.Equal(77, reloaded.JpegQuality);
        Assert.Equal("shot_{yyyyMMdd}", reloaded.FileNameTemplate);
        Assert.Equal("Ctrl+Alt+1", reloaded.HotkeyRegion);
        Assert.Equal("Ctrl+Alt+2", reloaded.HotkeyWindow);
        Assert.Equal(42, reloaded.HistoryLimit);
        Assert.False(reloaded.CopyToClipboardAfterCapture);
        Assert.False(reloaded.OpenEditorAfterCapture);
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValues()
    {
        var settings = new AppSettings
        {
            SaveFolder = " ",
            JpegQuality = 500,
            HistoryLimit = 1,
            FileNameTemplate = string.Empty,
            HotkeyRegion = string.Empty,
            HotkeyWindow = string.Empty,
        }.Normalize();

        Assert.Equal(AppPaths.DefaultScreenshotFolder, settings.SaveFolder);
        Assert.Equal(100, settings.JpegQuality);
        Assert.Equal(10, settings.HistoryLimit);
        Assert.False(string.IsNullOrWhiteSpace(settings.FileNameTemplate));
        Assert.Equal("Ctrl+Shift+S", settings.HotkeyRegion);
        Assert.Equal("Ctrl+Shift+A", settings.HotkeyWindow);
    }

    [Fact]
    public void CorruptedFile_FallsBackToDefaults()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("settings.json");
        File.WriteAllText(path, "{ this is not json ");

        var settings = new SettingsService(path).Current;

        Assert.Equal(ScreenshotFormat.Png, settings.Format);
        Assert.True(settings.HistoryLimit >= 10);
    }
}
