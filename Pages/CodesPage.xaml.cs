using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MaijieController.Pages;

public sealed partial class CodesPage : Page
{
    private static readonly string[] NewBaseNames = { "开机", "关机", "VGA1", "HDMI1", "HDMI2" };
    private static readonly string[] MapNames = { "PC", "视频展台", "VGA", "HDMI", "TV", "AirPlay" };
    private static readonly string[] OldNames = { "TV", "AirPlay", "VGA", "HDMI", "视频展台", "PC", "开机", "关机" };
    private static readonly string[] RecordNames = { "end", "suspend", "start", "continue" };

    private readonly ControllerEngine _engine;
    private readonly LogStore _logs;
    private readonly List<(string Name, TextBox Box)> _newRows = new();
    private readonly Dictionary<string, TextBox> _oldBoxes = new();
    private readonly Dictionary<string, TextBox> _recordBoxes = new();
    private readonly Dictionary<string, ComboBox> _mappingBoxes = new();

    public CodesPage()
    {
        InitializeComponent();
        _engine = App.Current.Engine;
        _logs = App.Current.Logs;
        _engine.StatusChanged += OnStatus;
        if (_engine.LastStatus is { } status) SetConnected(status.State == EngineState.Connected);

        foreach (var name in MapNames) _mappingBoxes[name] = AddMappingRow(name);
        RebuildNewRows(NewBaseNames.Select(n => (n, "")).ToList());
        foreach (var name in OldNames) _oldBoxes[name] = AddRow(OldRows, name);
        foreach (var name in RecordNames) _recordBoxes[name] = AddRow(RecordRows, name);
    }

    private void OnStatus(EngineStatus status)
    {
        DispatcherQueue.TryEnqueue(() => SetConnected(status.State == EngineState.Connected));
    }

    private void SetConnected(bool connected)
    {
        ReadAllButton.IsEnabled = connected;
        WriteNewButton.IsEnabled = connected;
        WriteOldButton.IsEnabled = connected;
        WriteRecordButton.IsEnabled = connected;
    }

