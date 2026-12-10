using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MaijieController.Pages;

public sealed partial class CardsPage : Page
{
    private readonly ControllerEngine _engine;
    private readonly LogStore _logs;
    private volatile bool _capturing;

    public CardsPage()
    {
        InitializeComponent();
        _engine = App.Current.Engine;
        _logs = App.Current.Logs;
        _engine.StatusChanged += OnStatus;
        _engine.EventReceived += OnControllerEvent;
        if (_engine.LastStatus is { } status) SetConnected(status.State == EngineState.Connected);
        CardTextBox.TextChanged += (_, _) => UpdateCount();
        UpdateCount();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        if (_capturing)
        {
            _capturing = false;
            CaptureButton.Content = "刷卡采集";
        }
    }

    private void OnControllerEvent(ControllerEvent ev)
    {
        if (!_capturing || ev.Payload is not CardPayload card) return;
        DispatcherQueue.TryEnqueue(() => AddCapturedCard(card.Card));
    }

    private void OnStatus(EngineStatus status)
    {
        DispatcherQueue.TryEnqueue(() => SetConnected(status.State == EngineState.Connected));
    }

    private void SetConnected(bool connected)
    {
        ReadButton.IsEnabled = connected;
        WriteButton.IsEnabled = connected;
        CaptureButton.IsEnabled = connected;
        if (!connected && _capturing)
        {
            _capturing = false;
            CaptureButton.Content = "刷卡采集";
        }
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.LastStatus?.State != EngineState.Connected)
        {
            SetStatus("未连接", "请先连接中控", InfoBarSeverity.Warning);
            return;
        }

        _capturing = !_capturing;
        CaptureButton.Content = _capturing ? "停止采集" : "刷卡采集";
        SetStatus(_capturing ? "请刷卡" : "已停止采集",
            _capturing ? "卡号会自动加入列表" : "",
            InfoBarSeverity.Informational);
    }

    private void AddCapturedCard(string card)
    {
        if (string.IsNullOrWhiteSpace(card)) return;
        if (ParseCards().Any(c => string.Equals(c, card, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus("卡号已存在", card, InfoBarSeverity.Informational);
            return;
        }

        var text = CardTextBox.Text.TrimEnd();
        CardTextBox.Text = text.Length == 0 ? card : text + Environment.NewLine + card;
        UpdateCount();
        SetStatus("已采集", $"卡号 {card}，共 {ParseCards().Count} 张", InfoBarSeverity.Success);
    }

    private void UpdateCount()
    {
        CountText.Text = $"{ParseCards().Count} 条";
    }

    private List<string> ParseCards()
    {
        return CardTextBox.Text
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("#"))
            .Select(line => line.Split(new[] { ',', ';', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries)[0])
            .ToList();
    }

    private async void Read_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        await ButtonBusy.RunAsync(button, async () =>
        {
            SetStatus("读取中…", "正在读取卡号", InfoBarSeverity.Informational);
            Progress.Visibility = Visibility.Visible;
            Progress.Value = 0;
            try
            {
                var cards = await _engine.ReadCardsAsync();
                if (cards is null)
                {
                    SetStatus("读取失败", "详见日志", InfoBarSeverity.Error);
                }
                else
                {
                    CardTextBox.Text = string.Join(Environment.NewLine, cards);
                    if (_engine.Info?.CardVersion is { Length: > 0 } version)
                    {
                        VersionBox.Text = version;
                    }
                    SetStatus("读取完成", $"{cards.Count} 张卡", InfoBarSeverity.Success);
                    UpdateCount();
                }
            }
            catch (Exception ex)
            {
                SetStatus("读取失败", ex.Message, InfoBarSeverity.Error);
                _logs.Warn("读取卡号失败: " + ex.Message);
            }
            finally
            {
                Progress.Visibility = Visibility.Collapsed;
            }
        }, "读取中");
    }

    private async void Write_Click(object sender, RoutedEventArgs e)
    {
        var cards = ParseCards();
        if (cards.Count > 3840)
        {
            await Dialogs.ShowAsync(XamlRoot, "卡号过多", "最多 3840 张卡。");
            return;
        }

        foreach (var card in cards)
        {
            if (MjProtocol.HexToBytes(card).Length == 0)
            {
                await Dialogs.ShowAsync(XamlRoot, "卡号格式错误",
                    $"卡号格式不对：{card}\n请使用十六进制，最长 28 位。");
                return;
            }
        }

        var version = string.IsNullOrWhiteSpace(VersionBox.Text) ? "V0.0000" : VersionBox.Text.Trim();
        if (!await Dialogs.ConfirmAsync(XamlRoot, "写入卡号",
                $"确定把 {cards.Count} 张卡写入中控（版本 {version}）吗？\n写入期间不要断电。"))
        {
            return;
        }

        if (sender is not Button button) return;
        await ButtonBusy.RunAsync(button, async () =>
        {
            Progress.Visibility = Visibility.Visible;
            Progress.Value = 0;
            SetStatus("写入中…", "正在写入卡号区", InfoBarSeverity.Informational);

            try
            {
                var progress = new Progress<(string Message, double Progress)>(p =>
                {
                    Progress.Value = Math.Clamp(p.Progress * 100, 0, 100);
                    SetStatus("写入中…", $"{p.Message} {p.Progress:P0}", InfoBarSeverity.Informational);
                });
                var ok = await _engine.WriteCardsAsync(version, cards, progress);
                SetStatus(ok ? "写入完成" : "写入失败",
                    ok ? "卡号已写入" : "详见日志",
                    ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
            }
            catch (Exception ex)
            {
                SetStatus("写入失败", ex.Message, InfoBarSeverity.Error);
                _logs.Error("写入卡号失败: " + ex.Message);
            }
            finally
            {
                Progress.Visibility = Visibility.Collapsed;
            }
        }, "写入中");
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        CardTextBox.Text = "";
        UpdateCount();
    }

    private void SetStatus(string title, string message, InfoBarSeverity severity)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
    }
}
