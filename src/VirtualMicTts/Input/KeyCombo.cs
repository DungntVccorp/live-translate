namespace VirtualMicTts.Input;

[Flags]
public enum KeyModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>Virtual-key code của Windows. Giá trị khớp với hằng VK_* của Win32.</summary>
public enum VirtualKey
{
    None = 0,
    Space = 0x20,
    Insert = 0x2D,
    D0 = 0x30, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    A = 0x41, B, C, D, E, F, G, H, I, J, K, L, M,
    N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    LeftWin = 0x5B,
    F1 = 0x70, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    LeftShift = 0xA0,
    RightShift = 0xA1,
    LeftCtrl = 0xA2,
    RightCtrl = 0xA3,
    LeftAlt = 0xA4,
    RightAlt = 0xA5,
}

/// <summary>
/// Một tổ hợp phím. Lưu ý: "Alt" là modifier, còn "RAlt"/"LAlt" là phím chính —
/// phân biệt này là bắt buộc vì tool đích dùng riêng Alt bên phải.
/// </summary>
public sealed record KeyCombo(KeyModifiers Modifiers, VirtualKey Key)
{
    private static readonly Dictionary<string, KeyModifiers> ModifierNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["ctrl"] = KeyModifiers.Ctrl,
            ["control"] = KeyModifiers.Ctrl,
            ["alt"] = KeyModifiers.Alt,
            ["shift"] = KeyModifiers.Shift,
            ["win"] = KeyModifiers.Win,
        };

    private static readonly Dictionary<string, VirtualKey> KeyNames = BuildKeyNames();
    private static readonly Dictionary<VirtualKey, string> KeyLabels = BuildKeyLabels();

    public static bool TryParse(string? text, out KeyCombo? combo, out string? error)
    {
        combo = null;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Tổ hợp phím rỗng.";
            return false;
        }

        var parts = text.Split('+',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        var modifiers = KeyModifiers.None;
        var key = VirtualKey.None;

        foreach (var part in parts)
        {
            if (ModifierNames.TryGetValue(part, out var modifier))
            {
                modifiers |= modifier;
                continue;
            }

            if (!KeyNames.TryGetValue(part, out var parsed))
            {
                error = $"Không nhận ra phím '{part}'.";
                return false;
            }

            if (key != VirtualKey.None)
            {
                error = "Chỉ được có một phím chính trong tổ hợp.";
                return false;
            }

            key = parsed;
        }

        if (key == VirtualKey.None)
        {
            error = "Thiếu phím chính trong tổ hợp.";
            return false;
        }

        combo = new KeyCombo(modifiers, key);
        return true;
    }

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(KeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(KeyModifiers.Win)) parts.Add("Win");
        parts.Add(KeyLabels.TryGetValue(Key, out var label) ? label : Key.ToString());
        return string.Join("+", parts);
    }

    private static Dictionary<string, VirtualKey> BuildKeyNames()
    {
        var names = new Dictionary<string, VirtualKey>(StringComparer.OrdinalIgnoreCase)
        {
            ["ralt"] = VirtualKey.RightAlt,
            ["lalt"] = VirtualKey.LeftAlt,
            ["space"] = VirtualKey.Space,
            ["insert"] = VirtualKey.Insert,
            ["ins"] = VirtualKey.Insert,
        };
        for (var c = 'A'; c <= 'Z'; c++) names[c.ToString()] = (VirtualKey)c;
        for (var d = 0; d <= 9; d++) names[d.ToString()] = (VirtualKey)('0' + d);
        for (var f = 1; f <= 12; f++) names["f" + f] = (VirtualKey)(0x6F + f);
        return names;
    }

    private static Dictionary<VirtualKey, string> BuildKeyLabels()
    {
        var labels = new Dictionary<VirtualKey, string>
        {
            [VirtualKey.RightAlt] = "RAlt",
            [VirtualKey.LeftAlt] = "LAlt",
            [VirtualKey.Space] = "Space",
            [VirtualKey.Insert] = "Insert",
        };
        for (var c = 'A'; c <= 'Z'; c++) labels[(VirtualKey)c] = c.ToString();
        for (var d = 0; d <= 9; d++) labels[(VirtualKey)('0' + d)] = d.ToString();
        for (var f = 1; f <= 12; f++) labels[(VirtualKey)(0x6F + f)] = "F" + f;
        return labels;
    }
}
