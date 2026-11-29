using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;

namespace StopwatchOverlay.Desktop.Controls;

public partial class ControllerDigitFacePicker : ListBox
{
    private static readonly IBrush DigitInk = Brush.Parse("#FFF0D3");

    public ControllerDigitFacePicker()
    {
        InitializeComponent();
        FontFamily = ClockPickerPresentation.Body;
        ItemTemplate = new FuncDataTemplate<NikaThemeOption>((face, _) =>
        {
            var sample = new ControllerPixelDigits { Text = "00:24:18", FontSize = 54, Foreground = DigitInk };
            sample.SelectLargeFace(face.Id);
            return sample;
        });
        ItemsSource = NikaThemeCatalog.LargeClockDigits;
    }

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        if (container is not ListBoxItem tile || item is not NikaThemeOption face) return;

        tile.Tag = face.Name.Split('·').Last().Replace(" (default)", "").Trim();
        tile.Classes.Set("defaultFace", face.Id == NikaThemeCatalog.DefaultLargeClockDigits);
        AutomationProperties.SetName(tile, face.Name);
    }
}
