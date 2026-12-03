using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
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

public sealed record RigChoice(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public override string ToString() => Name;
}

public partial class MainViewModel : ObservableObject
{
    private readonly IDesktopServices services;
    private readonly IMotionPreview preview;
    private readonly AppSettings settings;
    private WorkerClient? worker;
    private string? outputDirectory;
    private string? projectPath;
    private string projectName = "Untitled";
    private bool loading;
    private double sourceDuration;
    [ObservableProperty] private bool isDirty;
    [ObservableProperty] private bool hasResult;
    [ObservableProperty] private Uri? sourceVideo;
    [ObservableProperty] private double sourceTime;
    [ObservableProperty] private string clipName = "clip_01";
    [ObservableProperty] private string clipExportStatus = "";
    [ObservableProperty] private AnimationClip? selectedClip;
    public string WindowTitle => $"Sablewren Animation Studio v1.0 - {projectName}{(IsDirty ? " *" : "")}";
    public string TrimText
    {
        get
        {
            if (Job.TrimStart == 0 && Job.TrimEnd is null) return "Whole video";
            var end = Job.TrimEnd ?? (sourceDuration > 0 ? sourceDuration : (double?)null);
            return end is double value ? $"Trim {Format(Job.TrimStart)} to {Format(value)} ({value - Job.TrimStart:0.0} s)" : $"Trim from {Format(Job.TrimStart)} to end";
        }
    }
    public bool CanEdit => !Job.IsRunning;
    public event EventHandler? VideoPlaybackChanged;
    public JobViewModel Job { get; } = new();
    public LogViewModel Log { get; } = new();
    public PlaybackViewModel Playback { get; } = new();
    public ObservableCollection<RigChoice> KnownRigs { get; } = [];
    public ObservableCollection<AnimationClip> Clips { get; } = [];
    public RigChoice? SelectedRig
    {
        get => KnownRigs.FirstOrDefault(r => string.Equals(r.Path, Job.RigPath, StringComparison.OrdinalIgnoreCase));
        set { if (value is not null) Job.RigPath = value.Path; }
    }
    public RigChoice? SelectedActor2Rig
    {
        get => KnownRigs.FirstOrDefault(r => string.Equals(r.Path, Job.Actor2RigPath, StringComparison.OrdinalIgnoreCase));
        set { if (value is not null) Job.Actor2RigPath = value.Path; }
    }
    public double SourceOffset { get; private set; }
    public MainViewModel(IMotionPreview preview, IDesktopServices services)
    {
        this.preview = preview; this.services = services;
        try { settings = services.LoadSettings(); }
        catch (Exception ex) when (ex is IOException or JsonException) { settings = new(); Log.Add($"Settings could not be loaded: {ex.Message}", "warning"); }
        RefreshKnownRigs();
        Playback.PropertyChanged += PlaybackChanged;
        Job.PropertyChanged += JobChanged;
        Clips.CollectionChanged += (_, _) => MarkDirty();
        if (settings.LastProject is { } last)
        {
            try { LoadProject(last); }
            catch (Exception ex) { Log.Add($"Cannot reopen project: {ex.Message}", "warning"); ApplyProject(new()); }
        }
        else ApplyProject(new());
    }
    partial void OnIsDirtyChanged(bool value) => OnPropertyChanged(nameof(WindowTitle));
    partial void OnSelectedClipChanged(AnimationClip? value)
    {
        if (value is null || !HasResult) return;
        Playback.SetRange(value.StartS, value.EndS); Playback.CurrentTime = value.StartS; ClipName = value.Name;
    }
    private void MarkDirty() { if (!loading) IsDirty = true; }
    private void RefreshKnownRigs()
    {
        KnownRigs.Clear();
        try
        {
            var repository = WorkerLocator.FindRepository(settings.RepoPath);
            settings.ApplyRepositoryDefaults(repository);
            var mannequin = Path.Combine(repository, "test_assets", "models", "mannequin.fbx");
            if (File.Exists(mannequin)) KnownRigs.Add(new(Path.GetFullPath(mannequin)));
        }
        catch (DirectoryNotFoundException ex) { Log.Add(ex.Message, "warning"); }
        foreach (var rig in settings.RecentRigs.Concat(new[] { Job.RigPath, Job.Actor2RigPath }).Where(p => !string.IsNullOrWhiteSpace(p)))
            if (!KnownRigs.Any(r => string.Equals(r.Path, rig, StringComparison.OrdinalIgnoreCase))) KnownRigs.Add(new(rig));
        OnPropertyChanged(nameof(SelectedRig)); OnPropertyChanged(nameof(SelectedActor2Rig));
    }
    private void JobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Job.IsRunning))
        {
            OnPropertyChanged(nameof(CanEdit));
            RunCommand.NotifyCanExecuteChanged(); CancelCommand.NotifyCanExecuteChanged(); ExportClipsCommand.NotifyCanExecuteChanged();
            NewProjectCommand.NotifyCanExecuteChanged(); OpenProjectCommand.NotifyCanExecuteChanged();
            SaveCommand.NotifyCanExecuteChanged(); SaveAsCommand.NotifyCanExecuteChanged();
        }
        if (e.PropertyName is nameof(Job.SourcePath) or nameof(Job.RigPath) or nameof(Job.Actor2RigPath) or nameof(Job.MaxPeople) or
            nameof(Job.PropMode) or nameof(Job.PropGrip) or nameof(Job.PropLengthM) or nameof(Job.PropActorId) or nameof(Job.TrimStart) or nameof(Job.TrimEnd)) MarkDirty();
        if (e.PropertyName is nameof(Job.TrimStart) or nameof(Job.TrimEnd)) OnPropertyChanged(nameof(TrimText));
        if (e.PropertyName is nameof(Job.RigPath) or nameof(Job.Actor2RigPath)) RefreshKnownRigs();
        if (e.PropertyName == nameof(Job.SourcePath) && !loading) EnterSourceMode();
    }
    private void PlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Playback.CurrentTime))
        {
            if (HasResult) preview.ShowTime(Playback.CurrentTime);
            SourceTime = SourceOffset + Playback.CurrentTime;
        }
        if (!loading && !HasResult && e.PropertyName is nameof(Playback.InPoint) or nameof(Playback.OutPoint) or nameof(Playback.HasRange))
        {
            Job.TrimStart = Playback.InPoint ?? 0; Job.TrimEnd = Playback.OutPoint;
        }
        if (e.PropertyName is nameof(Playback.CurrentTime) or nameof(Playback.IsPlaying) or nameof(Playback.Speed)) VideoPlaybackChanged?.Invoke(this, EventArgs.Empty);
    }
    private void EnterSourceMode()
    {
        ClipExportStatus = "";
        Playback.PauseCommand.Execute(null); preview.Clear(); HasResult = false; outputDirectory = null;
        SourceOffset = 0; sourceDuration = 0; Playback.ClearRangeCommand.Execute(null); Playback.Duration = 0; Playback.FrameRate = 30; Playback.CurrentTime = 0;
        SourceVideo = File.Exists(Job.SourcePath) ? new Uri(Path.GetFullPath(Job.SourcePath)) : null;
        SourceTime = 0; ExportClipsCommand.NotifyCanExecuteChanged();
    }
    public void SourceOpened(double duration)
    {
        sourceDuration = duration; OnPropertyChanged(nameof(TrimText));
        if (HasResult) return;
        loading = true;
        try
        {
            Playback.Duration = duration; Playback.FrameRate = 30;
            if (Job.TrimEnd is double end) Playback.SetRange(Job.TrimStart, Math.Min(end, duration));
            else if (Job.TrimStart > 0) Playback.InPoint = Math.Min(Job.TrimStart, duration);
        }
        finally { loading = false; }
    }
    [RelayCommand] private void ClearSourceTrim()
    {
        Job.TrimStart = 0; Job.TrimEnd = null;
        if (!HasResult) Playback.ClearRangeCommand.Execute(null);
    }
    [RelayCommand] private void PickVideo()
    {
        if (services.PickVideo() is not { } path) return;
        Clips.Clear(); Job.TrimStart = 0; Job.TrimEnd = null;
        if (Job.SourcePath == path) EnterSourceMode(); else Job.SourcePath = path;
    }
    [RelayCommand] private void PickRig() { if (services.PickRig() is { } path) { Job.RigPath = path; RememberRigs(); } }
    [RelayCommand] private void PickActor2Rig() { if (services.PickRig() is { } path) { Job.Actor2RigPath = path; RememberRigs(); } }
    private void RememberRigs()
    {
        foreach (var path in new[] { Job.RigPath, Job.HasSecondActor ? Job.Actor2RigPath : "" }.Where(File.Exists)) settings.RememberRig(path);
        services.SaveSettings(settings); RefreshKnownRigs();
    }
    [RelayCommand] private void Settings()
    {
        try { services.EditSettings(settings); RefreshKnownRigs(); }
        catch (Exception ex) { Log.Add($"Settings: {ex.Message}", "error"); }
    }
    public bool TryLeaveProject()
    {
        if (!IsDirty) return true;
        return services.AskSave() switch { MessageBoxResult.Yes => SaveProject(false), MessageBoxResult.No => true, _ => false };
    }
    [RelayCommand(CanExecute = nameof(CanRun))] private void NewProject() { if (TryLeaveProject()) { projectPath = null; ApplyProject(new()); settings.LastProject = null; services.SaveSettings(settings); } }
    [RelayCommand(CanExecute = nameof(CanRun))] private void OpenProject()
    {
        if (services.PickProject() is not { } path || !TryLeaveProject()) return;
        try { LoadProject(path); }
        catch (Exception ex) { Log.Add($"Cannot open project: {ex.Message}", "error"); }
    }
    private void LoadProject(string path)
    {
        var document = ProjectDocument.Load(path);
        ApplyProject(document); projectPath = Path.GetFullPath(path); settings.LastProject = projectPath; services.SaveSettings(settings);
    }
    private void ApplyProject(ProjectDocument document)
    {
        loading = true;
        try
        {
            projectName = document.Name; Job.SourcePath = document.SourcePath ?? "";
            EnterSourceMode(); Job.TrimStart = document.TrimStartS; Job.TrimEnd = document.TrimEndS;
            Job.MaxPeople = document.MaxPeople;
            Job.RigPath = document.ActorRigs.ElementAtOrDefault(0) ?? settings.DefaultRig ?? "";
            Job.Actor2RigPath = document.ActorRigs.ElementAtOrDefault(1) ?? Job.RigPath;
            Job.PropMode = document.Prop.Mode; Job.PropGrip = document.Prop.Grip; Job.PropLengthM = document.Prop.LengthM; Job.PropActorId = document.Prop.ActorId;
            Job.RigError = ""; Job.Actor2RigError = ""; SelectedClip = null; Clips.Clear(); ClipName = "clip_01";
            foreach (var clip in document.Clips) Clips.Add(clip);
            SetNextClipName();
            if (document.RunDir is { } run)
            {
                if (Directory.Exists(run) && File.Exists(Path.Combine(run, "manifest.json")))
                {
                    try { LoadRun(run); }
                    catch (Exception ex)
                    {
                        EnterSourceMode(); Job.TrimStart = document.TrimStartS; Job.TrimEnd = document.TrimEndS;
                        Log.Add($"Saved result cannot be previewed; opened source video instead: {ex.Message}", "warning");
                    }
                }
                else Log.Add("Saved result is missing; opened source video instead.", "warning");
            }
        }
        finally { loading = false; IsDirty = false; OnPropertyChanged(nameof(WindowTitle)); }
    }
    private ProjectDocument CaptureProject() => new()
    {
        Name = projectName, SourcePath = EmptyToNull(Job.SourcePath), TrimStartS = Job.TrimStart, TrimEndS = Job.TrimEnd,
        MaxPeople = Job.MaxPeople, ActorRigs = new[] { Job.RigPath, Job.HasSecondActor ? Job.Actor2RigPath : "" }.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray(),
        Prop = new() { Mode = Job.PropMode, Grip = Job.PropGrip, LengthM = Job.PropLengthM, ActorId = Job.PropActorId }, RunDir = outputDirectory, Clips = Clips.ToArray()
    };
    [RelayCommand(CanExecute = nameof(CanRun))] private void Save() => SaveProject(false);
    [RelayCommand(CanExecute = nameof(CanRun))] private void SaveAs() => SaveProject(true);
    private bool SaveProject(bool saveAs)
    {
        var path = saveAs || projectPath is null ? services.SaveProject(projectName) : projectPath;
        if (path is null) return false;
        try
        {
            var name = Path.GetFileNameWithoutExtension(path);
            (CaptureProject() with { Name = name }).Save(path);
            projectPath = Path.GetFullPath(path); projectName = name; settings.LastProject = projectPath; services.SaveSettings(settings);
            IsDirty = false; OnPropertyChanged(nameof(WindowTitle)); return true;
        }
        catch (Exception ex) { Log.Add($"Cannot save project: {ex.Message}", "error"); return false; }
    }
    [RelayCommand] private void AddClip()
    {
        if (!HasResult || !Playback.HasRange) return;
        var start = Playback.InPoint ?? 0; var end = Playback.OutPoint ?? Playback.Duration;
        if (end <= start) return;
        var clip = new AnimationClip(AnimationClip.UniqueName(ClipName, Clips.Select(c => c.Name)), start, end);
        clip.Validate(); Clips.Add(clip); SelectedClip = clip; SetNextClipName(); ExportClipsCommand.NotifyCanExecuteChanged();
    }
    private void SetNextClipName()
    {
        var index = 1;
        while (Clips.Any(c => string.Equals(c.Name, $"clip_{index:00}", StringComparison.OrdinalIgnoreCase))) index++;
        ClipName = $"clip_{index:00}";
    }
    [RelayCommand] private void DeleteClip(AnimationClip? clip) { if (clip is not null) Clips.Remove(clip); ExportClipsCommand.NotifyCanExecuteChanged(); }
    [RelayCommand] private void JumpToClip(AnimationClip? clip)
    {
        if (clip is null) return;
        SelectedClip = clip; Playback.SetRange(clip.StartS, clip.EndS); Playback.CurrentTime = clip.StartS;
    }
    [RelayCommand] private void RenameClip(AnimationClip? clip)
    {
        if (clip is null) return;
        var replacement = clip with { Name = AnimationClip.UniqueName(ClipName, Clips.Where(c => c != clip).Select(c => c.Name)) };
        Clips[Clips.IndexOf(clip)] = replacement; SelectedClip = replacement;
    }
    private bool CanRun() => !Job.IsRunning;
    private bool CanCancel() => Job.IsRunning;
    private bool CanExportClips() => !Job.IsRunning && HasResult && Clips.Count > 0;
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        Job.IsRunning = true; Playback.PauseCommand.Execute(null); Job.Progress = 0; Job.RigError = ""; Job.Actor2RigError = "";
        try
        {
            if (!File.Exists(Job.SourcePath) || !File.Exists(Job.RigPath)) throw new InvalidDataException("Choose an existing source video and rig FBX.");
            if (Job.MaxPeople == 2 && !File.Exists(Job.Actor2RigPath)) throw new InvalidDataException("Choose an existing Actor 2 rig FBX.");
            var id = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
            var run = Path.Combine(AppSettings.RunsDirectory, id); Directory.CreateDirectory(run);
            var job = new JobDocument(id, Path.GetFullPath(Job.SourcePath), run)
            {
                TrimStartS = Job.TrimStart, TrimEndS = Job.TrimEnd, RigPath = Path.GetFullPath(Job.RigPath),
                SchemaVersion = "job/1.1", MaxPeople = Job.MaxPeople,
                ActorRigs = Job.MaxPeople == 2 ? [Path.GetFullPath(Job.RigPath), Path.GetFullPath(Job.Actor2RigPath)] : [Path.GetFullPath(Job.RigPath)],
                Prop = new() { Mode = Job.PropMode, Grip = Job.PropGrip, LengthM = Job.PropLengthM, ActorId = Job.PropActorId },
                BlenderPath = EmptyToNull(settings.BlenderPath), ModelPath = EmptyToNull(settings.ModelPath)
            };
            job.Validate(); var path = Path.Combine(run, "job.json"); ContractJson.Write(path, job);
            RememberRigs();
            if (await ExecuteWorkerAsync(WorkerLocator.Locate(settings, path), id))
            {
                Clips.Clear(); LoadRun(run); MarkDirty();
            }
        }
        catch (Exception ex) { Job.Stage = "Failed"; Log.Add(ex.Message, "error"); }
        finally { Job.IsRunning = false; }
    }
    [RelayCommand(CanExecute = nameof(CanExportClips))]
    private async Task ExportClipsAsync()
    {
        if (outputDirectory is not { } run) return;
        var count = Clips.Count;
        ClipExportStatus = "Exporting clips\u2026";
        Job.IsRunning = true; Playback.PauseCommand.Execute(null); Job.Progress = 0;
        try
        {
            var path = Path.Combine(run, "clips.json"); ContractJson.Write(path, new { Clips = Clips.ToArray() });
            var job = ContractJson.Read<JobDocument>(Path.Combine(run, "job.json"));
            if (await ExecuteWorkerAsync(WorkerLocator.LocateClipExport(settings, run, path), job.JobId, true))
            {
                ClipExportStatus = $"Exported {count} clips";
                services.Open(Path.Combine(run, "exports", "clips"));
            }
        }
        catch (Exception ex) { ClipExportStatus = ex.Message; Job.Stage = "Failed"; Log.Add(ex.Message, "error"); }
        finally { Job.IsRunning = false; }
    }
    private async Task<bool> ExecuteWorkerAsync(WorkerCommand command, string id, bool clipExport = false)
    {
        worker = WorkerClient.Start(command, id); var activeWorker = worker;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        var stderrCount = 0;
        void FlushStderr()
        {
            var lines = activeWorker.StandardError;
            while (stderrCount < lines.Length)
            {
                var line = lines[stderrCount++]; Log.Add(line, "stderr");
                var profileError = line.IndexOf("rig does not match profile", StringComparison.OrdinalIgnoreCase);
                if (profileError >= 0)
                {
                    var message = line[profileError..];
                    if (line.Contains("a1:", StringComparison.OrdinalIgnoreCase)) Job.Actor2RigError = message;
                    else Job.RigError = message;
                }
            }
        }
        timer.Tick += (_, _) => FlushStderr(); timer.Start();
        try
        {
            await foreach (var item in activeWorker.ReadEventsAsync())
            {
                Log.Add(JsonSerializer.Serialize(item, ContractJson.Options), item.Type == "error" ? "error" : item.Type == "warning" ? "warning" : "info");
                if (item.Type == "progress") { Job.Stage = item.Stage ?? "Working"; Job.Progress = item.Payload<ProgressData>().Fraction; }
                else if (!item.IsKnown) Log.Add($"Unknown event type: {item.Type}", "warning");
            }
            var result = await activeWorker.Completion; FlushStderr();
            foreach (var issue in result.ProtocolIssues) Log.Add(issue, "error");
            Job.Stage = result.Succeeded ? "Completed" : result.ExitCode == 2 ? "Cancelled" : $"Failed (exit {result.ExitCode})";
            if (clipExport && !result.Succeeded)
                ClipExportStatus = result.TerminalEvent?.Type == "error"
                    ? result.TerminalEvent.Payload<ErrorData>().Message
                    : result.ProtocolIssues.FirstOrDefault() ?? Job.Stage;
            if (result.Succeeded) Job.Progress = 1;
            return result.Succeeded;
        }
        finally { timer.Stop(); await activeWorker.DisposeAsync(); worker = null; }
    }
    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    [RelayCommand(CanExecute = nameof(CanCancel))] private async Task CancelAsync()
    {
        try { if (worker is not null) await worker.CancelAsync(); }
        catch (Exception ex) { Log.Add($"Cancel: {ex.Message}", "error"); }
    }
    [RelayCommand] private void OpenOutput()
    {
        try { if (outputDirectory is { } run && Directory.Exists(Path.Combine(run, "exports"))) services.Open(Path.Combine(run, "exports")); }
        catch (Exception ex) { Log.Add(ex.Message, "error"); }
    }
    private void LoadRun(string directory)
    {
        Playback.PauseCommand.Execute(null);
        var manifestPath = Path.Combine(directory, "manifest.json");
        var manifest = RunManifest.Load(manifestPath);
        var scene = RunScene.Load(manifestPath); var clip = scene.Actors[0].Clip;
        preview.LoadScene(new PreviewScene(scene.Actors.Select(a => new PreviewActor(a.ActorId, a.DisplayName, a.Clip)
        {
            Props = (a.Clip.Document.Props ?? []).Select(p => new PreviewProp(p.PropId, p.Kind, p.LengthM,
                a.Clip.Document.Samples.TimeS, p.Samples.TranslationM.Select(MotionClip.Vector).ToArray(),
                p.Samples.RotationXyzw.Select(MotionClip.Rotation).ToArray(), p.Samples.Status)).ToArray()
        }).ToArray(), scene.PreviewGlbPath));
        HasResult = true; outputDirectory = directory; Playback.ClearRangeCommand.Execute(null);
        Playback.Duration = scene.Actors.Max(a => a.Clip.Duration); Playback.FrameRate = clip.FrameRate;
        SourceOffset = clip.Document.Timing.TrimStartS;
        var raw = manifest.Artifacts.FirstOrDefault(a => a.Kind == "raw_landmarks");
        if (raw is not null) SourceOffset = RunSource.FirstSourceTime(RunManifest.ArtifactPath(manifestPath, raw), SourceOffset);
        Playback.CurrentTime = 0; SourceTime = SourceOffset; preview.ShowTime(0);
        ExportClipsCommand.NotifyCanExecuteChanged(); VideoPlaybackChanged?.Invoke(this, EventArgs.Empty);
    }
    private static string Format(double value) => TimeSpan.FromSeconds(value).ToString(@"mm\:ss\.ff");
    public async Task ShutdownAsync()
    {
        Playback.Dispose();
        if (worker is not null) await worker.CancelAsync();
    }
}
