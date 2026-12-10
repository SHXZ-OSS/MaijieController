using System.IO;
using System.Text.Json;

namespace MaijieController;

/// <summary>应用配置，存 %APPDATA%\MaijieController\config.json。</summary>
public sealed class AppConfig
{
    public string Port { get; set; } = "";
    public int BaudRate { get; set; } = 115200;
    public bool AutoConnect { get; set; } = true;

    /// <summary>内置自动化的启停状态，key = 内置 Id。</summary>
    public Dictionary<string, bool> BuiltInAutomationEnabled { get; set; } = new();

    public bool AutoStart { get; set; }
    public bool AlwaysOnTop { get; set; }
    public bool StartMinimized { get; set; } = true;

    /// <summary>开发者模式：开放控制码/原始存储/原始帧，并允许自动化发送串口帧。</summary>
    public bool DeveloperMode { get; set; }

    /// <summary>自定义自动化：收到事件后执行命令（开发者模式下可发送串口帧）。</summary>
    public List<AutomationRule> Automations { get; set; } = new();

    public double WindowWidth { get; set; } = 1080;
    public double WindowHeight { get; set; } = 760;

    private static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MaijieController");

    private static string FilePath => Path.Combine(Dir, "config.json");

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath)) ?? new AppConfig();
            }
        }
        catch
        {
            // 配置损坏时回退默认值，不阻塞启动
        }
        return new AppConfig();
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public AppConfig Clone() => (AppConfig)MemberwiseClone();

    public void CopyFrom(AppConfig other)
    {
        Port = other.Port;
        BaudRate = other.BaudRate;
        AutoConnect = other.AutoConnect;
        BuiltInAutomationEnabled = new Dictionary<string, bool>(
            other.BuiltInAutomationEnabled ?? new Dictionary<string, bool>());
        AutoStart = other.AutoStart;
        AlwaysOnTop = other.AlwaysOnTop;
        StartMinimized = other.StartMinimized;
        DeveloperMode = other.DeveloperMode;
        Automations = (other.Automations ?? new List<AutomationRule>())
            .Select(a => a.Clone())
            .ToList();
        WindowWidth = other.WindowWidth;
        WindowHeight = other.WindowHeight;
    }
}
