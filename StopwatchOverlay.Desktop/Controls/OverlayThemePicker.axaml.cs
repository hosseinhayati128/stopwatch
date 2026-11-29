using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace StopwatchOverlay.Desktop.Controls;

public partial class OverlayThemePicker : UserControl, IDisposable
{
    private const string PreviewTime = "01:24:18", PreviewProject = "Programming";
    private static readonly IBrush PreviewSurface = Brush.Parse("#263D49");
    private ComboBox? _current;

    internal event Action? BackRequested;

    public OverlayThemePicker()
    {
        InitializeComponent();
        FontFamily = ClockPickerPresentation.Body;
        Back.Click += (_, _) => BackRequested?.Invoke();
        Follow.Click += (_, _) => SelectTheme(OverlayThemeCatalog.FollowApplicationTheme);
        Themes.SelectionChanged += (_, _) =>
        {
            if (Themes.SelectedItem is ListBoxItem { Tag: string theme })
                SelectTheme(theme);
        };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            BackRequested?.Invoke();
        };
    }

    internal void BindSelection(ComboBox current, string applicationTheme, double pageScalePercent)
    {
        foreach (string theme in OverlayThemeCatalog.All.Skip(1))
        {
            var face = new ThemedClockFace { Text = PreviewTime, ProjectName = PreviewProject };
            face.ApplySettings(new AppSettings
            {
                ThemeMode = applicationTheme, OverlayTheme = theme, TextColor = "Theme default",
                BackgroundOpacity = 100, BorderWidth = 1, ShowRecIndicator = false
            });
            face.SetStopwatchPresentationState(new(true, true, false));
            var stage = new Border
            {
                Background = PreviewSurface,
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(9, 4),
                Height = pageScalePercent <= 70 ? 73 : 64,
                Child = new Viewbox { Child = face, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }
            };
            var tile = new ListBoxItem { Content = stage, Tag = theme };
            AutomationProperties.SetName(tile, $"{theme}, {PreviewProject}, {PreviewTime}");
            Themes.Items.Add(tile);
        }
        _current = current;
        current.SelectionChanged += CurrentSelectionChanged;
        RefreshApplicationTheme(applicationTheme);
        SyncSelection();
    }

    internal void RefreshApplicationTheme(string applicationTheme)
    {
        string style = OverlayThemeCatalog.Resolve(OverlayThemeCatalog.FollowApplicationTheme, applicationTheme);
        FollowCaption.Text = $"Uses your current application theme · {style}";
    }

    private void SelectTheme(string theme)
    {
        if (_current != null && !Equals(_current.SelectedItem, theme))
            _current.SelectedItem = theme;
    }

    private void CurrentSelectionChanged(object? sender, SelectionChangedEventArgs e) => SyncSelection();

    private void SyncSelection()
    {
        string selected = OverlayThemeCatalog.Normalize(_current?.SelectedItem as string);
        Follow.IsChecked = selected == OverlayThemeCatalog.FollowApplicationTheme;
        Themes.SelectedItem = Themes.Items.OfType<ListBoxItem>().FirstOrDefault(tile => Equals(tile.Tag, selected));
    }

    public void Dispose()
    {
        if (_current != null)
            _current.SelectionChanged -= CurrentSelectionChanged;
        _current = null;
    }
}
