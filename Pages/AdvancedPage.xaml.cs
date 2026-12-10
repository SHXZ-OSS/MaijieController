using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MaijieController.Pages;

public sealed partial class AdvancedPage : Page
{
    private readonly ControllerEngine _engine;
    private readonly LogStore _logs;

    public AdvancedPage()
    {
        InitializeComponent();
        _engine = App.Current.Engine;
        _logs = App.Current.Logs;
        _engine.StatusChanged += OnStatus;
        if (_engine.LastStatus is { } status) SetConnected(status.State == EngineState.Connected);
    }

    private void OnStatus(EngineStatus status)
    {
        DispatcherQueue.TryEnqueue(() => SetConnected(status.State == EngineState.Connected));
    }

    private void SetConnected(bool connected)
    {
        ReadRawButton.IsEnabled = connected;
        WriteRawButton.IsEnabled = connected;
        ReadServerButton.IsEnabled = connected;
        WriteServerButton.IsEnabled = connected;
        ReadMacButton.IsEnabled = connected;
        ReadCardInfoButton.IsEnabled = connected;
        SendRawButton.IsEnabled = connected;
    }

    private async void ReadRaw_Click(object sender, RoutedEventArgs e)
    {
        if (!TryAddress(out var address) || !TryRegions(out int regions)) return;

        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        SetStatus("读取中…", "正在读取存储区", InfoBarSeverity.Informational);
        try
        {
            var hex = await _engine.ReadRawAsync(address, (byte)regions);
            if (hex is null)
            {
                SetStatus("读取失败", "详见日志", InfoBarSeverity.Error);
            }
            else
            {
                DataBox.Text = FormatHex(hex);
                SetStatus("读取完成", $"{hex.Length / 2} 字节", InfoBarSeverity.Success);
            }
        }
        catch (Exception ex)
        {
            SetStatus("读取失败", ex.Message, InfoBarSeverity.Error);
            _logs.Warn("原始读取失败: " + ex.Message);
        }
    }

    private async void WriteRaw_Click(object sender, RoutedEventArgs e)
    {
        if (!TryAddress(out var address) || !TryRegions(out int regions)) return;

        var hex = new string(DataBox.Text.Where(Uri.IsHexDigit).ToArray());
        var data = MjProtocol.HexToBytes(hex);
        if (data.Length != 512 * regions)
        {
            SetStatus("数据长度错误",
                $"需要 {512 * regions} 字节（{512 * regions * 2} 位十六进制），当前 {data.Length} 字节",
                InfoBarSeverity.Error);
            return;
        }

        if (!await Dialogs.ConfirmAsync(XamlRoot, "原始写入",
                $"确定写入地址 {MjProtocol.ToHex(address)}、{regions} 个区吗？"))
        {
            return;
        }

        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        SetStatus("写入中…", "正在写入存储区", InfoBarSeverity.Informational);
        try
        {
            var ok = await _engine.WriteRawAsync(address, (byte)regions, data);
            SetStatus(ok ? "写入完成" : "写入失败", ok ? "存储区已写入" : "详见日志",
                ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        }
        catch (Exception ex)
        {
            SetStatus("写入失败", ex.Message, InfoBarSeverity.Error);
            _logs.Error("原始写入失败: " + ex.Message);
        }
    }

    private async void ReadServer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        try
        {
            var server = await _engine.ReadServerAsync();
            ServerBox.Text = server ?? "";
            SetStatus(server is null ? "读取失败" : "读取完成",
                server is null ? "详见日志" : "服务器地址已读取",
                server is null ? InfoBarSeverity.Error : InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            SetStatus("读取失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void WriteServer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        try
        {
            var ok = await _engine.WriteServerAsync(ServerBox.Text.Trim());
            SetStatus(ok ? "写入完成" : "写入失败", ok ? "服务器地址已写入" : "详见日志",
                ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        }
        catch (Exception ex)
        {
            SetStatus("写入失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void ReadMac_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        try
        {
            var mac = await _engine.ReadMacAsync();
            SetStatus(mac is null ? "读取失败" : "读取完成",
                mac is null ? "详见日志" : $"MAC: {mac}",
                mac is null ? InfoBarSeverity.Error : InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            SetStatus("读取失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void ReadCardInfo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        try
        {
            var info = await _engine.ReadCardInfoAsync();
            SetStatus(info is null ? "读取失败" : "读取完成",
                info is null ? "详见日志" : $"卡数量 {info.Count}，版本 {info.Version}",
                info is null ? InfoBarSeverity.Error : InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            SetStatus("读取失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void SendRaw_Click(object sender, RoutedEventArgs e)
    {
        var hex = new string(RawFrameBox.Text.Where(Uri.IsHexDigit).ToArray());
        var frame = MjProtocol.HexToBytes(hex);
        if (frame.Length == 0)
        {
            SetStatus("格式错误", "请输入偶数位十六进制帧", InfoBarSeverity.Error);
            return;
        }

        if (!await Dialogs.ConfirmAsync(XamlRoot, "发送原始帧",
                $"确定发送 {frame.Length} 字节 / {MjProtocol.ToHex(frame)}"))
        {
            return;
        }

        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        try
        {
            await _engine.SendRawAsync(frame);
            SetStatus("已发送", MjProtocol.ToHex(frame), InfoBarSeverity.Success);
            _logs.Info("发送原始帧: " + MjProtocol.ToHex(frame));
        }
        catch (Exception ex)
        {
            SetStatus("发送失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private bool TryAddress(out byte[] address)
    {
        address = Array.Empty<byte>();
        var parts = AddressBox.Text.Split(new[] { ' ', ',', '-', ';', '\t' },
            StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3)
        {
            SetStatus("地址错误", "地址格式应为 03 C8 00", InfoBarSeverity.Error);
            return false;
        }

        var bytes = new byte[3];
        for (int i = 0; i < 3; i++)
        {
            if (!byte.TryParse(parts[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
            {
                SetStatus("地址错误", "地址必须是十六进制字节", InfoBarSeverity.Error);
                return false;
            }
        }
        address = bytes;
        return true;
    }

    private bool TryRegions(out int regions)
    {
        if (!int.TryParse(RegionsBox.Text.Trim(), out regions) || regions < 1 || regions > 255)
        {
            SetStatus("区数错误", "区数必须是 1~255", InfoBarSeverity.Error);
            return false;
        }
        return true;
    }

    private static string FormatHex(string hex)
    {
        if (hex.Length % 2 != 0) return hex;
        var parts = new string[hex.Length / 2];
        for (int i = 0; i < parts.Length; i++) parts[i] = hex.Substring(i * 2, 2);
        return string.Join(' ', parts);
    }

    private void SetStatus(string title, string message, InfoBarSeverity severity)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
    }
}
