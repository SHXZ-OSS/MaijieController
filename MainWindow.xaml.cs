using System.IO;
using System.Threading.Tasks;
using MaijieController.Pages;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.Graphics;
using Windows.UI;

namespace MaijieController;

public sealed partial class MainWindow : Window
{
    private readonly AppConfig _config;
    private readonly ControllerEngine _engine;

    private bool _navigating;

    public MainWindow(AppConfig config, ControllerEngine engine)
    {
        _config = config;
        _engine = engine;

        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var appWindow = AppWindow;
        double scale = Win32.GetScale(this);
        appWindow.Resize(new SizeInt32(
            (int)(Math.Max(980, config.WindowWidth) * scale),
            (int)(Math.Max(640, config.WindowHeight) * scale)));
        try
        {
            var icon = Path.Combine(AppContext.BaseDirectory, "app.ico");
            if (File.Exists(icon)) appWindow.SetIcon(icon);
        }
        catch { }

        appWindow.Closing += OnAppWindowClosing;

        _engine.StatusChanged += OnEngineStatus;

        RootNav.Loaded += OnRootNavLoaded;
        RootNav.ActualThemeChanged += (_, _) => ApplyCaptionButtonTheme();
        UpdatePaneStatus(new EngineStatus(EngineState.Stopped, "等待连接"));
    }

    public void ApplyWindowOptions()
    {
        Win32.SetTopMost(this, _config.AlwaysOnTop);
    }

    public void NavigateToTag(string tag) => NavigateTo(tag);

    private void OnRootNavLoaded(object sender, RoutedEventArgs e)
    {
        ApplyCaptionButtonTheme();

        var pageArg = Environment.GetCommandLineArgs()
            .FirstOrDefault(a => a.StartsWith("--page=", StringComparison.OrdinalIgnoreCase));
        if (pageArg is not null)
        {
            NavigateTo(pageArg.Substring("--page=".Length));
            return;
        }

        if (RootNav.SelectedItem is null && RootNav.MenuItems.Count > 0)
        {
            RootNav.SelectedItem = RootNav.MenuItems[0];
        }
        if (ContentFrame.Content is null)
        {
            NavigateTo("dashboard");
        }
    }

    private void AppTitleBar_BackRequested(TitleBar sender, object args)
    {
        if (ContentFrame.CanGoBack) ContentFrame.GoBack();
    }

    private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
    {
        AppTitleBar.IsBackButtonVisible = ContentFrame.CanGoBack;
    }

    private void ApplyCaptionButtonTheme()
    {
        bool dark = RootNav.ActualTheme == ElementTheme.Dark;
        var foreground = dark
            ? Color.FromArgb(255, 255, 255, 255)
            : Color.FromArgb(255, 0, 0, 0);
        AppWindow.TitleBar.ButtonForegroundColor = foreground;
        AppWindow.TitleBar.ButtonHoverForegroundColor = foreground;
        AppWindow.TitleBar.ButtonHoverBackgroundColor = dark
            ? Color.FromArgb(24, 255, 255, 255)
            : Color.FromArgb(24, 0, 0, 0);
    }

    private void RootNav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_navigating) return;
        if (args.SelectedItem is not NavigationViewItem item) return;
        if (item.Tag is string tag) NavigateTo(tag);
    }

    private void NavigateTo(string tag)
    {
        if (!_config.DeveloperMode && tag is "codes" or "advanced" or "logs")
        {
            tag = "settings";
        }

        Type? page = tag switch
        {
            "dashboard" => typeof(DashboardPage),
            "codes" => typeof(CodesPage),
            "cards" => typeof(CardsPage),
            "advanced" => typeof(AdvancedPage),
            "automation" => typeof(AutomationPage),
            "logs" => typeof(LogPage),
            "settings" => typeof(SettingsPage),
            _ => null
        };
        if (page is null) return;

        if (ContentFrame.CurrentSourcePageType != page)
        {
            _navigating = true;
            try
            {
                ContentFrame.Navigate(page);
                SelectItem(tag);
            }
            finally
            {
                _navigating = false;
            }
        }
    }

    private void SelectItem(string tag)
    {
        foreach (var obj in RootNav.MenuItems)
        {
            if (obj is NavigationViewItem item && (item.Tag as string) == tag)
            {
                RootNav.SelectedItem = item;
                return;
            }
        }
        foreach (var obj in RootNav.FooterMenuItems)
        {
            if (obj is NavigationViewItem item && (item.Tag as string) == tag)
            {
                RootNav.SelectedItem = item;
                return;
            }
        }
    }

    private void OnEngineStatus(EngineStatus status)
    {
        DispatcherQueue.TryEnqueue(() => UpdatePaneStatus(status));
    }

    private void UpdatePaneStatus(EngineStatus status)
    {
        AppTitleBar.Subtitle = status.State switch
        {
            EngineState.Connected => status.Port is null ? "已连接" : $"已连接 · {status.Port}",
            EngineState.Connecting or EngineState.Reconnecting => "连接中",
            EngineState.Error => "连接失败",
            _ => "未连接"
        };
    }

    public void HideToTray()
    {
        if (App.Current.IsExiting) return;
        SaveWindowSize(AppWindow);
        AppWindow.Hide();
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (App.Current.IsExiting) return;
        args.Cancel = true;
        HideToTray();
    }

    private void SaveWindowSize(AppWindow sender)
    {
        double scale = Win32.GetScale(this);
        _config.WindowWidth = Math.Max(980, sender.Size.Width / scale);
        _config.WindowHeight = Math.Max(640, sender.Size.Height / scale);
        try { _config.Save(); } catch { }
    }
}
