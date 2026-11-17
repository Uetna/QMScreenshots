namespace ScreenshotApp.Core.Input;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>
/// Глобальная горячая клавиша: модификаторы + виртуальный код клавиши Windows.
/// </summary>
public readonly record struct HotkeyDefinition(HotkeyModifiers Modifiers, uint VirtualKey)
{
    public string DisplayText => ToString();

    public static HotkeyDefinition Parse(string text)
    {
        if (!TryParse(text, out var hotkey))
        {
            throw new FormatException($"Некорректная комбинация клавиш: \"{text}\".");
        }

        return hotkey;
    }

    public static bool TryParse(string? text, out HotkeyDefinition hotkey)
    {
        hotkey = default;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        uint virtualKey = 0;

        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= HotkeyModifiers.Control;
                    break;
                case "shift":
                    modifiers |= HotkeyModifiers.Shift;
                    break;
                case "alt":
                    modifiers |= HotkeyModifiers.Alt;
                    break;
                case "win":
                case "windows":
                    modifiers |= HotkeyModifiers.Win;
                    break;
                default:
                    if (virtualKey != 0 || !HotkeyKeyNames.TryGetVirtualKey(part, out var key))
                    {
                        return false;
                    }

                    virtualKey = key;
                    break;
            }
        }

        if (virtualKey == 0)
        {
            return false;
        }

        hotkey = new HotkeyDefinition(modifiers, virtualKey);
        return true;
    }

    public override string ToString()
    {
        var parts = new List<string>(5);

        if (Modifiers.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Win))
        {
            parts.Add("Win");
        }

        parts.Add(HotkeyKeyNames.GetName(VirtualKey));
        return string.Join("+", parts);
    }
}