    private TextBox AddRow(Panel panel, string label, string value = "")
    {
        var grid = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);
        var box = new TextBox
        {
            Text = value,
            FontFamily = new FontFamily("Consolas")
        };
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);
        panel.Children.Add(grid);
        return box;
    }

    private ComboBox AddMappingRow(string name)
    {
        var grid = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        var text = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);
        var combo = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        Grid.SetColumn(combo, 1);
        grid.Children.Add(combo);
        MappingRows.Children.Add(grid);
        return combo;
    }

    private void RebuildNewRows(IReadOnlyList<(string Name, string Code)> entries)
    {
        NewRows.Children.Clear();
        _newRows.Clear();
        foreach (var entry in entries)
        {
            var box = AddRow(NewRows, entry.Name, entry.Code);
            _newRows.Add((entry.Name, box));
        }

        var names = _newRows.Select(r => r.Name).ToList();
        foreach (var combo in _mappingBoxes.Values)
        {
            int selected = combo.SelectedIndex;
            combo.Items.Clear();
            foreach (var name in names) combo.Items.Add(name);
            if (selected >= 0 && selected < combo.Items.Count) combo.SelectedIndex = selected;
        }
    }

    private async void ReadAll_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        SetStatus("读取中…", "正在读取控制码和录播码", InfoBarSeverity.Informational);
        try
        {
            var control = await _engine.ReadControlCodesAsync();
            var record = await _engine.ReadRecordCodesAsync();
            if (control is not null)
            {
                NewBaudBox.Text = control.Baud.ToString();
                NewParityBox.Text = control.Parity.ToString();
                OldBaudBox.Text = control.Baud.ToString();
                OldParityBox.Text = control.Parity.ToString();

                if (control.IsOld)
                {
                    RebuildNewRows(NewBaseNames.Select(n => (n, "")).ToList());
                }
                else
                {
                    var entries = new List<(string Name, string Code)>();
                    for (int i = 0; i < control.AllCodes.Count; i++)
                    {
                        string name = i < NewBaseNames.Length ? NewBaseNames[i] : $"控制码{i}";
                        entries.Add((name, control.AllCodes[i]));
                    }
                    if (entries.Count == 0) entries.AddRange(NewBaseNames.Select(n => (n, "")));
                    RebuildNewRows(entries);

                    foreach (var mapName in MapNames)
                    {
                        if (control.Mapping.TryGetValue(mapName, out int index) &&
                            _mappingBoxes.TryGetValue(mapName, out var combo) &&
                            index >= 0 && index < combo.Items.Count)
                        {
                            combo.SelectedIndex = index;
                        }
                    }
                }

                foreach (var (name, box) in _oldBoxes)
                {
                    if (control.Codes.TryGetValue(name, out var code)) box.Text = code;
                }
            }

            if (record is not null)
            {
                RecordBaudBox.Text = record.Baud.ToString();
                foreach (var (name, box) in _recordBoxes)
                {
                    if (record.Codes.TryGetValue(name, out var code)) box.Text = code;
                }
            }

            SetStatus("读取完成", "控制码已更新", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            SetStatus("读取失败", ex.Message, InfoBarSeverity.Error);
            _logs.Warn("读取控制码失败: " + ex.Message);
        }
    }

    private async void WriteNew_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseNumber(NewBaudBox.Text, out int baud) ||
            !TryParseNumber(NewParityBox.Text, out int parity))
        {
            SetStatus("参数错误", "波特率/校验位不是有效数字", InfoBarSeverity.Error);
            return;
        }

        var entries = new List<NewControlCodeEntry>();
        foreach (var (name, box) in _newRows)
        {
            if (!IsHex(box.Text))
            {
                SetStatus("格式错误", $"{name} 的控制码不是有效十六进制", InfoBarSeverity.Error);
                return;
            }
            entries.Add(new NewControlCodeEntry(name, box.Text.Trim().Replace(" ", ""), name == "关机" ? 2 : 1));
        }

        var mapping = new Dictionary<string, int>();
        foreach (var mapName in MapNames)
        {
            if (_mappingBoxes.TryGetValue(mapName, out var combo) && combo.SelectedIndex >= 0)
            {
                mapping[mapName] = combo.SelectedIndex;
            }
        }

        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        SetStatus("写入中…", "正在写入新版控制码和映射", InfoBarSeverity.Informational);
        try
        {
            var ok = await _engine.WriteNewControlCodesAsync(new NewControlCodeWrite(baud, parity, entries, mapping));
            SetStatus(ok ? "写入完成" : "写入失败", ok ? "新版控制码已写入" : "详见日志",
                ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        }
        catch (Exception ex)
        {
            SetStatus("写入失败", ex.Message, InfoBarSeverity.Error);
            _logs.Error("写入新版控制码失败: " + ex.Message);
        }
    }

    private async void WriteOld_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseNumber(OldBaudBox.Text, out int baud) ||
            !TryParseNumber(OldParityBox.Text, out int parity))
        {
            SetStatus("参数错误", "波特率/校验位不是有效数字", InfoBarSeverity.Error);
            return;
        }

        var codes = new Dictionary<string, string>();
        foreach (var (name, box) in _oldBoxes)
        {
            if (!IsHex(box.Text))
            {
                SetStatus("格式错误", $"{name} 的控制码不是有效十六进制", InfoBarSeverity.Error);
                return;
            }
            codes[name] = box.Text.Trim().Replace(" ", "");
        }

        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        SetStatus("写入中…", "正在写入旧版控制码", InfoBarSeverity.Informational);
        try
        {
            var ok = await _engine.WriteOldControlCodesAsync(new OldControlCodeWrite(baud, parity, codes));
            SetStatus(ok ? "写入完成" : "写入失败", ok ? "旧版控制码已写入" : "详见日志",
                ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        }
        catch (Exception ex)
        {
            SetStatus("写入失败", ex.Message, InfoBarSeverity.Error);
            _logs.Error("写入旧版控制码失败: " + ex.Message);
        }
    }

    private async void WriteRecord_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseNumber(RecordBaudBox.Text, out int baud))
        {
            SetStatus("参数错误", "录播波特率不是有效数字", InfoBarSeverity.Error);
            return;
        }

        var codes = new Dictionary<string, string>();
        foreach (var (name, box) in _recordBoxes)
        {
            if (!IsHex(box.Text))
            {
                SetStatus("格式错误", $"{name} 的控制码不是有效十六进制", InfoBarSeverity.Error);
                return;
            }
            codes[name] = box.Text.Trim().Replace(" ", "");
        }

        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        SetStatus("写入中…", "正在写入录播控制码", InfoBarSeverity.Informational);
        try
        {
            var ok = await _engine.WriteRecordCodesAsync(new RecordControlCodeWrite(baud, codes));
            SetStatus(ok ? "写入完成" : "写入失败", ok ? "录播控制码已写入" : "详见日志",
                ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        }
        catch (Exception ex)
        {
            SetStatus("写入失败", ex.Message, InfoBarSeverity.Error);
            _logs.Error("写入录播控制码失败: " + ex.Message);
        }
    }

    private void SetStatus(string title, string message, InfoBarSeverity severity)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
    }

    private static bool TryParseNumber(string text, out int value) =>
        int.TryParse(text.Trim(), out value) && value >= 0 && value <= 65535;

    private static bool IsHex(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return true;
        if ((text.Length & 1) != 0) return false;
        return text.All(Uri.IsHexDigit);
    }
}
