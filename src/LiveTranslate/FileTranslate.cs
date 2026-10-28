using System.Text;
using LiveTranslate.Audio;
using LiveTranslate.Config;
using Microsoft.Win32;

namespace LiveTranslate;

/// <summary>
/// Dịch một file âm thanh sang tiếng Anh từ menu chuột phải: phát file qua đúng
/// <see cref="TranslateEngine"/> của chiều nghe, ghi bản dịch ra <c>&lt;tên&gt;.en.wav</c> và
/// <c>&lt;tên&gt;.en.txt</c> ngay cạnh file gốc.
/// </summary>
public static class FileTranslate
{
    private const string Title = "Dịch file âm thanh";
    private const string TargetLanguage = "en";
    private const string Verb = "LiveTranslate.ToEnglish";

    // Những định dạng Media Foundation đọc được sẵn trên Windows 10/11.
    private static readonly string[] Extensions = { ".wav", ".mp3", ".m4a", ".wma", ".flac", ".aac" };

    /// <remarks>ponytail: hằng ước lượng — tăng lên nếu câu cuối trong file dịch bị cụt.</remarks>
    private static readonly TimeSpan Tail = TimeSpan.FromSeconds(6);

    public static void Register()
    {
        var exe = Environment.ProcessPath!;
        foreach (var ext in Extensions)
        {
            using var verb = Registry.CurrentUser.CreateSubKey(KeyFor(ext));
            verb.SetValue("MUIVerb", "Dịch sang tiếng Anh");
            verb.SetValue("Icon", exe);
            using var command = verb.CreateSubKey("command");
            command.SetValue("", $"\"{exe}\" --file \"%1\"");
        }

        MessageBox.Show($"Đã thêm \"Dịch sang tiếng Anh\" vào menu chuột phải cho {string.Join(" ", Extensions)}.\n\n"
                      + "Windows 11: nằm trong \"Show more options\".",
                        Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public static void Unregister()
    {
        foreach (var ext in Extensions)
            Registry.CurrentUser.DeleteSubKeyTree(KeyFor(ext), throwOnMissingSubKey: false);

        MessageBox.Show("Đã gỡ khỏi menu chuột phải.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static string KeyFor(string ext) => $@"Software\Classes\SystemFileAssociations\{ext}\shell\{Verb}";

    public static void Run(string input, string settingsPath)
    {
        input = Path.GetFullPath(input);
        if (!File.Exists(input))
        {
            Warn($"Không thấy file:\n{input}");
            return;
        }

        AppSettings settings;
        try
        {
            settings = SettingsLoader.Load(settingsPath);
        }
        catch (InvalidOperationException ex)
        {
            Warn(ex.Message);
            return;
        }

        // Ngưỡng 0 + hangover vô hạn: từ tiếng đầu tiên trở đi gửi HẾT, kể cả khoảng lặng và đuôi
        // im lặng cuối file. EnergyGate chặn số 0 thì server không bao giờ chốt câu cuối.
        settings = settings with { TargetLanguageCode = TargetLanguage, GateThreshold = 0f, GateHangoverMs = int.MaxValue };

        var error = SettingsValidator.ValidateBeforeStart(settings);
        if (error is not null)
        {
            Warn(error);
            return;
        }

        var stem = Path.Combine(Path.GetDirectoryName(input)!, Path.GetFileNameWithoutExtension(input)) + "." + TargetLanguage;
        var wavPath = stem + ".wav";
        var txtPath = stem + ".txt";
        var logDirectory = Path.Combine(Path.GetDirectoryName(settingsPath) ?? ".", "logs");

        FileChunkSource source;
        try
        {
            source = new FileChunkSource(input, Tail);
        }
        catch (Exception ex)
        {
            // Media Foundation ném COMException với file hỏng hoặc định dạng nó không đọc được.
            Warn($"Không đọc được file âm thanh.\n\n{ex.Message}");
            return;
        }

        using (source)
        using (var sink = new WavFileSink(wavPath))
        using (var log = TranscriptLog.Create(logDirectory, DateTime.Now, "file_" + Path.GetFileNameWithoutExtension(input)))
        using (var cancel = new CancellationTokenSource())
        using (var icon = new NotifyIcon { Icon = SystemIcons.Application, Visible = true, ContextMenuStrip = new ContextMenuStrip() })
        using (var timer = new System.Windows.Forms.Timer { Interval = 500 })
        {
            var cancelled = false;
            var progress = new ToolStripMenuItem("Đang mở phiên…") { Enabled = false };
            icon.ContextMenuStrip.Items.Add(progress);
            icon.ContextMenuStrip.Items.Add("Huỷ", null, (_, _) => { cancelled = true; cancel.Cancel(); });

            var engine = new TranslateEngine(settings, source, sink, log, _ => { });
            var running = engine.RunAsync(cancel.Token);

            timer.Tick += (_, _) =>
            {
                if (source.Done) cancel.Cancel();
                if (running.IsCompleted)
                {
                    Application.ExitThread();
                    return;
                }

                // NotifyIcon.Text ném ArgumentException quá 63 ký tự.
                var text = $"Dịch {source.Position:mm\\:ss}/{source.Duration:mm\\:ss} {source.DeviceName}";
                icon.Text = text.Length > 63 ? text[..63] : text;
                progress.Text = text;
            };
            timer.Start();

            // Windows 11 giấu icon mới vào khu tràn (^): không báo thì người dùng tưởng không chạy.
            icon.Text = "Đang dịch sang tiếng Anh";
            icon.ShowBalloonTip(5000, Title,
                $"Đang dịch {source.DeviceName} ({source.Duration:mm\\:ss}). Chuột phải icon ở khay để huỷ.",
                ToolTipIcon.Info);
            Application.Run();
            icon.Visible = false;

            var reason = running.Exception?.GetBaseException().Message ?? engine.FailureReason;

            // Chốt header WAV và log trước khi đọc lại log để tách bản dịch.
            sink.Dispose();
            log.Dispose();
            File.WriteAllText(txtPath, TranslationText(File.ReadLines(log.Path)),
                              new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            var head = reason is not null ? $"Lỗi: {reason}\n\nPhần đã dịch được:"
                     : cancelled ? "Đã huỷ. Phần đã dịch được:"
                     : "Xong.";
            MessageBox.Show($"{head}\n{wavPath}\n{txtPath}", Title, MessageBoxButtons.OK,
                            reason is null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
    }

    /// <summary>Ghép các mẩu "DỊCH" trong transcript log thành văn bản liền.</summary>
    /// <remarks>Nối thẳng không thêm gì: API trả mẩu kèm sẵn khoảng trắng của nó, engine không trim.</remarks>
    public static string TranslationText(IEnumerable<string> logLines)
    {
        const string marker = "] DỊCH ";
        var text = new StringBuilder();
        foreach (var line in logLines)
        {
            var at = line.IndexOf(marker, StringComparison.Ordinal);
            if (at >= 0) text.Append(line, at + marker.Length, line.Length - at - marker.Length);
        }
        return text.ToString();
    }

    private static void Warn(string message) =>
        MessageBox.Show(message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
