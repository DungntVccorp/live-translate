namespace VirtualMicTts.Input;

public interface IHotkeySender
{
    void Press(KeyCombo combo);

    /// <summary>Bắn khi Windows chặn bớt sự kiện phím (thường do UIPI).</summary>
    event EventHandler<string>? Blocked;
}
