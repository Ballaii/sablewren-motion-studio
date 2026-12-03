using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        var workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, workArea.Width);
        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);
        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = workArea.Top + (workArea.Height - Height) / 2;
        viewModel = new(Preview, new DesktopServices()); DataContext = viewModel;
        viewModel.VideoPlaybackChanged += (_, _) => SyncVideo();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(viewModel.SourceVideo)) return;
            OpenSourceVideo();
        };
        SourceInitialized += (_, _) =>
        {
            var enabled = 1;
            _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref enabled, sizeof(int));
        };
        Loaded += (_, _) => OpenSourceVideo();
        Closing += CloseAsync;
    }
    private void ClipNameFocused(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();
    private void ClipNameMouseDown(object sender, MouseButtonEventArgs e)
    {
        var textBox = (TextBox)sender;
        if (textBox.IsKeyboardFocusWithin) return;
        e.Handled = true;
        textBox.Focus();
    }
    private void OpenSourceVideo()
    {
        videoReady = false;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (shutdownStarted) return;
            if (viewModel.SourceVideo is null) { SourcePlayer.Close(); return; }
            SourcePlayer.Play(); SourcePlayer.Pause();
        }));
    }
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    private void VideoOpened(object sender, RoutedEventArgs e)
    {
        videoReady = true;
        if (SourcePlayer.NaturalDuration.HasTimeSpan) viewModel.SourceOpened(SourcePlayer.NaturalDuration.TimeSpan.TotalSeconds);
        SyncVideo(true);
    }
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
        if (!viewModel.TryLeaveProject()) return;
        shutdownStarted = true;
        IsEnabled = false;
        // Let WPF finish this Closing event before requesting the final close.
        await Task.Yield();
        try { await viewModel.ShutdownAsync(); }
        catch (Exception ex) { viewModel.Log.Add($"Shutdown: {ex.Message}", "error"); }
        finally { closing = true; SourcePlayer.Close(); Close(); }
    }
}
