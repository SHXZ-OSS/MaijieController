namespace MaijieController;

public enum AutomationEvent
{
    Any,
    PowerOff,
    PowerOffDelayed,
    PowerOffDelayCancelled,
    WhiteboardOn,
    WhiteboardOff,
    Card,
    Camera,
    StudentDesk,
    TeacherMic,
    Connected,
    Disconnected
}

public enum AutomationAction
{
    RunCommand,
    SendSerial,
    ShutdownComputer,
    ShowDelayDialog,
    CancelDelayDialog,
    EnableTouch,
    DisableTouch,
}

public sealed class AutomationRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool BuiltIn { get; set; }
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = "";
    public AutomationEvent Event { get; set; } = AutomationEvent.Any;
    public string Match { get; set; } = "";
    public AutomationAction Action { get; set; } = AutomationAction.RunCommand;
    public string Command { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public bool HideWindow { get; set; } = true;

    public bool IsCustom => !BuiltIn;

    public string Glyph => Action switch
    {
        AutomationAction.RunCommand => "",
        AutomationAction.SendSerial => "",
        AutomationAction.ShutdownComputer => "",
        AutomationAction.ShowDelayDialog => "",
        AutomationAction.CancelDelayDialog => "",
        AutomationAction.EnableTouch => "",
        AutomationAction.DisableTouch => "",
        _ => ""
    };

    public string EventText => Event switch
    {
        AutomationEvent.Any => "任意事件",
        AutomationEvent.PowerOff => "关机码",
        AutomationEvent.PowerOffDelayed => "延时关机",
        AutomationEvent.PowerOffDelayCancelled => "取消延时关机",
        AutomationEvent.WhiteboardOn => "白板开",
        AutomationEvent.WhiteboardOff => "白板关",
        AutomationEvent.Card => "刷卡",
        AutomationEvent.Camera => "摄像头",
        AutomationEvent.StudentDesk => "学生桌",
        AutomationEvent.TeacherMic => "教师麦",
        AutomationEvent.Connected => "中控已连接",
        AutomationEvent.Disconnected => "中控断开",
        _ => Event.ToString()
    };

    public string ActionText => Action switch
    {
        AutomationAction.RunCommand => "运行命令",
        AutomationAction.SendSerial => "发送串口帧",
        AutomationAction.ShutdownComputer => "关机电脑",
        AutomationAction.ShowDelayDialog => "延时关机倒计时",
        AutomationAction.CancelDelayDialog => "取消延时关机",
        AutomationAction.EnableTouch => "启用触摸屏",
        AutomationAction.DisableTouch => "禁用触摸屏",
        _ => Action.ToString()
    };

    public AutomationRule Clone() => (AutomationRule)MemberwiseClone();
}
