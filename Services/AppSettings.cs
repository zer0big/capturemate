using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CaptureMate.Services;

public enum CaptureMode
{
    Region,
    FullScreen,
    ActiveWindow,
    Scroll,
    Pin,
    ColorPicker,
    Ocr
}

public sealed class AppSettings
{
    public string SaveFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "CaptureMate");

    /// <summary>"png" or "jpg"</summary>
    public string ImageFormat { get; set; } = "png";
    public int JpegQuality { get; set; } = 92;

    public bool OpenEditor { get; set; } = true;
    public bool CopyToClipboard { get; set; } = true;
    public bool AutoSave { get; set; } = false;
    public bool IncludeCursor { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public int DelaySeconds { get; set; } = 0;

    public Dictionary<string, string> Hotkeys { get; set; } = DefaultHotkeys();

    public static Dictionary<string, string> DefaultHotkeys() => new()
    {
        [nameof(CaptureMode.Region)] = "PrintScreen",
        [nameof(CaptureMode.FullScreen)] = "Ctrl+PrintScreen",
        [nameof(CaptureMode.ActiveWindow)] = "Alt+PrintScreen",
        [nameof(CaptureMode.Scroll)] = "Shift+PrintScreen",
        [nameof(CaptureMode.Pin)] = "Ctrl+Shift+PrintScreen",
        [nameof(CaptureMode.ColorPicker)] = "Ctrl+Alt+PrintScreen",
        [nameof(CaptureMode.Ocr)] = "Ctrl+Alt+T",
    };

    [JsonIgnore]
    public static string ConfigDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CaptureMate");

    static string ConfigPath => Path.Combine(ConfigDir, "settings.json");

    public string HotkeyOf(CaptureMode mode) =>
        Hotkeys.TryGetValue(mode.ToString(), out var g) ? g : "";

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(ConfigPath));
                if (s != null)
                {
                    foreach (var kv in DefaultHotkeys())
                        s.Hotkeys.TryAdd(kv.Key, kv.Value);
                    return s;
                }
            }
        }
        catch { /* fall back to defaults */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            File.WriteAllText(ConfigPath,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* ignore */ }
    }
}
