using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using StopwatchOverlay.Desktop.Controls;

namespace StopwatchOverlay.Desktop.Views;

internal enum PetToolPanel { Stopwatch, Todos }

internal partial class PetToolsPanel : UserControl
{
    private IReadOnlyList<(NoteEntry Entry, int Priority)>? _entries;
    private TodoAppearanceProfile? _todoLook;
    internal event Action<NoteEntry>? CompleteRequested;

    public PetToolsPanel()
    {
        InitializeComponent();
        Time.Click += (_, _) => ShowPanel(TimerPane.IsVisible ? null : PetToolPanel.Stopwatch);
        Todos.Click += (_, _) => ShowPanel(TodoPane.IsVisible ? null : PetToolPanel.Todos);
    }

    internal bool IsShowing(PetToolPanel panel) => panel == PetToolPanel.Stopwatch ? TimerPane.IsVisible : TodoPane.IsVisible;

    internal void ShowPanel(PetToolPanel? panel)
    {
        TimerPane.IsVisible = panel == PetToolPanel.Stopwatch;
        bool showTodos = panel == PetToolPanel.Todos;
        if (showTodos && !TodoPane.IsVisible) ShowTaskRows();
        TodoPane.IsVisible = showTodos;
    }

    internal void ApplyTheme(AppSettings settings)
    {
        string theme = AppThemeCatalog.Normalize(settings.ThemeMode);
        bool nika = theme == AppThemeCatalog.Nika;
        bool pixel = nika ? settings.TodoAppearance.Current.Toolbar == "pixel-controls" :
            theme is AppThemeCatalog.PixelDeckDay or AppThemeCatalog.PixelDeckNight;
        ToolRow.Pixel = pixel;
        ToolRow.InnerBorderBrush = nika ? TodoVisuals.FineGold : null;
        _todoLook = nika ? settings.TodoAppearance.Current : null;
        TodoPane.Pixel = nika ? settings.TodoAppearance.IsPixel : pixel;
        TodoPane.Classes.Set("nika", nika);
        TodoVisuals.Palette(TodoPane, _todoLook);
        TodoEmblem.IsVisible = TodoMap.IsVisible = nika;
        TodoHeaderArt.IsVisible = _todoLook?.EngravedHeader == true;
        if (_todoLook is { } look)
        {
            TodoEmblem.Choice = look.HeaderEmblem;
            TodoMap.Choice = look.Background;
            TodoMural.Apply(look);
            TodoVisuals.StyleButton(Manage, look, primary: true, pixel: pixel);
        }
        else
        {
            TodoMural.IsVisible = false;
            TodoVisuals.ResetStyledButton(Manage);
        }
        if (TodoPane.IsVisible) ShowTaskRows();
        var resources = ToolRow.Resources;
        resources.Clear();
        if (!nika) return;
        resources["OverlayToolbarSurfaceBrush"] = TodoVisuals.Navy;
        resources["OverlayChromeBorderBrush"] = TodoVisuals.Gold;
        resources["OverlayInnerRuleBrush"] = TodoVisuals.Brass;
        resources["OverlayActionForegroundBrush"] = TodoVisuals.Ivory;
        resources["PrimaryActionBrush"] = TodoVisuals.Gold;
        resources["OnActionTextBrush"] = TodoVisuals.Navy;
    }

    internal void Collapse()
    {
        TimerPane.IsVisible = TodoPane.IsVisible = false;
        TodoNotice.IsVisible = false;
    }

