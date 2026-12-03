using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Sablewren.Desktop.Services;
using Sablewren.Desktop.ViewModels;
namespace Sablewren.Desktop;
public partial class MainWindow : Window
{
    private readonly MainViewModel viewModel;
    private bool closing;
    private bool shutdownStarted;
    private bool videoReady;
    public MainWindow()
    {
        InitializeComponent();
        viewModel = new(Preview, new DesktopServices()); DataContext = viewModel;
        viewModel.VideoPlaybackChanged += (_, _) => SyncVideo();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(viewModel.SourceVideo)) return;
            videoReady = false;
            // Wait for the binding to apply, then open media even while transport is paused.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (shutdownStarted) return;
                if (viewModel.SourceVideo is null) { SourcePlayer.Close(); return; }
                SourcePlayer.Play();
                SourcePlayer.Pause();
            }));
        };
        SourceInitialized += (_, _) =>
        {
            var enabled = 1;
            _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref enabled, sizeof(int));
        };
        Closing += CloseAsync;
    }
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    private void VideoOpened(object sender, RoutedEventArgs e) { videoReady = true; SyncVideo(true); }
    private void VideoFailed(object sender, ExceptionRoutedEventArgs e) => viewModel.Log.Add($"Video playback failed: {e.ErrorException.Message}", "error");
    private void SyncVideo(bool force = false)
    {
        if (!videoReady || viewModel.SourceVideo is null) return;
        SourcePlayer.SpeedRatio = viewModel.Playback.Speed;
        var target = TimeSpan.FromSeconds(Math.Max(0, viewModel.SourceTime));
        if (force || !viewModel.Playback.IsPlaying || Math.Abs((SourcePlayer.Position - target).TotalSeconds) > .12) SourcePlayer.Position = target;
        if (viewModel.Playback.IsPlaying) SourcePlayer.Play(); else SourcePlayer.Pause();
    }
    private async void CloseAsync(object? sender, CancelEventArgs e)
    {
        if (closing) return;
        e.Cancel = true;
        if (shutdownStarted) return;
        shutdownStarted = true;
        IsEnabled = false;
        // Let WPF finish this Closing event before requesting the final close.
        await Task.Yield();
        try { await viewModel.ShutdownAsync(); }
        catch (Exception ex) { viewModel.Log.Add($"Shutdown: {ex.Message}", "error"); }
        finally { closing = true; SourcePlayer.Close(); Close(); }
    }
}
