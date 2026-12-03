using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;
using Sablewren.Core.Settings;
namespace Sablewren.Desktop.Services;
public interface IDesktopServices
{
    AppSettings LoadSettings();
    void SaveSettings(AppSettings settings);
    string? PickProject();
    string? SaveProject(string name);
    string? PickVideo();
    string? PickRig();
    MessageBoxResult AskSave();
    void Open(string path);
    void EditSettings(AppSettings settings);
}
public sealed class DesktopServices : IDesktopServices
{
    public AppSettings LoadSettings() => AppSettings.Load();
    public void SaveSettings(AppSettings settings) => settings.Save();
    public string? PickProject() => Pick("Sablewren project|*.sablewren");
    public string? SaveProject(string name)
    {
        var dialog = new SaveFileDialog { Filter = "Sablewren project|*.sablewren", DefaultExt = ".sablewren", FileName = name };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
    public MessageBoxResult AskSave() => MessageBox.Show(Application.Current.MainWindow, "Save changes to this project?", "Sablewren", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
    public string? PickVideo() => Pick("Video|*.mp4;*.mov;*.avi;*.mkv|All files|*.*");
    public string? PickRig() => Pick("FBX rig|*.fbx|All files|*.*");
    private static string? Pick(string filter)
    {
        var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
    public void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    public void EditSettings(AppSettings settings)
    {
        var panel = new StackPanel { Margin = new Thickness(18) };
        var window = new Window { Title = "Sablewren settings", Width = 650, SizeToContent = SizeToContent.Height, Owner = Application.Current.MainWindow, Content = panel, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        foreach (var (label, property) in new[] { ("Repository folder", "RepoPath"), ("Worker executable (blank = auto)", "WorkerPath"), ("Blender executable", "BlenderPath"), ("Pose model path (blank = worker default)", "ModelPath"), ("Default rig", "DefaultRig"), ("Export FPS preference (worker currently exports 30)", "ExportFps") })
        {
            panel.Children.Add(new TextBlock { Text = label });
            var text = new TextBox();
            text.SetBinding(TextBox.TextProperty, new Binding(property) { Source = settings, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            panel.Children.Add(text);
        }
        var save = new Button { Content = "Save and close" };
        save.Click += (_, _) =>
        {
            try { save.Focus(); settings.Save(); window.Close(); }
            catch (Exception ex) { MessageBox.Show(window, ex.Message, "Could not save settings", MessageBoxButton.OK, MessageBoxImage.Error); }
        };
        panel.Children.Add(save);
        window.ShowDialog();
    }
}
