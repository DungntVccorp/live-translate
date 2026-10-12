using System.Text;

namespace VirtualMicTts.Config;

public static class SettingsFile
{
    public const string DefaultJson = """
    {
      "triggerHotkey": "Ctrl+Alt+S",

      "output": {
        "deviceMatch": "CABLE Input",
        "monitor": { "enabled": false, "deviceMatch": "", "volume": 0.6 }
      },

      "tts": {
        "voice": "Microsoft Zira Desktop",
        "autoVoice": true,
        "voiceByLanguage": {
          "vi": "Microsoft An",
          "en": "Microsoft Zira Desktop"
        },
        "vietnameseThreshold": 0.05,
        "rate": 0,
        "volume": 100
      },

      "remoteHotkey": {
        "enabled": true,
        "keys": "RAlt",
        "mode": "toggle",
        "preDelayMs": 150,
        "postDelayMs": 250,
        "postReleaseDelayMs": 400
      },

      "text": { "maxChars": 2000 }
    }
    """;

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "settings.json");

    public static SettingsLoadResult ReadOrCreate(string path)
    {
        if (!File.Exists(path))
        {
            try
            {
                File.WriteAllText(path, DefaultJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                return new SettingsLoadResult(AppSettings.Defaults,
                    new[] { $"Đã tạo {path} với cấu hình mặc định." }, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return new SettingsLoadResult(AppSettings.Defaults,
                    new[] { $"Không tạo được {path}: {ex.Message} — dùng cấu hình mặc định." }, null);
            }
        }

        try
        {
            return SettingsLoader.Load(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new SettingsLoadResult(AppSettings.Defaults,
                new[] { $"Không đọc được {path}: {ex.Message} — dùng cấu hình mặc định." }, null);
        }
    }
}
