namespace MaijieController;

/// <summary>
/// 统一事件管线：日志（开发者模式记录完整帧）→ HUD → 自动化 → UI 通知。
/// 所有“行为”都由自动化规则定义，这里不再硬编码关机/白板/展台。
/// </summary>
public sealed class EventPipeline
{
    private AppConfig _config;
    private readonly LogStore _log;

    public EventPipeline(AppConfig config, LogStore log)
    {
        _config = config;
        _log = log;
    }

    public void UpdateConfig(AppConfig config) => _config = config;

    public AutomationEngine? Automation { get; set; }

    public event Action<ControllerEvent>? EventReceived;

    private bool _wasConnected;

    public void HandleStatus(EngineStatus status)
    {
        if (status.State == EngineState.Connected && !_wasConnected)
        {
            _wasConnected = true;
            Hud.Show(status.Port is null ? "中控已连接" : $"中控已连接 · {status.Port}", "\uE703");
        }
        else if (_wasConnected && status.State != EngineState.Connected)
        {
            _wasConnected = false;
            if (!App.Current.IsExiting)
            {
                Hud.Show("中控已断开", "\uE711");
            }
        }

        Automation?.HandleStatus(status);
    }

    public void Handle(ControllerEvent ev)
    {
        _log.Info(ev.Description);
        if (_config.DeveloperMode && ev.RawFrame is { Length: > 0 })
        {
            _log.Info($"[FRAME] {MjProtocol.ToHex(ev.RawFrame)}");
        }

        Hud.Show(ev.Description, Glyph(ev.Kind));

        Automation?.HandleEvent(ev);

        EventReceived?.Invoke(ev);
    }

    private static string Glyph(ControllerEventKind kind) => kind switch
    {
        ControllerEventKind.PowerOff or ControllerEventKind.PowerOffDelayed or ControllerEventKind.PowerOffDelayCancelled => "\uE7E8",
        ControllerEventKind.WhiteboardOn or ControllerEventKind.WhiteboardOff => "\uE7C3",
        ControllerEventKind.Card => "\uE8C7",
        ControllerEventKind.Camera => "\uE714",
        ControllerEventKind.StudentDesk or ControllerEventKind.TeacherMic => "\uE8F1",
        _ => "\uE946"
    };
}
