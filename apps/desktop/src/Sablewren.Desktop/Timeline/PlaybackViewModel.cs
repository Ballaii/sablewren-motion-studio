using System.Diagnostics;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sablewren.Desktop.Timeline;

/// <summary>
/// Playback clock for the preview. Advances on the WPF render loop
/// (CompositionTarget.Rendering) using a Stopwatch, so playback speed is independent of
/// frame rate. MainViewModel forwards CurrentTime to the viewport and the video panel.
/// </summary>
public partial class PlaybackViewModel : ObservableObject, IDisposable
{
    private static readonly double[] Speeds = [0.25, 0.5, 1, 2];
    private readonly Stopwatch clock = new();
    private double lastTick;
    private bool rendering;

    [ObservableProperty] private double duration;
    [ObservableProperty] private double currentTime;
    [ObservableProperty] private bool isPlaying;
    [ObservableProperty] private bool loop = true;
    [ObservableProperty] private double speed = 1;

    // In/Out range: the source trim before a solve, a clip range after. Playback loops inside it.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRange), nameof(RangeText), nameof(RangeStart))]
    private double? inPoint;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRange), nameof(RangeText), nameof(RangeEnd))]
    private double? outPoint;

    public bool HasRange => InPoint is not null || OutPoint is not null;
    public double RangeStart => InPoint ?? 0;
    public double RangeEnd => OutPoint ?? Duration;
    public string RangeText => HasRange
        ? $"{Format(RangeStart)} to {Format(RangeEnd)} ({RangeEnd - RangeStart:0.0#} s)"
        : "No range";

    /// <summary>Sets both ends at once (ordered, clamped to the clip) and jumps to the start.</summary>
    public void SetRange(double start, double end)
    {
        var limit = Math.Max(0, Duration);
        InPoint = Math.Clamp(Math.Min(start, end), 0, limit);
        OutPoint = Math.Clamp(Math.Max(start, end), 0, limit);
        CurrentTime = InPoint.Value;
    }

    [RelayCommand]
    private void SetIn()
    {
        InPoint = CurrentTime;
        if (OutPoint is { } o && o <= CurrentTime) OutPoint = null;
    }

    [RelayCommand]
    private void SetOut()
    {
        OutPoint = CurrentTime;
        if (InPoint is { } i && i >= CurrentTime) InPoint = null;
    }

    [RelayCommand] private void ClearRange() { InPoint = null; OutPoint = null; }

    private double frameRate = 30;

    /// <summary>Clip frame rate; non-positive or non-finite values fall back to 30.</summary>
    public double FrameRate
    {
        get => frameRate;
        set
        {
            var valid = double.IsFinite(value) && value > 0 ? value : 30;
            if (SetProperty(ref frameRate, valid))
            {
                OnPropertyChanged(nameof(CurrentFrame));
                OnPropertyChanged(nameof(FrameCount));
                OnPropertyChanged(nameof(FrameText));
            }
        }
    }

    public int CurrentFrame => (int)Math.Round(CurrentTime * FrameRate);
    public int FrameCount => (int)Math.Round(Duration * FrameRate);
    public string TimeText => $"{Format(CurrentTime)} / {Format(Duration)}";
    public string FrameText => $"frame {CurrentFrame} / {FrameCount}";
    public string SpeedText => $"{Speed:0.##}×";

    partial void OnCurrentTimeChanged(double value)
    {
        var clamped = double.IsFinite(value) ? Math.Clamp(value, 0, Math.Max(0, Duration)) : 0;
        if (value != clamped) { CurrentTime = clamped; return; }
        OnPropertyChanged(nameof(CurrentFrame));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(FrameText));
    }

    partial void OnDurationChanged(double value)
    {
        CurrentTime = Math.Clamp(CurrentTime, 0, Math.Max(0, value));
        OnPropertyChanged(nameof(RangeEnd));
        OnPropertyChanged(nameof(RangeText));
        OnPropertyChanged(nameof(FrameCount));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(FrameText));
    }

    partial void OnSpeedChanged(double value) => OnPropertyChanged(nameof(SpeedText));

    partial void OnIsPlayingChanged(bool value)
    {
        if (value)
        {
            clock.Restart();
            lastTick = 0;
            if (!rendering) { CompositionTarget.Rendering += Tick; rendering = true; }
        }
        else
        {
            clock.Stop();
            if (rendering) { CompositionTarget.Rendering -= Tick; rendering = false; }
        }
    }

    [RelayCommand]
    private void Play()
    {
        if (Duration <= 0) return;
        if (CurrentTime >= RangeEnd || CurrentTime < RangeStart) CurrentTime = RangeStart;
        IsPlaying = true;
    }

    [RelayCommand] private void Pause() => IsPlaying = false;

    [RelayCommand]
    private void TogglePlay()
    {
        if (IsPlaying) Pause(); else Play();
    }

    [RelayCommand]
    private void StepFrame()
    {
        Pause();
        CurrentTime = Math.Min(Duration, (CurrentFrame + 1) / FrameRate);
    }

    [RelayCommand]
    private void StepBack()
    {
        Pause();
        CurrentTime = Math.Max(0, (CurrentFrame - 1) / FrameRate);
    }

    // With a range: first press goes to the range edge, second to the clip edge.
    [RelayCommand] private void GoToStart() { Pause(); CurrentTime = HasRange && CurrentTime > RangeStart ? RangeStart : 0; }
    [RelayCommand] private void GoToEnd() { Pause(); CurrentTime = HasRange && CurrentTime < RangeEnd ? RangeEnd : Duration; }

    [RelayCommand]
    private void CycleSpeed()
    {
        var i = Array.IndexOf(Speeds, Speed);
        Speed = Speeds[(i + 1) % Speeds.Length];
    }

    private void Tick(object? sender, EventArgs args)
    {
        var now = clock.Elapsed.TotalSeconds;
        var next = CurrentTime + (now - lastTick) * Speed;
        lastTick = now;
        var start = RangeStart;
        var end = RangeEnd;
        if (next >= end)
        {
            if (Loop && end > start) next = start + (next - start) % (end - start);
            else { next = end; Pause(); }
        }
        CurrentTime = next;
    }

    private static string Format(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds / 10:00}";
    }

    public void Dispose() => Pause();
}
