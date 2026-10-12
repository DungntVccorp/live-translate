namespace VirtualMicTts.Input;

public interface IClipboardReader
{
    /// <summary>Trả về null nếu clipboard rỗng, không phải text, hoặc không đọc được.</summary>
    NormalizedText? Read(int maxChars);
}
