using System.IO.Ports;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MaijieController.Pages;

public sealed partial class SettingsPage : Page
{
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        LoadPorts();
        Reload();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Reload();
    }

    public void Reload()
    {
        _loading = true;
        try
        {
            var cfg = App.Current.Config;
            PortBox.Text = cfg.Port;
            BaudBox.Text = cfg.BaudRate.ToString();
            AutoConnect.IsOn = cfg.AutoConnect;
            AlwaysOnTop.IsOn = cfg.AlwaysOnTop;
            StartMinimized.IsOn = cfg.StartMinimized;
            AutoStart.IsOn = cfg.AutoStart;
            DeveloperMode.IsOn = cfg.DeveloperMode;
            DeveloperPanel.Visibility = cfg.DeveloperMode ? Visibility.Visible : Visibility.Collapsed;
            StatusBar.IsOpen = false;
        }
        finally
        {
            _loading = false;
        }
    }

    private void LoadPorts()
    {
        try
        {
            var selected = PortList.SelectedItem as string;
            PortList.Items.Clear();
            PortList.Items.Add("自动");
            foreach (var port in SerialPort.GetPortNames().Distinct().OrderBy(p => p))
            {
                PortList.Items.Add(port);
            }
            if (selected is not null && PortList.Items.Contains(selected)) PortList.SelectedItem = selected;
        }
        catch (Exception ex)
        {
            App.Current.Logs.Warn("枚举串口失败: " + ex.Message);
        }
    }

    private void RefreshPorts_Click(object sender, RoutedEventArgs e)
    {
        LoadPorts();
        SetStatus("已刷新", "串口列表已更新", InfoBarSeverity.Success);
    }

    private void PortList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (PortList.SelectedItem is not string value) return;
        PortBox.Text = value == "自动" ? "" : value;
        ApplyConfig();
    }

    private void PortBox_LostFocus(object sender, RoutedEventArgs e) => ApplyConfig();

    private void BaudBox_LostFocus(object sender, RoutedEventArgs e) => ApplyConfig();

    private void Settings_Toggled(object sender, RoutedEventArgs e) => ApplyConfig();

    private void DeveloperMode_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool enabled = DeveloperMode.IsOn;
        DeveloperPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        ApplyConfig();
        SetStatus(enabled ? "开发者模式已开启" : "开发者模式已关闭",
            enabled ? "直接读写中控存储、发送原始帧，可能损坏中控" : "危险功能已隐藏",
            enabled ? InfoBarSeverity.Warning : InfoBarSeverity.Informational);
    }

    /// <summary>设置页没有保存按钮，改动即保存并应用。</summary>
    private void ApplyConfig()
    {
        if (_loading) return;

        if (!int.TryParse(BaudBox.Text.Trim(), out int baud) || baud < 1200 || baud > 4_000_000)
        {
            BaudBox.Text = App.Current.Config.BaudRate.ToString();
            SetStatus("波特率无效", "请输入 1200 ~ 4000000 之间的值", InfoBarSeverity.Error);
            return;
        }

        var cfg = App.Current.Config;
        cfg.Port = PortBox.Text.Trim();
        cfg.BaudRate = baud;
        cfg.AutoConnect = AutoConnect.IsOn;
        cfg.AlwaysOnTop = AlwaysOnTop.IsOn;
        cfg.StartMinimized = StartMinimized.IsOn;
        cfg.AutoStart = AutoStart.IsOn;
        cfg.DeveloperMode = DeveloperMode.IsOn;

        try
        {
            cfg.Save();
        }
        catch (Exception ex)
        {
            SetStatus("保存失败", ex.Message, InfoBarSeverity.Error);
            return;
        }

        App.SetAutoStart(cfg.AutoStart);
        App.Current.Engine.UpdateConfig(cfg);
        App.Current.MainWindow?.ApplyWindowOptions();
    }

    private void OpenCodes_Click(object sender, RoutedEventArgs e)
        => App.Current.MainWindow?.NavigateToTag("codes");

    private void OpenAdvanced_Click(object sender, RoutedEventArgs e)
        => App.Current.MainWindow?.NavigateToTag("advanced");

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
        => App.Current.MainWindow?.NavigateToTag("logs");

    private void SetStatus(string title, string message, InfoBarSeverity severity)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.IsOpen = true;
    }
}
