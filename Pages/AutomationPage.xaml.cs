using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace MaijieController.Pages;

public sealed partial class AutomationPage : Page
{
    private static readonly AutomationEvent[] Events = Enum.GetValues<AutomationEvent>();

    private readonly ObservableCollection<AutomationRule> _rules = new();

    public AutomationPage()
    {
        InitializeComponent();
        AutomationList.ItemsSource = _rules;
        Refresh();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Refresh();
    }

    private void Refresh()
    {
        _rules.Clear();
        foreach (var rule in App.Current.Automation.Rules) _rules.Add(rule);
    }

    private void Persist()
    {
        try { App.Current.Config.Save(); } catch { }
        App.Current.Engine.UpdateConfig(App.Current.Config);
        App.Current.Automation.Rebuild();
        Refresh();
    }

    private void Enabled_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch toggle || toggle.DataContext is not AutomationRule rule) return;
        if (rule.Enabled == toggle.IsOn) return;

        if (rule.BuiltIn)
        {
            App.Current.Automation.SetBuiltInEnabled(rule.Id, toggle.IsOn);
            rule.Enabled = toggle.IsOn;
            try { App.Current.Config.Save(); } catch { }
            return;
        }

        var source = FindCustom(rule.Id);
        if (source is null) return;
        source.Enabled = toggle.IsOn;
        rule.Enabled = toggle.IsOn;
        try { App.Current.Config.Save(); } catch { }
        App.Current.Engine.UpdateConfig(App.Current.Config);
        App.Current.Automation.Rebuild();
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var rule = new AutomationRule { Name = "新自动化" };
        var result = await ShowEditorAsync(rule);
        if (result is null) return;
        App.Current.Config.Automations.Add(result);
        Persist();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AutomationRule selected) return;
        if (selected.BuiltIn)
        {
            await Dialogs.ShowAsync(XamlRoot, "自动化", "内置自动化不能编辑，只能启用或禁用。");
            return;
        }

        var source = FindCustom(selected.Id);
        if (source is null) return;

        var clone = source.Clone();
        var result = await ShowEditorAsync(clone);
        if (result is null) return;

        int index = App.Current.Config.Automations.FindIndex(r => r.Id == selected.Id);
        if (index >= 0) App.Current.Config.Automations[index] = result;
        Persist();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AutomationRule selected) return;
        if (selected.BuiltIn)
        {
            await Dialogs.ShowAsync(XamlRoot, "自动化", "内置自动化不能删除，只能禁用。");
            return;
        }
        if (!await Dialogs.ConfirmAsync(XamlRoot, "删除自动化", $"确定删除“{selected.Name}”吗？")) return;

        App.Current.Config.Automations.RemoveAll(r => r.Id == selected.Id);
        Persist();
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AutomationRule selected) return;
        if (selected.BuiltIn)
        {
            await Dialogs.ShowAsync(XamlRoot, "自动化", "内置自动化由真实事件触发，不能手动测试。");
            return;
        }
        if (selected.Action == AutomationAction.SendSerial && !App.Current.Config.DeveloperMode)
        {
            await Dialogs.ShowAsync(XamlRoot, "自动化", "发送串口帧需要先开启开发者模式。");
            return;
        }
        if (selected.Action == AutomationAction.RunCommand)
        {
            if (!await Dialogs.ConfirmAsync(XamlRoot, "测试自动化",
                    $"将执行命令：\n{selected.Command}\n\n继续吗？"))
            {
                return;
            }
        }
        App.Current.Automation.Test(selected);
    }

    private AutomationRule? FindCustom(string id) =>
        App.Current.Config.Automations.FirstOrDefault(r => r.Id == id);

    private List<AutomationAction> AvailableActions()
    {
        var actions = new List<AutomationAction> { AutomationAction.RunCommand };
        if (App.Current.Config.DeveloperMode) actions.Add(AutomationAction.SendSerial);
        return actions;
    }

    private async Task<AutomationRule?> ShowEditorAsync(AutomationRule rule)
    {
        var actions = AvailableActions();

        var name = new TextBox { Text = rule.Name, PlaceholderText = "名称" };
        var enabled = new ToggleSwitch { Header = "启用", IsOn = rule.Enabled };
        var eventBox = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var e in Events) eventBox.Items.Add(new AutomationRule { Event = e }.EventText);
        eventBox.SelectedIndex = Array.IndexOf(Events, rule.Event);
        var actionBox = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var a in actions) actionBox.Items.Add(new AutomationRule { Action = a }.ActionText);
        int actionIndex = actions.IndexOf(rule.Action);
        actionBox.SelectedIndex = actionIndex >= 0 ? actionIndex : 0;
        var match = new TextBox
        {
            Text = rule.Match,
            PlaceholderText = "可选：卡号/描述包含此文本才触发（留空 = 全部）"
        };
        var command = new TextBox
        {
            Text = rule.Command,
            AcceptsReturn = true,
            Height = 110,
            MinWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontFamily = new FontFamily("Consolas")
        };
        var workingDirectory = new TextBox
        {
            Text = rule.WorkingDirectory,
            PlaceholderText = "工作目录（可留空）",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var hideWindow = new CheckBox { Content = "隐藏命令窗口", IsChecked = rule.HideWindow };
        var commandLabel = Label("命令");
        var workingDirectoryLabel = Label("工作目录");
        var error = new TextBlock
        {
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xC4, 0x2B, 0x1C)),
            TextWrapping = TextWrapping.Wrap
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 540 };
        panel.Children.Add(Label("名称"));
        panel.Children.Add(name);
        panel.Children.Add(enabled);
        panel.Children.Add(Label("事件"));
        panel.Children.Add(eventBox);
        panel.Children.Add(Label("筛选（可选）"));
        panel.Children.Add(match);
        panel.Children.Add(Label("动作"));
        panel.Children.Add(actionBox);
        panel.Children.Add(commandLabel);
        panel.Children.Add(command);
        panel.Children.Add(workingDirectoryLabel);
        panel.Children.Add(workingDirectory);
        panel.Children.Add(hideWindow);
        panel.Children.Add(error);

        void UpdateCommandUi()
        {
            bool serial = actions[Math.Max(0, actionBox.SelectedIndex)] == AutomationAction.SendSerial;
            commandLabel.Text = serial ? "十六进制帧" : "命令";
            command.PlaceholderText = serial
                ? "十六进制字节，例如 AA BB 30 36 30 30 FE 1F\n支持 {card} {type} {desk} {description} {time} {event}"
                : "要执行的命令，例如 shutdown /s /t 60 /f\n支持 {card} {type} {desk} {description} {time} {event}";
            workingDirectoryLabel.Visibility = serial ? Visibility.Collapsed : Visibility.Visible;
            workingDirectory.Visibility = workingDirectoryLabel.Visibility;
            hideWindow.Visibility = workingDirectoryLabel.Visibility;
        }
        actionBox.SelectionChanged += (_, _) => UpdateCommandUi();
        UpdateCommandUi();

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "编辑自动化",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };
        dialog.Resources["ContentDialogMaxWidth"] = 720d;

        AutomationRule? result = null;
        dialog.PrimaryButtonClick += (_, e) =>
        {
            var selectedAction = actions[Math.Max(0, actionBox.SelectedIndex)];
            if (selectedAction == AutomationAction.SendSerial)
            {
                if (!App.Current.Config.DeveloperMode)
                {
                    error.Text = "发送串口帧需要先开启开发者模式。";
                    e.Cancel = true;
                    return;
                }
                if (MjProtocol.HexToBytes(command.Text.Trim()).Length == 0)
                {
                    error.Text = "串口帧不能为空，且必须是偶数位十六进制。";
                    e.Cancel = true;
                    return;
                }
            }

            rule.Name = string.IsNullOrWhiteSpace(name.Text) ? "未命名自动化" : name.Text.Trim();
            rule.Enabled = enabled.IsOn;
            rule.Event = Events[Math.Max(0, eventBox.SelectedIndex)];
            rule.Match = match.Text.Trim();
            rule.Action = selectedAction;
            rule.Command = command.Text;
            rule.WorkingDirectory = workingDirectory.Text.Trim();
            rule.HideWindow = hideWindow.IsChecked == true;
            result = rule;
        };

        await dialog.ShowAsync();
        return result;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"]
    };
}
