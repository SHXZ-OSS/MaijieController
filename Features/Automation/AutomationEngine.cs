using System.Diagnostics;

namespace MaijieController;

/// <summary>
/// 统一自动化执行器：内置规则与自定义规则在同一张表里按顺序执行。
/// 内置规则来自 <see cref="BuiltInAutomations"/>，只能启停；自定义规则来自配置。
/// </summary>
public sealed class AutomationEngine
{
    private readonly AppConfig _config;
    private readonly ControllerEngine _engine;
    private readonly LogStore _log;
    private volatile AutomationRule[] _rules = Array.Empty<AutomationRule>();
    private bool _wasConnected;

    public AutomationEngine(AppConfig config, ControllerEngine engine, LogStore log)
    {
        _config = config;
        _engine = engine;
        _log = log;
        Rebuild();
    }

    /// <summary>内置规则在前，自定义规则在后。</summary>
    public IReadOnlyList<AutomationRule> Rules => _rules;

    public void Rebuild()
    {
        var list = new List<AutomationRule>();
        list.AddRange(BuiltInAutomations.Create(_config));
        foreach (var custom in _config.Automations ?? new List<AutomationRule>())
        {
            var clone = custom.Clone();
            clone.BuiltIn = false;
            list.Add(clone);
        }
        _rules = list.ToArray();
    }

    public void SetBuiltInEnabled(string id, bool enabled)
    {
        _config.BuiltInAutomationEnabled[id] = enabled;
        Rebuild();
    }

    public void HandleStatus(EngineStatus status)
    {
        if (status.State == EngineState.Connected && !_wasConnected)
        {
            _wasConnected = true;
            RunRules(AutomationEvent.Connected, "中控已连接", null);
        }
        else if (_wasConnected && status.State != EngineState.Connected)
        {
            _wasConnected = false;
            RunRules(AutomationEvent.Disconnected, "中控已断开", null);
        }
    }

    public void HandleEvent(ControllerEvent ev)
    {
        var kind = ev.Kind switch
        {
            ControllerEventKind.PowerOff => AutomationEvent.PowerOff,
            ControllerEventKind.PowerOffDelayed => AutomationEvent.PowerOffDelayed,
            ControllerEventKind.PowerOffDelayCancelled => AutomationEvent.PowerOffDelayCancelled,
            ControllerEventKind.WhiteboardOn => AutomationEvent.WhiteboardOn,
            ControllerEventKind.WhiteboardOff => AutomationEvent.WhiteboardOff,
            ControllerEventKind.Card => AutomationEvent.Card,
            ControllerEventKind.Camera => AutomationEvent.Camera,
            ControllerEventKind.StudentDesk => AutomationEvent.StudentDesk,
            ControllerEventKind.TeacherMic => AutomationEvent.TeacherMic,
            _ => AutomationEvent.Any
        };
        RunRules(kind, ev.Description, ev);
    }

    private void RunRules(AutomationEvent kind, string description, ControllerEvent? ev)
    {
        foreach (var rule in _rules)
        {
            if (!rule.Enabled) continue;
            if (rule.Event != AutomationEvent.Any && rule.Event != kind) continue;
            if (!Matches(rule, description, ev)) continue;
            Execute(rule, description, ev);
        }
    }

    private bool Matches(AutomationRule rule, string description, ControllerEvent? ev)
    {
        if (string.IsNullOrWhiteSpace(rule.Match)) return true;
        var needle = rule.Match.Trim();
        if (description.Contains(needle, StringComparison.OrdinalIgnoreCase)) return true;

        if (ev?.Payload is CardPayload card)
        {
            return card.Card.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                   card.Type.ToString() == needle;
        }
        if (ev?.Payload is DeskPayload desk)
        {
            return desk.Desk.ToString() == needle || desk.Type.ToString() == needle;
        }
        return false;
    }

    private void Execute(AutomationRule rule, string description, ControllerEvent? ev)
    {
        string card = "";
        string type = "";
        string desk = "";
        if (ev?.Payload is CardPayload c)
        {
            card = c.Card;
            type = c.Type.ToString();
        }
        else if (ev?.Payload is DeskPayload d)
        {
            desk = d.Desk.ToString();
            type = d.Type.ToString();
        }

        try
        {
            switch (rule.Action)
            {
                case AutomationAction.RunCommand:
                    var command = Replace(rule.Command, rule, description, card, type, desk);
                    if (!string.IsNullOrWhiteSpace(command)) RunCommand(rule, command);
                    break;

                case AutomationAction.SendSerial:
                    if (!_config.DeveloperMode)
                    {
                        _log.Warn($"[Automation] {rule.Name}: 未启用开发者模式，禁止发送串口帧");
                        return;
                    }
                    var frame = MjProtocol.HexToBytes(
                        Replace(rule.Command, rule, description, card, type, desk));
                    if (frame.Length == 0)
                    {
                        _log.Warn($"[Automation] {rule.Name}: 串口帧为空或格式错误");
                        return;
                    }
                    _ = _engine.SendRawAsync(frame).ContinueWith(t =>
                    {
                        if (t.IsFaulted)
                            _log.Warn($"[Automation] {rule.Name}: 发送失败 {t.Exception?.GetBaseException().Message}");
                    });
                    break;

                case AutomationAction.ShutdownComputer:
                    _engine.RequestShutdown();
                    break;

                case AutomationAction.ShowDelayDialog:
                    if (ev?.Payload is int seconds) _engine.RequestShutdown(seconds);
                    break;

                case AutomationAction.CancelDelayDialog:
                    _engine.AbortShutdown();
                    break;

                case AutomationAction.EnableTouch:
                case AutomationAction.DisableTouch:
                    var on = rule.Action == AutomationAction.EnableTouch;
                    var result = HidTouchController.Set(on, msg => _log.Info(msg));
                    if (!result.Ok) _log.Warn(result.Message);
                    break;

            }
        }
        catch (Exception ex)
        {
            _log.Error($"[Automation] {rule.Name} 执行失败: {ex.Message}");
        }
    }

    private static string Replace(string command, AutomationRule rule, string description,
        string card, string type, string desk)
    {
        return command
            .Replace("{event}", rule.EventText)
            .Replace("{description}", description)
            .Replace("{card}", card)
            .Replace("{type}", type)
            .Replace("{desk}", desk)
            .Replace("{time}", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
            .Replace("{name}", rule.Name);
    }

    private void RunCommand(AutomationRule rule, string command)
    {
        var info = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c " + command,
            UseShellExecute = false,
            CreateNoWindow = rule.HideWindow,
            WorkingDirectory = string.IsNullOrWhiteSpace(rule.WorkingDirectory)
                ? Environment.CurrentDirectory
                : rule.WorkingDirectory
        };
        Process.Start(info);
        _log.Info($"[Automation] {rule.Name}: 执行命令 {command}");
    }

    /// <summary>仅自定义规则允许手动测试；内置规则由真实事件触发。</summary>
    public void Test(AutomationRule rule)
    {
        if (rule.BuiltIn) return;
        Execute(rule, "测试事件", null);
    }
}
