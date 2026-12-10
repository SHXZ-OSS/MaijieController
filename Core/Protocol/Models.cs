namespace MaijieController;

public enum EngineState
{
    Stopped,
    Connecting,
    Connected,
    Reconnecting,
    Error
}

public sealed record EngineStatus(EngineState State, string Detail, string? Port = null, int Baud = 115200);

public enum ControllerEventKind
{
    PowerOff,
    PowerOffDelayed,
    PowerOffDelayCancelled,
    WhiteboardOn,
    WhiteboardOff,
    Card,
    Camera,
    StudentDesk,
    TeacherMic,
    Info
}

public sealed record ControllerEvent(ControllerEventKind Kind, string Description, DateTime Time, object? Payload = null, byte[]? RawFrame = null);

public sealed record ControlCodeInfo(
    bool IsOld,
    int Baud,
    int Parity,
    IReadOnlyDictionary<string, string> Codes)
{
    /// <summary>功能名 -> 控制码序号（新版映射区）。旧版为空。</summary>
    public IReadOnlyDictionary<string, int> Mapping { get; init; } = new Dictionary<string, int>();

    /// <summary>新版控制码区里读到的全部码（按序号）。旧版为空。</summary>
    public IReadOnlyList<string> AllCodes { get; init; } = Array.Empty<string>();
}

public sealed record RecordCodeInfo(
    int Baud,
    IReadOnlyDictionary<string, string> Codes);

public sealed record ControllerInfoSnapshot(
    string Version,
    bool? IsOld,
    int Baud,
    int Parity,
    string? Server,
    string? Mac,
    short CardCount,
    string? CardVersion,
    ControlCodeInfo? ControlCodes,
    RecordCodeInfo? RecordCodes)
{
    public string IsOldText => IsOld switch
    {
        true => "旧版中控",
        false => "新版中控",
        null => "未读取"
    };

    /// <summary>控制码区里的波特率是 0~7 的代码，不是实际 baud。</summary>
    public string BaudText => Baud switch
    {
        0 => "1200",
        1 => "2400",
        2 => "4800",
        3 => "9600",
        4 => "19200",
        5 => "38400",
        6 => "57600",
        7 => "115200",
        _ => Baud.ToString()
    };

    /// <summary>0=无校验，2=奇校验，3=偶校验。</summary>
    public string ParityText => Parity switch
    {
        0 => "无校验",
        2 => "奇校验",
        3 => "偶校验",
        _ => Parity.ToString()
    };
}

public sealed record CardRecordInfo(short Count, string Version);

public sealed record NewControlCodeEntry(string Name, string Code, int SendCount = 1);

public sealed record NewControlCodeWrite(
    int Baud,
    int Parity,
    IReadOnlyList<NewControlCodeEntry> Entries,
    IReadOnlyDictionary<string, int> Mapping);

public sealed record OldControlCodeWrite(
    int Baud,
    int Parity,
    IReadOnlyDictionary<string, string> Codes);

public sealed record RecordControlCodeWrite(
    int Baud,
    IReadOnlyDictionary<string, string> Codes);
