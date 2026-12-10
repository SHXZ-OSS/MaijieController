using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace MaijieController;

public partial class App : Application
{
    private Mutex? _mutex;
    private DispatcherQueue? _dispatcher;
    private bool _exiting;

    public static new App Current => (App)Application.Current;

    public AppConfig Config { get; private set; } = new();
    public ControllerEngine Engine { get; private set; } = null!;
    public AutomationEngine Automation { get; private set; } = null!;
    public LogStore Logs { get; } = new();
    public TrayService? Tray { get; private set; }
    public MainWindow? MainWindow { get; private set; }
    public bool IsExiting => _exiting;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool exitCommand = Environment.GetCommandLineArgs()
            .Any(a => a.Equals("--exit", StringComparison.OrdinalIgnoreCase));

        _mutex = new Mutex(true, "MaijieController.SingleInstance", out bool created);
        if (!created)
        {
            bool acquired;
            try { acquired = _mutex.WaitOne(2500); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired)
            {
                bool sent = false;
                for (int i = 0; i < 10 && !sent; i++)
                {
                    sent = TrayService.TrySendCommand(exitCommand);
                    if (!sent) Thread.Sleep(200);
                }
                if (!sent) Win32.ShowMessage("迈杰中控已经在运行。", "迈杰中控");
                Exit();
                return;
            }
        }

        if (exitCommand)
        {
            Exit();
            return;
        }

        _dispatcher = DispatcherQueue.GetForCurrentThread();
        Logs.UiDispatch = action => _dispatcher?.TryEnqueue(() => action());

        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal; } catch { }
        Win32.SetAppUserModelId("SHXZ-OSS.MaijieController");

        Config = AppConfig.Load();
        Logs.Info("启动 迈杰中控");

        Engine = new ControllerEngine(Config, Logs);
        Engine.StatusChanged += OnEngineStatus;

        Automation = new AutomationEngine(Config, Engine, Logs);
        Engine.Pipeline.Automation = Automation;

        MainWindow = new MainWindow(Config, Engine);
        MainWindow.Activate();

        try { Hud.Current = new HudService(); }
        catch (Exception ex) { Logs.Warn("HUD 初始化失败: " + ex.Message); }

        Tray = new TrayService();
        Tray.Log = msg => Logs.Info(msg);
        Tray.OpenRequested += () => _dispatcher?.TryEnqueue(ShowMain);
        Tray.ExitRequested += () => _dispatcher?.TryEnqueue(ExitApp);

        if (Config.StartMinimized) MainWindow.HideToTray();

        SetAutoStart(Config.AutoStart);
        Engine.Start();
        _ = ClearJumpListAsync();
    }

    private async Task ClearJumpListAsync()
    {
        try
        {
            var jumpList = await Windows.UI.StartScreen.JumpList.LoadCurrentAsync();
            if (jumpList.Items.Count > 0)
            {
                jumpList.Items.Clear();
                await jumpList.SaveAsync();
                Logs.Info("已清除任务栏跳转列表");
            }
        }
        catch (Exception ex)
        {
            Logs.Warn("清除任务栏跳转列表失败: " + ex.Message);
        }
    }

    private void OnEngineStatus(EngineStatus status)
    {
        _dispatcher?.TryEnqueue(() => Tray?.Update(status.Detail));
    }

    public void ShowMain()
    {
        if (MainWindow is null) return;
        MainWindow.AppWindow.Show();
        MainWindow.Activate();
        Win32.SetTopMost(MainWindow, Config.AlwaysOnTop);
    }

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        try { Engine?.Stop(); } catch { }
        try { Tray?.Dispose(); } catch { }
        Exit();
    }

    private const string AutoStartTask = "MaijieController";
    private static bool? _autoStartState;

    /// <summary>用“最高权限”登录计划任务实现开机自启，避免每次登录弹 UAC。</summary>
    public static void SetAutoStart(bool on)
    {
        if (_autoStartState == on) return;

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;

        try
        {
            string args = on
                ? $"/Create /TN \"{AutoStartTask}\" /TR \"\\\"{exe}\\\"\" /SC ONLOGON /RL HIGHEST /F"
                : $"/Delete /TN \"{AutoStartTask}\" /F";

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true
            });

            if (process is null) return;
            process.WaitForExit(5000);
            if (!process.HasExited || process.ExitCode == 0 || !on)
            {
                _autoStartState = on;
            }
            else if (Application.Current is App app)
            {
                app.Logs.Warn($"设置开机自启失败（schtasks 退出码 {process.ExitCode}）");
            }
        }
        catch (Exception ex)
        {
            if (Application.Current is App app)
            {
                app.Logs.Warn("设置开机自启失败: " + ex.Message);
            }
        }
    }
}
