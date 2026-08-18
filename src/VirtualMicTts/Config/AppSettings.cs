using VirtualMicTts.Input;

namespace VirtualMicTts.Config;

public sealed record MonitorSettings(bool Enabled, string DeviceMatch, float Volume);

public sealed record OutputSettings(string DeviceMatch, MonitorSettings Monitor);

public sealed record TtsSettings(string Voice, int Rate, int Volume);

/// <summary>Chỉ hỗ trợ chế độ toggle: gửi phím một lần trước khi phát, một lần sau khi phát.</summary>
public sealed record RemoteHotkeySettings(bool Enabled, KeyCombo Keys, int PreDelayMs, int PostDelayMs);

public sealed record TextSettings(int MaxChars);

public sealed record AppSettings(
    KeyCombo TriggerHotkey,
    OutputSettings Output,
    TtsSettings Tts,
    RemoteHotkeySettings RemoteHotkey,
    TextSettings Text)
{
    public static AppSettings Defaults { get; } = new(
        new KeyCombo(KeyModifiers.Ctrl | KeyModifiers.Alt, VirtualKey.S),
        new OutputSettings("CABLE Input", new MonitorSettings(false, "", 0.6f)),
        new TtsSettings("Microsoft Zira Desktop", 0, 100),
        new RemoteHotkeySettings(true, new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt), 150, 250),
        new TextSettings(2000));
}
