using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Sablewren.Desktop.Timeline;

public partial class TimelineControl : UserControl
{
    private Window? window;

    public TimelineControl()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            window = Window.GetWindow(this);
            if (window is not null) window.PreviewKeyDown += OnWindowKeyDown;
        };
        Unloaded += (_, _) =>
        {
            if (window is not null) window.PreviewKeyDown -= OnWindowKeyDown;
            window = null;
        };
    }

    /// <summary>
    /// Transport shortcuts. Ignored for modified chords and whenever an interactive
    /// control has focus (text fields, buttons, toggles, lists), so Space still presses a
    /// focused button and arrows/Home/End still navigate run history.
    /// </summary>
    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not PlaybackViewModel vm) return;
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (Keyboard.FocusedElement is TextBoxBase or ButtonBase or Selector or ListBoxItem
            or ComboBoxItem or Slider) return;
        switch (e.Key)
        {
            case Key.Space: vm.TogglePlayCommand.Execute(null); break;
            case Key.Left: vm.StepBackCommand.Execute(null); break;
            case Key.Right: vm.StepFrameCommand.Execute(null); break;
            case Key.Home: vm.GoToStartCommand.Execute(null); break;
            case Key.End: vm.GoToEndCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }
}
