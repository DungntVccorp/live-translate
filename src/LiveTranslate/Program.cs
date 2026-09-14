namespace LiveTranslate;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Khung tạm cho tới Task 9. Tồn tại để project WinExe có entry point mà build được.
        ApplicationConfiguration.Initialize();
        MessageBox.Show("LiveTranslate chưa được nối dây. Xem Task 9 của kế hoạch.",
                        "LiveTranslate", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
