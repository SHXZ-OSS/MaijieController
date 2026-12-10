using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MaijieController;

/// <summary>把按钮切换成 ProgressRing + 文字，执行完恢复原内容。</summary>
public static class ButtonBusy
{
    public static IDisposable Begin(Button button, string text = "处理中…")
    {
        var original = button.Content;
        button.IsEnabled = false;

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.Children.Add(new ProgressRing
        {
            IsActive = true,
            Width = 16,
            Height = 16,
            Foreground = button.Foreground
        });
        panel.Children.Add(new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = button.Foreground
        });
        button.Content = panel;

        return new Restore(button, original);
    }

    public static async Task RunAsync(Button button, Func<Task> action, string text = "处理中…")
    {
        using (Begin(button, text))
        {
            await action();
        }
    }

    private sealed class Restore(Button button, object? original) : IDisposable
    {
        public void Dispose()
        {
            button.Content = original;
            button.IsEnabled = true;
        }
    }
}