    internal void ApplyStopwatchTheme(AppSettings settings)
    {
        PetClockFace.ApplySettings(settings);
        var theme = PetClockFace.EffectiveOverlayTheme;
        var palette = ThemeResources.Load("Overlay/" + ThemeResources.OverlayFile(theme));
        TimerPane.Resources.MergedDictionaries.Clear();
        TimerPane.Resources.MergedDictionaries.Add(palette);
        bool pixel = theme is OverlayThemeCatalog.PixelDeckDay or OverlayThemeCatalog.PixelDeckNight ||
            (PetClockFace.HasStopwatchAppearance && settings.StopwatchAppearance.HoverControls == "pixel-controls");
        LapGlyph.Pixel = TransportGlyph.Pixel = SwitchTimerGlyph.Pixel = pixel;
        double glyphSize = PetClockFace.IsNavigator ? 24 : 18;
        foreach (var glyph in new[] { LapGlyph, TransportGlyph, SwitchTimerGlyph })
            glyph.Width = glyph.Height = glyphSize;
        PetClockFace.ApplyToolbar(TimerActions, [Lap, Transport, SwitchTimer], useButtonContent: true);
    }

    internal void SetTransport(string label)
    {
        if (TransportGlyph.Label == label) return;
        TransportGlyph.Label = label;
        string name = label + " timer";
        ToolTip.SetTip(Transport, name);
        AutomationProperties.SetName(Transport, name);
    }

    internal void SetTodos(IReadOnlyList<(NoteEntry Entry, int Priority)> entries, string emptyMessage)
    {
        if (ReferenceEquals(entries, _entries) && TodoEmpty.Text == emptyMessage) return;
        _entries = entries;
        TodoEmpty.Text = emptyMessage;
        TodoEmpty.IsVisible = entries.Count == 0;
        TodoScroll.IsVisible = entries.Count > 0;
        Badge.IsVisible = entries.Count > 0;
        Count.Text = entries.Count > 99 ? "99+" : entries.Count.ToString();
        AutomationProperties.SetName(Todos, $"Todos, {entries.Count} open");
        if (TodoPane.IsVisible) ShowTaskRows();
    }

    private void ShowTaskRows()
    {
        TaskList.Children.Clear();
        if (_entries == null) return;
        foreach (var (entry, priority) in _entries)
        {
            string title = TodoDetails.Parse(entry.Text).Body;
            var text = TodoRichText.Create(title, entry.IsCompleted);
            text.FontSize = 14;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Bind(TextBlock.ForegroundProperty, text.GetResourceObservable("PrimaryTextBrush"));
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            Grid.SetColumn(text, 1);
            content.Children.Add(text);
            var row = new HoldToCompleteCheckBox
            {
                Content = content,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            var card = new Grid();
            if (_todoLook is { } look)
            {
                TodoVisuals.RowSurface(card, look);
                TodoVisuals.Checkbox(row, look, look.Rows == "pixel-voyage", child: true);
                text.FontFamily = TodoVisuals.BodyFont;
                var marker = new Button { IsHitTestVisible = false, Focusable = false };
                TodoVisuals.PriorityBadge(marker, priority, look);
                marker.Width = marker.Height = marker.MinHeight = 22;
                marker.Margin = new Thickness(0, 0, 6, 0);
                content.Children.Add(marker);
            }
            else
            {
                var marker = new TextBlock { Text = $"P{priority}", FontSize = 11, FontWeight = FontWeight.SemiBold,
                    Margin = new Thickness(4, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
                marker.Bind(TextBlock.ForegroundProperty, marker.GetResourceObservable("SecondaryTextBrush"));
                content.Children.Add(marker);
                var progress = new ProgressBar { Height = 2, Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Bottom,
                    Background = Brushes.Transparent, IsHitTestVisible = false, ZIndex = 1 };
                progress.Bind(ProgressBar.ValueProperty, row.GetObservable(HoldToCompleteCheckBox.HoldProgressProperty));
                card.Children.Add(progress);
            }
            row.MinHeight = 34;
            row.Padding = new Thickness(6, 4);
            AutomationProperties.SetName(row, title);
            AutomationProperties.SetHelpText(row, $"Priority {priority}. Hold for 1 second to complete.");
            ToolTip.SetTip(row, "Hold for 1 second to complete");
            row.IsCheckedChanged += (_, _) => { if (row.IsChecked == true) CompleteRequested?.Invoke(entry); };
            card.Children.Add(row);
            TaskList.Children.Add(card);
        }
    }
}
