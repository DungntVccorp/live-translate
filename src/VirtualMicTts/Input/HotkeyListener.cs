using System.Runtime.InteropServices;

namespace VirtualMicTts.Input;

public sealed class HotkeyListener : IHotkeyListener
{
    private const int HotkeyId = 0xB001;
    private const int WmHotkey = 0x0312;

    // Cờ của RegisterHotKey — KHÔNG trùng giá trị với KeyModifiers, phải map tay.
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private readonly MessageWindow _window;
    private bool _registered;

    public HotkeyListener()
    {
        _window = new MessageWindow();
        _window.HotkeyPressed += (_, _) => Triggered?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Triggered;

    public bool IsRegistered => _registered;

    public bool Register(KeyCombo combo)
    {
        Unregister();

        var modifiers = ModNoRepeat;
        if (combo.Modifiers.HasFlag(KeyModifiers.Ctrl)) modifiers |= ModControl;
        if (combo.Modifiers.HasFlag(KeyModifiers.Alt)) modifiers |= ModAlt;
        if (combo.Modifiers.HasFlag(KeyModifiers.Shift)) modifiers |= ModShift;
        if (combo.Modifiers.HasFlag(KeyModifiers.Win)) modifiers |= ModWin;

        _registered = RegisterHotKey(_window.Handle, HotkeyId, modifiers, (uint)combo.Key);
        return _registered;
    }

    public void Unregister()
    {
        if (!_registered) return;
        UnregisterHotKey(_window.Handle, HotkeyId);
        _registered = false;
    }

    public void Dispose()
    {
        Unregister();
        _window.DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    /// <summary>Cửa sổ chỉ để nhận message, không hiển thị gì.</summary>
    private sealed class MessageWindow : NativeWindow
    {
        public MessageWindow() => CreateHandle(new CreateParams());

        public event EventHandler? HotkeyPressed;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey && (int)m.WParam == HotkeyId)
                HotkeyPressed?.Invoke(this, EventArgs.Empty);

            base.WndProc(ref m);
        }
    }
}
