namespace ScreenshotApp.Core.Input;

/// <summary>
/// Сопоставление имён клавиш и виртуальных кодов Windows (Virtual-Key Codes).
/// </summary>
public static class HotkeyKeyNames
{
    private static readonly Dictionary<string, uint> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Backspace"] = 0x08,
        ["Tab"] = 0x09,
        ["Enter"] = 0x0D,
        ["Return"] = 0x0D,
        ["Escape"] = 0x1B,
        ["Esc"] = 0x1B,
        ["Space"] = 0x20,
        ["PageUp"] = 0x21,
        ["PageDown"] = 0x22,
        ["End"] = 0x23,
        ["Home"] = 0x24,
        ["Left"] = 0x25,
        ["Up"] = 0x26,
        ["Right"] = 0x27,
        ["Down"] = 0x28,
        ["PrintScreen"] = 0x2C,
        ["PrtSc"] = 0x2C,
        ["PrtScr"] = 0x2C,
        ["PrntScrn"] = 0x2C,
        ["Insert"] = 0x2D,
        ["Delete"] = 0x2E,
        ["Del"] = 0x2E,
        ["NumLock"] = 0x90,
        ["ScrollLock"] = 0x91,
        ["Pause"] = 0x13,
        ["OemPlus"] = 0xBB,
        ["OemMinus"] = 0xBD,
        ["OemComma"] = 0xBC,
        ["OemPeriod"] = 0xBE,
        ["OemQuestion"] = 0xBF,
        ["OemTilde"] = 0xC0,
        ["OemOpenBrackets"] = 0xDB,
        ["OemCloseBrackets"] = 0xDD,
        ["OemPipe"] = 0xDC,
        ["OemSemicolon"] = 0xBA,
        ["OemQuotes"] = 0xDE,
    };

    public static bool TryGetVirtualKey(string name, out uint virtualKey)
    {
        virtualKey = 0;

        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        if (NamedKeys.TryGetValue(name, out virtualKey))
        {
            return true;
        }

        var upper = name.ToUpperInvariant();

        if (upper.Length == 1)
        {
            var ch = upper[0];
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                virtualKey = ch;
                return true;
            }
        }

        if (upper.Length is 2 or 3 && upper[0] == 'F' && int.TryParse(upper[1..], out var fNumber) && fNumber is >= 1 and <= 24)
        {
            virtualKey = (uint)(0x70 + fNumber - 1);
            return true;
        }

        return false;
    }

    public static string GetName(uint virtualKey)
    {
        // Клавиша Print Screen показывается привычным сокращением, а не полным именем.
        if (virtualKey == 0x2C)
        {
            return "PrtSc";
        }

        foreach (var pair in NamedKeys)
        {
            if (pair.Value == virtualKey)
            {
                return pair.Key;
            }
        }

        if (virtualKey is >= (uint)'A' and <= (uint)'Z' or >= (uint)'0' and <= (uint)'9')
        {
            return ((char)virtualKey).ToString();
        }

        if (virtualKey is >= 0x70 and <= 0x87)
        {
            return $"F{virtualKey - 0x70 + 1}";
        }

        return $"0x{virtualKey:X2}";
    }
}
