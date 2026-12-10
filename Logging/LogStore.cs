using System.Collections.ObjectModel;
using System.IO;
using System.Text;

namespace MaijieController;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error
}

public sealed record LogEntry(DateTime Time, LogLevel Level, string Message)
{
    public string TimeText => Time.ToString("HH:mm:ss.fff");
    public string LevelText => Level switch
    {
        LogLevel.Debug => "DBG",
        LogLevel.Info => "INF",
        LogLevel.Warn => "WRN",
        _ => "ERR"
    };
}

/// <summary>线程安全的 UI 日志集合 + 按天文件日志。UI 线程调度由宿主注入。</summary>
public sealed class LogStore
{
    private readonly object _fileLock = new();

    public ObservableCollection<LogEntry> Entries { get; } = new();

    /// <summary>由 WinUI App 注入：把集合修改调度到 UI 线程。</summary>
    public Action<Action>? UiDispatch { get; set; }

    public static string LogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MaijieController", "logs");

    public void Debug(string message) => Add(LogLevel.Debug, message);
    public void Info(string message) => Add(LogLevel.Info, message);
    public void Warn(string message) => Add(LogLevel.Warn, message);
    public void Error(string message) => Add(LogLevel.Error, message);

    public void Add(LogLevel level, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, message);
        WriteFile(entry);

        var dispatch = UiDispatch;
        if (dispatch != null) dispatch(() => AddToUi(entry));
        else AddToUi(entry);
    }

    private void AddToUi(LogEntry entry)
    {
        Entries.Add(entry);
        while (Entries.Count > 2000) Entries.RemoveAt(0);
    }

    public void Clear()
    {
        var dispatch = UiDispatch;
        if (dispatch != null) dispatch(Entries.Clear);
        else Entries.Clear();
    }

    private void WriteFile(LogEntry entry)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var path = Path.Combine(LogDirectory, $"{DateTime.Now:yyyy-MM-dd}.log");
            var line = $"{entry.Time:yyyy-MM-dd HH:mm:ss.fff}|{entry.LevelText}|{entry.Message}{Environment.NewLine}";
            lock (_fileLock) File.AppendAllText(path, line, new UTF8Encoding(false));
        }
        catch
        {
            // 日志写盘失败不影响主流程
        }
    }
}
