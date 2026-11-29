using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;

namespace StopwatchOverlay.Desktop.Controls;

public partial class ControllerTypographyPicker : ListBox
{
    private static readonly IBrush Ink = Brush.Parse("#132F40");

    public ControllerTypographyPicker()
    {
        InitializeComponent();
        FontFamily = ClockPickerPresentation.Body;
        ItemTemplate = new FuncDataTemplate<NikaThemeOption>((choice, _) =>
        {
            var face = ControllerTypeface.Resolve(choice.Id);
            return new StackPanel
            {
                Margin = new Thickness(10, 7, 10, 6), Spacing = 1,
                Children =
                {
                    new TextBlock { Text = "Programming", FontFamily = face.Heading, FontWeight = FontWeight.Bold, FontSize = 16, Foreground = Ink },
                    new TextBlock { Text = "00:24:18", FontFamily = face.Digits, FontWeight = face.DigitWeight, FontSize = 30, Foreground = Ink }
                }
            };
        });
        ItemsSource = NikaThemeCatalog.Typography;
    }

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        if (container is ListBoxItem tile && item is NikaThemeOption choice)
        {
            tile.Tag = choice.Name;
            AutomationProperties.SetName(tile, choice.Name);
        }
    }
}
