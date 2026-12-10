using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MaijieController.Pages;

public sealed partial class DashboardPage : Page
{
    private readonly ControllerEngine _engine;
    private readonly LogStore _logs;

    public DashboardPage()
    {
        InitializeComponent();
        _engine = App.Current.Engine;
        _logs = App.Current.Logs;

        _engine.StatusChanged += OnEngineStatus;
        _engine.InfoChanged += OnInfoChanged;

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_engine.LastStatus is { } status) UpdateStatus(status);
        if (_engine.Info is { } info) UpdateInfo(info);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () => PageScroll.ChangeView(null, 0, null, true));
    }

    private void OnEngineStatus(EngineStatus status)
    {
        DispatcherQueue.TryEnqueue(() => UpdateStatus(status));
    }

    private void OnInfoChanged(ControllerInfoSnapshot info)
    {
        DispatcherQueue.TryEnqueue(() => UpdateInfo(info));
    }

    private void UpdateStatus(EngineStatus status)
    {
        PortText.Text = status.Port is null
            ? "正在检测串口"
            : $"{status.Port} @ {status.Baud}";

        bool connected = status.State == EngineState.Connected;
        bool busy = status.State is EngineState.Connecting or EngineState.Reconnecting;
        ConnectButton.IsEnabled = !connected && !busy;
        DisconnectButton.IsEnabled = connected || busy;
        PowerOnButton.IsEnabled = connected;
        PowerOffButton.IsEnabled = connected;
    }

    private void UpdateInfo(ControllerInfoSnapshot info)
    {
        InfoVersion.Text = string.IsNullOrWhiteSpace(info.Version) ? "—" : info.Version;
        InfoType.Text = info.IsOld switch
        {
            true => info.ControlCodes is null
                ? "旧版中控"
                : $"旧版中控 · {info.BaudText} / {info.ParityText}",
            false => info.ControlCodes is null
                ? "新版中控"
                : $"新版中控 · {info.BaudText} / {info.ParityText}",
            null => "—"
        };
        InfoMac.Text = string.IsNullOrWhiteSpace(info.Mac) ? "—" : info.Mac;
        InfoServer.Text = string.IsNullOrWhiteSpace(info.Server) ? "—" : info.Server;
    }

    private void Connect_Click(object sender, RoutedEventArgs e) => _engine.Connect();

    private void Disconnect_Click(object sender, RoutedEventArgs e) => _engine.Disconnect();

    private async void PowerOn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        try
        {
            await _engine.PowerAsync(true);
            _logs.Info("已发送中控开机命令");
        }
        catch (Exception ex)
        {
            await Dialogs.ShowAsync(XamlRoot, "发送失败", ex.Message);
        }
    }

    private async void PowerOff_Click(object sender, RoutedEventArgs e)
    {
        if (!await Dialogs.ConfirmAsync(XamlRoot, "中控关机", "确定要让中控/投影机执行关机吗？")) return;

        if (sender is not Button b) return;
        using var busy = ButtonBusy.Begin(b);
        try
        {
            await _engine.PowerAsync(false);
            _logs.Info("已发送中控关机命令");
        }
        catch (Exception ex)
        {
            await Dialogs.ShowAsync(XamlRoot, "发送失败", ex.Message);
        }
    }
}
