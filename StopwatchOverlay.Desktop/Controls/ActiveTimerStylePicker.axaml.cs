using Avalonia.Controls;

namespace StopwatchOverlay.Desktop.Controls;

public partial class ActiveTimerStylePicker : ListBox
{
    public ActiveTimerStylePicker()
    {
        InitializeComponent();
        FontFamily = ClockPickerPresentation.Body;
    }
}
