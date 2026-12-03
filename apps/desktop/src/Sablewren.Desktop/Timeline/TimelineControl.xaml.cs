using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Sablewren.Desktop.Timeline;

public partial class TimelineControl : UserControl
{
    private Window? window;

    private PlaybackViewModel? model;

    public TimelineControl()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (model is not null) model.PropertyChanged -= OnModelChanged;
            model = DataContext as PlaybackViewModel;
            if (model is not null) model.PropertyChanged += OnModelChanged;
            UpdateRange();
        };
        RangeLayer.SizeChanged += (_, _) => UpdateRange();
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

    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaybackViewModel.InPoint) or nameof(PlaybackViewModel.OutPoint)
            or nameof(PlaybackViewModel.Duration)) UpdateRange();
    }

    /// <summary>Places the range fill and markers over the scrubber track.</summary>
    private void UpdateRange()
    {
        // The slider track runs between the thumb centres: 7 px in from each edge (14 px thumb).
        const double inset = 7;
        var width = RangeLayer.ActualWidth - 2 * inset;
        if (model is null || !model.HasRange || model.Duration <= 0 || width <= 0)
        {
            RangeFill.Visibility = InMarker.Visibility = OutMarker.Visibility = Visibility.Collapsed;
            return;
        }
        double X(double t) => inset + Math.Clamp(t / model.Duration, 0, 1) * width;
        var a = X(model.RangeStart);
        var b = X(model.RangeEnd);
        Canvas.SetLeft(RangeFill, a);
        RangeFill.Width = Math.Max(0, b - a);
        RangeFill.Visibility = Visibility.Visible;
        Canvas.SetLeft(InMarker, a - 1);
        InMarker.Visibility = model.InPoint is null ? Visibility.Collapsed : Visibility.Visible;
        Canvas.SetLeft(OutMarker, b - 1);
        OutMarker.Visibility = model.OutPoint is null ? Visibility.Collapsed : Visibility.Visible;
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
            case Key.I: vm.SetInCommand.Execute(null); break;
            case Key.O: vm.SetOutCommand.Execute(null); break;
            case Key.X: vm.ClearRangeCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }
}
