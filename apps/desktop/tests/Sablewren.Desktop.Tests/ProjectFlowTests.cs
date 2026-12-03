using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using Sablewren.Core.Contracts;
using Sablewren.Core.Motion;
using Sablewren.Core.Settings;
using Sablewren.Core.Worker;
using Sablewren.Desktop.Services;
using Sablewren.Desktop.ViewModels;
using Sablewren.Desktop.Viewport;
using Xunit;

namespace Sablewren.Desktop.Tests;

public sealed class ProjectFlowTests
{
    private static void Sta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { failure = ex; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
    [Fact] public void SourceTrimSavesAndReopensWithoutAResult() => Sta(() =>
    {
        using var fixture = new Fixture(); var services = fixture.Services;
        var vm = new MainViewModel(new Preview(), services);
        Assert.Null(vm.SourceVideo); Assert.False(vm.IsDirty);
        vm.PickVideoCommand.Execute(null); vm.SourceOpened(30); vm.Playback.SetRange(8, 22);
        Assert.Equal(8, vm.Job.TrimStart); Assert.Equal(22, vm.Job.TrimEnd);
        Assert.Equal(30, vm.Playback.FrameRate); Assert.Contains("14.0 s", vm.TrimText);
        Assert.True(vm.IsDirty); Assert.EndsWith("*", vm.WindowTitle);
        vm.SaveCommand.Execute(null);
        Assert.False(vm.IsDirty); Assert.Equal(services.SavePath, services.Settings.LastProject);
        var resumed = new MainViewModel(new Preview(), services); resumed.SourceOpened(30);
        Assert.Equal(8, resumed.Playback.InPoint); Assert.Equal(22, resumed.Playback.OutPoint);
        Assert.Equal(new Uri(services.VideoPath!), resumed.SourceVideo); Assert.False(resumed.HasResult);
        resumed.ClearSourceTrimCommand.Execute(null);
        Assert.Equal(0, resumed.Job.TrimStart); Assert.Null(resumed.Job.TrimEnd); Assert.False(resumed.Playback.HasRange);
        vm.Playback.Dispose(); resumed.Playback.Dispose();
    });
    [Fact] public void MissingResultFallsBackToSourceAndLogsAWarning() => Sta(() =>
    {
        using var fixture = new Fixture(); var services = fixture.Services;
        (fixture.Document() with { RunDir = Path.Combine(fixture.Directory, "missing"), TrimStartS = 2, TrimEndS = 4 }).Save(services.SavePath!);
        services.Settings.LastProject = services.SavePath;
        var vm = new MainViewModel(new Preview(), services); vm.SourceOpened(30);
        Assert.False(vm.HasResult); Assert.Equal(2, vm.Playback.InPoint); Assert.Equal(4, vm.Playback.OutPoint);
        Assert.Contains(vm.Log.Entries, e => e.Level == "warning" && e.Text.Contains("missing"));
        Assert.False(vm.IsDirty); vm.Playback.Dispose();
    });
    [Fact] public void ResultRangeEditsClipsWithoutChangingTheSourceTrim() => Sta(() =>
    {
        using var fixture = new Fixture(); var services = fixture.Services;
        var run = fixture.MakeRun();
        (fixture.Document() with { RunDir = run, TrimStartS = 8, TrimEndS = 22 }).Save(services.SavePath!);
        services.Settings.LastProject = services.SavePath;
        var preview = new Preview(); var vm = new MainViewModel(preview, services);
        Assert.True(vm.HasResult); Assert.NotNull(preview.Scene);
        vm.Playback.SetRange(.2, 1.2); vm.ClipName = "slash / 01"; vm.AddClipCommand.Execute(null);
        Assert.Equal("clip_01", vm.ClipName);
        vm.AddClipCommand.Execute(null);
        Assert.Equal(new[] { "slash___01", "clip_01" }, vm.Clips.Select(c => c.Name));
        Assert.Equal("clip_02", vm.ClipName);
        Assert.Equal(8, vm.Job.TrimStart); Assert.Equal(22, vm.Job.TrimEnd);
        vm.ClipName = "ready"; vm.RenameClipCommand.Execute(vm.Clips[0]); Assert.Equal("ready", vm.Clips[0].Name);
        vm.Playback.ClearRangeCommand.Execute(null); vm.JumpToClipCommand.Execute(vm.Clips[0]);
        Assert.Equal(.2, vm.Playback.InPoint); Assert.Equal(1.2, vm.Playback.OutPoint);
        vm.DeleteClipCommand.Execute(vm.Clips[1]); Assert.Single(vm.Clips);
        vm.SaveCommand.Execute(null); var saved = ProjectDocument.Load(services.SavePath!);
        Assert.Single(saved.Clips); Assert.Equal(run, saved.RunDir); Assert.Equal(8, saved.TrimStartS);
        vm.Playback.Dispose();
    });
    [Fact] public void NewProjectHonorsCancelAndDiscardAndBusyCommandsAreDisabled() => Sta(() =>
    {
        using var fixture = new Fixture(); var vm = new MainViewModel(new Preview(), fixture.Services);
        vm.PickVideoCommand.Execute(null); fixture.Services.SaveAnswer = MessageBoxResult.Cancel;
        vm.NewProjectCommand.Execute(null); Assert.NotNull(vm.SourceVideo); Assert.True(vm.IsDirty);
        fixture.Services.SaveAnswer = MessageBoxResult.No; vm.NewProjectCommand.Execute(null);
        Assert.Null(vm.SourceVideo); Assert.False(vm.IsDirty);
        vm.Job.IsRunning = true;
        Assert.False(vm.NewProjectCommand.CanExecute(null)); Assert.False(vm.OpenProjectCommand.CanExecute(null));
        Assert.False(vm.SaveCommand.CanExecute(null)); Assert.False(vm.RunCommand.CanExecute(null)); Assert.True(vm.CancelCommand.CanExecute(null));
        vm.Playback.Dispose();
    });
    [Fact] public void TransientRigDropdownDeselectionKeepsTheChosenPaths() => Sta(() =>
    {
        using var fixture = new Fixture(); var vm = new MainViewModel(new Preview(), fixture.Services);
        var rig = Path.Combine(fixture.Directory, "chosen.fbx");
        vm.Job.RigPath = rig; vm.Job.Actor2RigPath = rig;
        Assert.Equal("chosen.fbx", vm.SelectedRig?.ToString());
        Assert.Equal(rig, vm.SelectedActor2Rig?.Path);
        vm.SelectedRig = null; vm.SelectedActor2Rig = null;
        Assert.Equal(rig, vm.Job.RigPath); Assert.Equal(rig, vm.Job.Actor2RigPath);
        vm.Playback.Dispose();
    });
    [Fact] public void ProjectRigsAreAvailableWithoutRecentSettingsAndNamesSkipExistingClips() => Sta(() =>
    {
        using var fixture = new Fixture(); var services = fixture.Services;
        var first = Path.Combine(fixture.Directory, "Rook.fbx");
        var second = Path.Combine(fixture.Directory, "Other.fbx");
        (fixture.Document() with
        {
            ActorRigs = [first, second], MaxPeople = 2, RunDir = fixture.MakeRun(),
            Clips = [new("clip_01", .1, .2), new("CLIP_02", .2, .3)]
        }).Save(services.SavePath!);
        services.Settings.LastProject = services.SavePath;
        var vm = new MainViewModel(new Preview(), services);
        Assert.Empty(services.Settings.RecentRigs);
        Assert.Equal("Rook.fbx", vm.SelectedRig?.ToString());
        Assert.Equal(second, vm.SelectedActor2Rig?.Path);
        Assert.Equal("clip_03", vm.ClipName);
        vm.Playback.SetRange(.3, .4); vm.AddClipCommand.Execute(null);
        Assert.Equal("clip_04", vm.ClipName);
        vm.Playback.Dispose();
    });
    [Fact] public void ExportFailureAppearsInTheClipsPanel() => Sta(() =>
    {
        using var fixture = new Fixture(); var services = fixture.Services;
        (fixture.Document() with { RunDir = fixture.MakeRun(), Clips = [new("clip_01", .1, .2)] }).Save(services.SavePath!);
        services.Settings.LastProject = services.SavePath;
        var vm = new MainViewModel(new Preview(), services);
        // The saved result deliberately has no job.json: fail before starting a worker.
        vm.ExportClipsCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        Assert.Contains("job.json", vm.ClipExportStatus);
        Assert.False(vm.Job.IsRunning);
        Assert.True(vm.ExportClipsCommand.CanExecute(null));
        vm.Playback.Dispose();
    });
    private sealed class Fixture : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "sablewren-shell-" + Guid.NewGuid().ToString("N"));
        public FakeServices Services { get; }
        public Fixture()
        {
            System.IO.Directory.CreateDirectory(Directory);
            Services = new() { VideoPath = Path.Combine(Directory, "video.mp4"), SavePath = Path.Combine(Directory, "study.sablewren") };
            File.WriteAllText(Services.VideoPath, "synthetic placeholder");
        }
        public ProjectDocument Document() => new() { Name = "study", SourcePath = Services.VideoPath };
        public string MakeRun()
        {
            var run = Path.Combine(Directory, "run"); System.IO.Directory.CreateDirectory(run);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "motion_synthetic_v1.json"), Path.Combine(run, "motion.json"));
            ContractJson.Write(Path.Combine(run, "manifest.json"), new RunManifest("worker/1", "shell-test", [new("motion", "motion.json", "fixture")]));
            return run;
        }
        public void Dispose() => System.IO.Directory.Delete(Directory, true);
    }
    private sealed class FakeServices : IDesktopServices
    {
        public AppSettings Settings { get; } = new() { RepoPath = WorkerLocator.FindRepository() };
        public string? VideoPath { get; init; }
        public string? SavePath { get; init; }
        public MessageBoxResult SaveAnswer { get; set; } = MessageBoxResult.Yes;
        public AppSettings LoadSettings() => Settings;
        public void SaveSettings(AppSettings settings) { }
        public string? PickProject() => SavePath;
        public string? SaveProject(string name) => SavePath;
        public string? PickVideo() => VideoPath;
        public string? PickRig() => null;
        public MessageBoxResult AskSave() => SaveAnswer;
        public void Open(string path) { }
        public void EditSettings(AppSettings settings) { }
    }
    private sealed class Preview : IMotionPreview
    {
        public PreviewScene? Scene { get; private set; }
        public void Load(MotionClip clip) => Scene = PreviewScene.Single(clip);
        public void LoadScene(PreviewScene scene) => Scene = scene;
        public void Clear() => Scene = null;
        public void ShowTime(double seconds) { }
    }
}
