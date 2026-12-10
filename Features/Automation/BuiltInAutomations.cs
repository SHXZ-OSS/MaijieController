namespace MaijieController;

/// <summary>内置自动化的固定定义。只能启停，不能编辑或删除。</summary>
public static class BuiltInAutomations
{
    public const string Shutdown = "builtin.shutdown";
    public const string DelayShutdown = "builtin.delay";
    public const string CancelDelay = "builtin.cancel-delay";
    public const string WhiteboardOn = "builtin.whiteboard-on";
    public const string WhiteboardOff = "builtin.whiteboard-off";

    public static IReadOnlyList<AutomationRule> Create(AppConfig config)
    {
        bool IsOn(string id) =>
            config.BuiltInAutomationEnabled.TryGetValue(id, out bool enabled) ? enabled : true;

        return new[]
        {
            new AutomationRule
            {
                Id = Shutdown,
                BuiltIn = true,
                Enabled = IsOn(Shutdown),
                Name = "关机码 → 关机",
                Event = AutomationEvent.PowerOff,
                Action = AutomationAction.ShutdownComputer
            },
            new AutomationRule
            {
                Id = DelayShutdown,
                BuiltIn = true,
                Enabled = IsOn(DelayShutdown),
                Name = "延时关机",
                Event = AutomationEvent.PowerOffDelayed,
                Action = AutomationAction.ShowDelayDialog
            },
            new AutomationRule
            {
                Id = CancelDelay,
                BuiltIn = true,
                Enabled = IsOn(CancelDelay),
                Name = "取消延时关机",
                Event = AutomationEvent.PowerOffDelayCancelled,
                Action = AutomationAction.CancelDelayDialog
            },
            new AutomationRule
            {
                Id = WhiteboardOn,
                BuiltIn = true,
                Enabled = IsOn(WhiteboardOn),
                Name = "白板开 → 启用触摸屏",
                Event = AutomationEvent.WhiteboardOn,
                Action = AutomationAction.EnableTouch
            },
            new AutomationRule
            {
                Id = WhiteboardOff,
                BuiltIn = true,
                Enabled = IsOn(WhiteboardOff),
                Name = "白板关 → 禁用触摸屏",
                Event = AutomationEvent.WhiteboardOff,
                Action = AutomationAction.DisableTouch
            }
        };
    }
}
