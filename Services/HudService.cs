using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace MaijieController;

/// <summary>OEM/macOS 风格屏幕 HUD：屏幕居中、半透明、无边框、鼠标穿透、不抢焦点。</summary>
public sealed class HudService
{
    private const int HudWidth = 300;
    private const int HudHeight = 150;

    private readonly Window _window;
    private readonly FontIcon _icon;
    private readonly TextBlock _text;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly IntPtr _hwnd;
    private bool _visible;

    public HudService()
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        _icon = new FontIcon
        {
            FontSize = 42,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _text = new TextBlock
        {
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255)),
            FontSize = 18,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 3,
            MaxWidth = 256
        };

        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.Children.Add(_icon);
        panel.Children.Add(_text);

        var root = new Grid
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 28, 28, 28)),
            RequestedTheme = ElementTheme.Dark
        };
        root.Children.Add(panel);

        _window = new Window { Content = root, Title = "MaijieHud" };

        var appWindow = _window.AppWindow;
        appWindow.IsShownInSwitchers = false;
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
        }

        _hwnd = WindowNative.GetWindowHandle(_window);
        Win32.MakeOverlay(_hwnd);
        Win32.MakePopup(_hwnd);
        Win32.RoundWindowCorners(_hwnd);
        Win32.RemoveWindowBorder(_hwnd);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
        _timer.Tick += (_, _) => Hide();
    }

    public void Show(string message, string glyph = "\uE946")
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        if (message.Length > 72) message = message[..72];
        _dispatcher.TryEnqueue(() => ShowCore(message, glyph));
    }

    private void ShowCore(string message, string glyph)
    {
        _icon.Glyph = glyph;
        _text.Text = message;

        double scale = Win32.GetScale(_window);
        int pixelWidth = (int)Math.Round(HudWidth * scale);
        int pixelHeight = (int)Math.Round(HudHeight * scale);

        var appWindow = _window.AppWindow;
        appWindow.Resize(new SizeInt32(pixelWidth, pixelHeight));

        var main = App.Current.MainWindow;
        var area = main is not null
            ? DisplayArea.GetFromWindowId(main.AppWindow.Id, DisplayAreaFallback.Primary)
            : DisplayArea.Primary;
        var work = area.WorkArea;
        appWindow.Move(new PointInt32(
            work.X + (work.Width - pixelWidth) / 2,
            work.Y + (work.Height - pixelHeight) / 2));

        Win32.RemoveWindowBorder(_hwnd);
        Win32.ShowNoActivate(_hwnd, true);
        _visible = true;
        _timer.Stop();
        _timer.Start();
    }

    private void Hide()
    {
        _timer.Stop();
        if (!_visible) return;
        _visible = false;
        Win32.ShowNoActivate(_hwnd, false);
    }
}

public static class Hud
{
    public static HudService? Current { get; set; }

    public static void Show(string message, string glyph = "\uE946")
        => Current?.Show(message, glyph);
}
