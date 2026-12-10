using System.Diagnostics;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MaijieController.Pages;

public sealed partial class LogPage : Page
{
    private readonly LogStore _logs;

    public LogPage()
    {
        InitializeComponent();
        _logs = App.Current.Logs;
        LogList.ItemsSource = _logs.Entries;
        _logs.Entries.CollectionChanged += (_, _) =>
        {
            if (AutoScroll.IsOn) DispatcherQueue.TryEnqueue(ScrollToEnd);
        };
    }

    private void ScrollToEnd()
    {
        int count = LogList.Items.Count;
        if (count > 0) LogList.ScrollIntoView(LogList.Items[count - 1]);
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => _logs.Clear();

    private async void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(LogStore.LogDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", LogStore.LogDirectory)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            await Dialogs.ShowAsync(XamlRoot, "打开日志目录失败", ex.Message);
        }
    }
}
