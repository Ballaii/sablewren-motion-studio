using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using Sablewren.Core.Contracts;
using Sablewren.Core.Settings;
namespace Sablewren.Desktop.ViewModels;
public sealed record RunEntry(string ManifestPath, RunManifest Manifest)
{
    public string Title { get; } = MakeTitle(ManifestPath, Manifest);
    public string Directory => Path.GetDirectoryName(ManifestPath)!;
    private static string MakeTitle(string manifestPath, RunManifest manifest)
    {
        var source = "Unknown source";
        try
        {
            var jobPath = Path.Combine(Path.GetDirectoryName(manifestPath)!, "job.json");
            if (File.Exists(jobPath)) source = Path.GetFileName(ContractJson.Read<JobDocument>(jobPath).SourcePath);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { }
        var duration = manifest.Stats?.TryGetValue("duration_s", out var value) == true &&
            value.TryGetDouble(out var seconds) && double.IsFinite(seconds) ? $" · {seconds:0.##} s" : "";
        return $"{File.GetLastWriteTime(manifestPath):yyyy-MM-dd HH:mm} · {source}{duration}";
    }
}
public partial class RunListViewModel : ObservableObject
{
    public ObservableCollection<RunEntry> Runs { get; } = [];
    [ObservableProperty] private RunEntry? selectedRun;
    public void Refresh(Action<string> log)
    {
        Runs.Clear();
        if (!System.IO.Directory.Exists(AppSettings.RunsDirectory)) return;
        foreach (var path in System.IO.Directory.EnumerateFiles(AppSettings.RunsDirectory, "manifest.json", SearchOption.AllDirectories).OrderDescending())
        {
            try { Runs.Add(new(path, RunManifest.Load(path))); }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException) { log($"Cannot read {path}: {ex.Message}"); }
        }
    }
}
public sealed record LogEntry(string Text, string Level);
public sealed class LogViewModel
{
    public ObservableCollection<LogEntry> Entries { get; } = [];
    public void Add(string text, string level = "info")
    {
        Entries.Add(new($"{DateTime.Now:HH:mm:ss} {text}", level));
        if (Entries.Count > 5000) Entries.RemoveAt(0);
    }
}
public partial class JobViewModel : ObservableObject
{
    [ObservableProperty] private string sourcePath = "";
    [ObservableProperty] private string rigPath = "";
    [ObservableProperty] private double trimStart;
    [ObservableProperty] private double? trimEnd;
    [ObservableProperty] private bool isRunning;
    [ObservableProperty] private string stage = "Ready";
    [ObservableProperty] private double progress;
}
