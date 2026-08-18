namespace VirtualMicTts.Core;

public enum NotifyLevel { Info, Warning, Error }

/// <summary>Kênh báo cho người dùng. TrayApp hiện balloon; test chỉ ghi lại.</summary>
public interface IUserNotifier
{
    void Notify(NotifyLevel level, string message);
}
