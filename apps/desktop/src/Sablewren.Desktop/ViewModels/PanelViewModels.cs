using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
namespace Sablewren.Desktop.ViewModels;
public sealed record LogEntry(string Text, string Level);
public sealed record SettingChoice(string Value, string Label)
{
    public override string ToString() => Label;
}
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
    public string SourceName => string.IsNullOrEmpty(SourcePath) ? "Choose a video" : Path.GetFileName(SourcePath);
    public string RigName => string.IsNullOrEmpty(RigPath) ? "Choose a rig" : Path.GetFileName(RigPath);
    public string Actor2RigName => string.IsNullOrEmpty(Actor2RigPath) ? "Choose a rig" : Path.GetFileName(Actor2RigPath);
    [ObservableProperty] private string rigError = "";
    [ObservableProperty] private string actor2RigError = "";
    public bool ObjectEnabled { get => PropMode == "from_hands"; set => PropMode = value ? "from_hands" : "off"; }
    partial void OnPropModeChanged(string value) => OnPropertyChanged(nameof(ObjectEnabled));
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceName))]
    private string sourcePath = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RigName))]
    private string rigPath = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Actor2RigName))]
    private string actor2RigPath = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActorChoices))]
    [NotifyPropertyChangedFor(nameof(HasSecondActor))]
    private int maxPeople = 1;
    [ObservableProperty] private string propMode = "off";
    [ObservableProperty] private string propGrip = "auto";
    [ObservableProperty] private double propLengthM = 0.9;
    [ObservableProperty] private string propActorId = "a0";
    public int[] PeopleChoices { get; } = [1, 2];
    public SettingChoice[] GripChoices { get; } = [new("auto", "Auto"), new("two_hand", "Two hands"), new("right_hand", "Right hand"), new("left_hand", "Left hand")];
    public SettingChoice[] ActorChoices => MaxPeople == 2 ? [new("a0", "Actor 1"), new("a1", "Actor 2")] : [new("a0", "Actor 1")];
    public bool HasSecondActor => MaxPeople == 2;
    partial void OnMaxPeopleChanged(int value)
    {
        if (value == 1) PropActorId = "a0";
    }
    [ObservableProperty] private double trimStart;
    [ObservableProperty] private double? trimEnd;
    [ObservableProperty] private bool isRunning;
    [ObservableProperty] private string stage = "Ready";
    [ObservableProperty] private double progress;
}
