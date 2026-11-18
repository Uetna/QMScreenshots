using ScreenshotApp.Core.Input;
using Xunit;

namespace ScreenshotApp.Core.Tests;

public sealed class HotkeyDefinitionTests
{
    [Theory]
    [InlineData("Ctrl+Shift+S", HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x53u)]
    [InlineData("ctrl + shift + s", HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x53u)]
    [InlineData("Alt+F12", HotkeyModifiers.Alt, 0x7Bu)]
    [InlineData("Win+Shift+A", HotkeyModifiers.Win | HotkeyModifiers.Shift, 0x41u)]
    [InlineData("PrintScreen", HotkeyModifiers.None, 0x2Cu)]
    [InlineData("PrtSc", HotkeyModifiers.None, 0x2Cu)]
    [InlineData("PrtScr", HotkeyModifiers.None, 0x2Cu)]
    [InlineData("Ctrl+Alt+1", HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x31u)]
    public void TryParse_ParsesValidCombinations(string text, HotkeyModifiers modifiers, uint virtualKey)
    {
        Assert.True(HotkeyDefinition.TryParse(text, out var hotkey));
        Assert.Equal(modifiers, hotkey.Modifiers);
        Assert.Equal(virtualKey, hotkey.VirtualKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Shift+")]
    [InlineData("Ctrl+Shift+UnknownKey")]
    [InlineData("Ctrl+S+A")]
    public void TryParse_RejectsInvalidCombinations(string text)
    {
        Assert.False(HotkeyDefinition.TryParse(text, out _));
    }

    [Fact]
    public void ToString_ProducesNormalizedText()
    {
        Assert.True(HotkeyDefinition.TryParse("ctrl+shift+s", out var hotkey));
        Assert.Equal("Ctrl+Shift+S", hotkey.ToString());
    }

    [Fact]
    public void PrintScreen_IsDisplayedAsPrtSc()
    {
        var hotkey = new HotkeyDefinition(HotkeyModifiers.None, 0x2C);

        Assert.Equal("PrtSc", hotkey.ToString());
        Assert.True(HotkeyDefinition.TryParse(hotkey.ToString(), out var parsed));
        Assert.Equal(hotkey, parsed);
    }

    [Fact]
    public void KeyNames_RoundTripFunctionKeys()
    {
        Assert.True(HotkeyKeyNames.TryGetVirtualKey("F5", out var key));
        Assert.Equal("F5", HotkeyKeyNames.GetName(key));
    }

    [Fact]
    public void Parse_ThrowsForInvalidText()
    {
        Assert.Throws<FormatException>(() => HotkeyDefinition.Parse("не хоткей"));
    }
}
