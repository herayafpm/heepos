using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using HeePOS.Infrastructure;

namespace HeePOS.Views;

/// <summary>Keep the dispatcher responsive while a modal operation owns the store data.</summary>
public sealed class BackgroundOperationWindow : Window
{
    private readonly CancellationTokenSource _cancellation = new();
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
    private readonly ProgressBar _progress = new() { Height = 18, IsIndeterminate = true, Maximum = 100 };
    private readonly Button _cancel = new() { Content = "Batalkan", HorizontalAlignment = HorizontalAlignment.Right,
        Margin = new Thickness(0, 16, 0, 0), MinWidth = 100 };
    private bool _running = true;
    private readonly bool _allowCancellation;

    private BackgroundOperationWindow(string title, bool allowCancellation)
    {
        _allowCancellation = allowCancellation;
        _cancel.Visibility = allowCancellation ? Visibility.Visible : Visibility.Collapsed;
        Title = title; Width = 460; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(_message); panel.Children.Add(_progress); panel.Children.Add(_cancel);
        Content = panel;
        _cancel.Click += (_, _) => RequestCancellation();
        Closing += OnClosing;
    }

    private void RequestCancellation()
    {
        _cancellation.Cancel(); _cancel.IsEnabled = false;
        _message.Text = "Membatalkan operasi; menunggu pekerjaan aktif selesai...";
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_running) return;
        if (_allowCancellation) RequestCancellation();
        else _message.Text = "Tunggu operasi selesai sebelum menutup jendela.";
        e.Cancel = true;
    }

    private sealed class UiProgress(BackgroundOperationWindow window) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress update)
        {
            if (window.Dispatcher.HasShutdownStarted) return;
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!window._running || window._cancellation.IsCancellationRequested) return;
                window._message.Text = update.Message;
                window._progress.IsIndeterminate = !update.Percent.HasValue;
                if (update.Percent.HasValue) window._progress.Value = Math.Clamp(update.Percent.Value, 0, 100);
            }));
        }
    }

    public static T Run<T>(Window? owner, string title,
        Func<IProgress<OperationProgress>, CancellationToken, T> work, bool allowCancellation = true)
    {
        var window = new BackgroundOperationWindow(title, allowCancellation) { Owner = owner };
        T result = default!;
        Exception? failure = null;
        var progress = new UiProgress(window);
        window.Loaded += async (_, _) =>
        {
            try { result = await Task.Run(() => work(progress, window._cancellation.Token)); }
            catch (Exception ex) { failure = ex; }
            finally { window._running = false; window.Close(); }
        };
        try
        {
            window.ShowDialog();
            if (window._running)
            {
                window._cancellation.Cancel();
                throw new OperationCanceledException("Operasi tidak selesai karena aplikasi ditutup.");
            }
        }
        finally { window._cancellation.Dispose(); }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return result;
    }
}
