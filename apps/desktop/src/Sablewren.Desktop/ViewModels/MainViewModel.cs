using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sablewren.Core.Contracts;
using Sablewren.Core.Motion;
using Sablewren.Core.Settings;
using Sablewren.Core.Worker;
using Sablewren.Desktop.Services;
using Sablewren.Desktop.Timeline;
using Sablewren.Desktop.Viewport;
namespace Sablewren.Desktop.ViewModels;
public partial class MainViewModel : ObservableObject
{
    private readonly DesktopServices services;
    private readonly IMotionPreview preview;
    private readonly AppSettings settings;
    private WorkerClient? worker;
    private string? outputDirectory;
    [ObservableProperty] private Uri? sourceVideo;
    [ObservableProperty] private double sourceTime;
    public event EventHandler? VideoPlaybackChanged;
    public JobViewModel Job { get; } = new();
    public RunListViewModel History { get; } = new();
    public LogViewModel Log { get; } = new();
    public PlaybackViewModel Playback { get; } = new();
    public double SourceOffset { get; private set; }
    public MainViewModel(IMotionPreview preview, DesktopServices services)
    {
        this.preview = preview; this.services = services;
        try { settings = AppSettings.Load(); }
        catch (Exception ex) when (ex is IOException or JsonException) { settings = new(); Log.Add($"Settings could not be loaded: {ex.Message}", "warning"); }
        try { settings.ApplyRepositoryDefaults(WorkerLocator.FindRepository(settings.RepoPath)); }
        catch (DirectoryNotFoundException ex) { Log.Add(ex.Message, "warning"); }
        Job.SourcePath = settings.LastVideo ?? ""; Job.RigPath = settings.DefaultRig ?? "";
        Job.Actor2RigPath = Job.RigPath;
        Playback.PropertyChanged += PlaybackChanged;
        History.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(History.SelectedRun)) LoadSelectedRun(); };
        Job.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Job.IsRunning)) { RunCommand.NotifyCanExecuteChanged(); CancelCommand.NotifyCanExecuteChanged(); } };
        RefreshRuns();
    }
    private void PlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Playback.CurrentTime))
        {
            preview.ShowTime(Playback.CurrentTime);
            SourceTime = SourceOffset + Playback.CurrentTime;
        }
        if (e.PropertyName is nameof(Playback.CurrentTime) or nameof(Playback.IsPlaying) or nameof(Playback.Speed)) VideoPlaybackChanged?.Invoke(this, EventArgs.Empty);
    }
    [RelayCommand] private void PickVideo() { if (services.PickVideo() is { } path) Job.SourcePath = path; }
    [RelayCommand] private void PickRig() { if (services.PickRig() is { } path) Job.RigPath = path; }
    [RelayCommand] private void PickActor2Rig() { if (services.PickRig() is { } path) Job.Actor2RigPath = path; }
    [RelayCommand] private void Settings()
    {
        try { services.EditSettings(settings); Job.RigPath = settings.DefaultRig ?? Job.RigPath; }
        catch (Exception ex) { Log.Add($"Settings: {ex.Message}", "error"); }
    }
    [RelayCommand] private void RefreshRuns() => History.Refresh(message => Log.Add(message, "warning"));
    private bool CanRun() => !Job.IsRunning;
    private bool CanCancel() => Job.IsRunning;
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        Job.IsRunning = true; Playback.PauseCommand.Execute(null); Job.Progress = 0;
        try
        {
            if (!File.Exists(Job.SourcePath) || !File.Exists(Job.RigPath)) throw new InvalidDataException("Choose an existing source video and rig FBX.");
            if (Job.MaxPeople == 2 && !File.Exists(Job.Actor2RigPath)) throw new InvalidDataException("Choose an existing Actor 2 rig FBX.");
            var slug = string.Concat(Path.GetFileNameWithoutExtension(Job.SourcePath).Select(c => char.IsLetterOrDigit(c) ? c : '-'));
            var id = $"{DateTime.Now:yyyyMMdd-HHmmss}-{slug}-{Guid.NewGuid():N}";
            outputDirectory = Path.Combine(AppSettings.RunsDirectory, id);
            Directory.CreateDirectory(outputDirectory);
            var job = new JobDocument(id, Path.GetFullPath(Job.SourcePath), outputDirectory)
            {
                TrimStartS = Job.TrimStart, TrimEndS = Job.TrimEnd, RigPath = Path.GetFullPath(Job.RigPath),
                SchemaVersion = "job/1.1", MaxPeople = Job.MaxPeople,
                ActorRigs = Job.MaxPeople == 2 ? [Path.GetFullPath(Job.RigPath), Path.GetFullPath(Job.Actor2RigPath)] : [Path.GetFullPath(Job.RigPath)],
                Prop = new() { Mode = Job.PropMode, Grip = Job.PropGrip, LengthM = Job.PropLengthM, ActorId = Job.PropActorId },
                BlenderPath = EmptyToNull(settings.BlenderPath), ModelPath = EmptyToNull(settings.ModelPath)
            };
            job.Validate();
            var path = Path.Combine(outputDirectory, "job.json"); ContractJson.Write(path, job);
            settings.LastVideo = job.SourcePath; settings.DefaultRig = job.RigPath; settings.Save();
            worker = WorkerClient.Start(WorkerLocator.Locate(settings, path), id);
            var activeWorker = worker;
            var diagnosticTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            var stderrCount = 0;
            void FlushStderr() { var lines = activeWorker.StandardError; while (stderrCount < lines.Length) Log.Add(lines[stderrCount++], "stderr"); }
            diagnosticTimer.Tick += (_, _) => FlushStderr(); diagnosticTimer.Start();
            try
            {
                await foreach (var item in activeWorker.ReadEventsAsync())
                {
                    Log.Add(JsonSerializer.Serialize(item, ContractJson.Options), item.Type == "error" ? "error" : item.Type == "warning" ? "warning" : "info");
                    if (item.Type == "progress") { Job.Stage = item.Stage ?? "Working"; Job.Progress = item.Payload<ProgressData>().Fraction; }
                    else if (!item.IsKnown) Log.Add($"Unknown event type: {item.Type}", "warning");
                }
                var result = await activeWorker.Completion;
                FlushStderr();
                foreach (var issue in result.ProtocolIssues) Log.Add(issue, "error");
                Job.Stage = result.Succeeded ? "Completed" : result.ExitCode == 2 ? "Cancelled" : $"Failed (exit {result.ExitCode})";
                if (result.Succeeded)
                {
                    Job.Progress = 1; RefreshRuns();
                    History.SelectedRun = History.Runs.FirstOrDefault(r => r.Manifest.JobId == id);
                }
            }
            finally { diagnosticTimer.Stop(); await activeWorker.DisposeAsync(); worker = null; }
        }
        catch (Exception ex) { Job.Stage = "Failed"; Log.Add(ex.Message, "error"); }
        finally { Job.IsRunning = false; }
    }
    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    [RelayCommand(CanExecute = nameof(CanCancel))] private async Task CancelAsync()
    {
        try { if (worker is not null) await worker.CancelAsync(); }
        catch (Exception ex) { Log.Add($"Cancel: {ex.Message}", "error"); }
    }
    [RelayCommand] private void OpenOutput()
    {
        try
        {
            var path = History.SelectedRun?.Directory ?? outputDirectory;
            if (path is not null && Directory.Exists(path)) services.Open(path);
        }
        catch (Exception ex) { Log.Add(ex.Message, "error"); }
    }
    private void LoadSelectedRun()
    {
        Playback.PauseCommand.Execute(null); preview.Clear(); SourceVideo = null; Playback.Duration = 0; SourceOffset = 0;
        var run = History.SelectedRun;
        if (run is null) return;
        try
        {
            var scene = RunScene.Load(run.ManifestPath);
            var clip = scene.Actors[0].Clip;
            preview.LoadScene(new PreviewScene(scene.Actors.Select(a => new PreviewActor(a.ActorId, a.DisplayName, a.Clip)
            {
                Props = (a.Clip.Document.Props ?? []).Select(p => new PreviewProp(p.PropId, p.Kind, p.LengthM,
                    a.Clip.Document.Samples.TimeS, p.Samples.TranslationM.Select(MotionClip.Vector).ToArray(),
                    p.Samples.RotationXyzw.Select(MotionClip.Rotation).ToArray(), p.Samples.Status)).ToArray()
            }).ToArray(), scene.PreviewGlbPath));
            Playback.Duration = scene.Actors.Max(a => a.Clip.Duration); Playback.FrameRate = clip.FrameRate;
            SourceOffset = clip.Document.Timing.TrimStartS;
            var jobPath = Path.Combine(run.Directory, "job.json");
            if (File.Exists(jobPath))
            {
                var job = ContractJson.Read<JobDocument>(jobPath);
                string? workerDirectory = null;
                if (!Path.IsPathFullyQualified(job.SourcePath))
                {
                    try { workerDirectory = Path.Combine(WorkerLocator.FindRepository(settings.RepoPath), "python"); }
                    catch (DirectoryNotFoundException ex) { Log.Add(ex.Message, "warning"); }
                }
                var source = RunSource.Resolve(job.SourcePath, run.Directory, workerDirectory);
                if (source is not null) SourceVideo = new Uri(source);
                else Log.Add("Source video is unavailable for this run.", "warning");
            }
            else Log.Add("This run has no saved job.json; source video is unavailable.", "warning");
            // Exact source offset when trim falls between source PTS.
            var raw = run.Manifest.Artifacts.FirstOrDefault(a => a.Kind == "raw_landmarks");
            if (raw is not null)
            {
                SourceOffset = RunSource.FirstSourceTime(RunManifest.ArtifactPath(run.ManifestPath, raw), SourceOffset);
            }
            Playback.CurrentTime = 0; SourceTime = SourceOffset; preview.ShowTime(0);
            VideoPlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { Log.Add($"Cannot preview run: {ex.Message}", "error"); }
    }
    public async Task ShutdownAsync()
    {
        Playback.Dispose();
        if (worker is not null) await worker.CancelAsync();
    }
}
