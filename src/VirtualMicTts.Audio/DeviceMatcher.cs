namespace VirtualMicTts.Audio;

public static class DeviceMatcher
{
    /// <summary>
    /// Khớp theo tên chứ không theo chỉ số: chỉ số thiết bị thay đổi mỗi khi cắm/rút USB.
    /// </summary>
    /// <returns>Chỉ số thiết bị đầu tiên khớp, hoặc -1.</returns>
    public static int FindIndex(IReadOnlyList<string> friendlyNames, string? match)
    {
        if (string.IsNullOrWhiteSpace(match)) return -1;

        for (var i = 0; i < friendlyNames.Count; i++)
        {
            if (friendlyNames[i].Contains(match, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }
}
