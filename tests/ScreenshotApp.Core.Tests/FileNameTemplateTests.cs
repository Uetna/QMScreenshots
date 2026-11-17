using System.IO;
using ScreenshotApp.Core.Naming;
using Xunit;

namespace ScreenshotApp.Core.Tests;

public sealed class FileNameTemplateTests
{
    private static readonly DateTimeOffset Timestamp = new(2026, 11, 5, 20, 36, 12, TimeSpan.FromHours(3));

    [Fact]
    public void Build_UsesDefaultTemplate()
    {
        var name = FileNameTemplate.Build(null, Timestamp);
        Assert.Equal("2026-11-05_20-36-12", name);
    }

    [Fact]
    public void Build_ReplacesAllDateTokens()
    {
        var name = FileNameTemplate.Build("{yyyy}{MM}{dd}_{HH}{mm}{ss}_{fff}", Timestamp);
        Assert.Equal("20261105_203612_000", name);
    }

    [Fact]
    public void Build_KeepsUnknownToken()
    {
        var name = FileNameTemplate.Build("shot_{q}_{MM}", Timestamp);
        Assert.Equal("shot_{q}_11", name);
    }

    [Fact]
    public void Sanitize_RemovesInvalidCharacters()
    {
        var sanitized = FileNameTemplate.Sanitize("a/b:c*d?e\"f<g>h|i   j");
        Assert.DoesNotContain('/', sanitized);
        Assert.DoesNotContain(':', sanitized);
        Assert.DoesNotContain('*', sanitized);
        Assert.DoesNotContain('?', sanitized);
        Assert.DoesNotContain('"', sanitized);
        Assert.DoesNotContain('<', sanitized);
        Assert.DoesNotContain('>', sanitized);
        Assert.DoesNotContain('|', sanitized);
    }

    [Fact]
    public void Sanitize_UsesFallbackForEmptyName()
    {
        Assert.Equal("screenshot", FileNameTemplate.Sanitize("   "));
    }

    [Fact]
    public void GetUniqueFilePath_AddsCounter()
    {
        using var temp = new TempDirectory();
        var first = FileNameTemplate.GetUniqueFilePath(temp.Path, "shot", ".png");
        File.WriteAllText(first, "x");

        var second = FileNameTemplate.GetUniqueFilePath(temp.Path, "shot", ".png");
        File.WriteAllText(second, "x");

        var third = FileNameTemplate.GetUniqueFilePath(temp.Path, "shot", ".png");

        Assert.EndsWith("shot.png", first);
        Assert.EndsWith("shot-1.png", second);
        Assert.EndsWith("shot-2.png", third);
    }

    [Fact]
    public void Build_DefaultTemplate_MatchesExpectedName()
    {
        var name = FileNameTemplate.Build(FileNameTemplate.DefaultTemplate, Timestamp);
        Assert.Equal("2026-11-05_20-36-12", name);
    }
}
