using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using StopwatchOverlay.Desktop.Controls;

namespace StopwatchOverlay.Desktop.Views;

internal enum PetToolPanel { Stopwatch, Todos }

internal partial class PetToolsPanel : UserControl
{
    private TodoOverlayWindow? _todoSource;
    private TodoOverlayWindow.TodoListSnapshot? _todoList;
    private ContextMenu? _todoMenu;
    private TodoAppearanceProfile? _todoLook;
    internal bool HasOpenTodoMenu => _todoMenu?.IsOpen == true;
    internal event Action? TodoMenuClosed;

    public PetToolsPanel()
    {
        InitializeComponent();
        Time.Click += (_, _) => ShowPanel(TimerPane.IsVisible ? null : PetToolPanel.Stopwatch);
        Todos.Click += (_, _) => ShowPanel(TodoPane.IsVisible ? null : PetToolPanel.Todos);
        ShowCompleted.IsCheckedChanged += (_, _) => ShowTaskRows();
        TodayTab.IsCheckedChanged += (_, _) =>
        {
            TodoScroll.Offset = default;
            ShowTaskRows();
        };
    }

    internal bool IsShowingToday => TodoPane.IsVisible && TodayTab.IsChecked == true;

    internal bool IsShowing(PetToolPanel panel) => panel == PetToolPanel.Stopwatch ? TimerPane.IsVisible : TodoPane.IsVisible;

    internal void ShowPanel(PetToolPanel? panel)
    {
        TimerPane.IsVisible = panel == PetToolPanel.Stopwatch;
        bool showTodos = panel == PetToolPanel.Todos;
        if (!showTodos) CloseTodoMenu();
        if (showTodos && !TodoPane.IsVisible) ShowTaskRows();
        TodoPane.IsVisible = showTodos;
    }

    internal void ApplyTheme(AppSettings settings)
    {
        CloseTodoMenu();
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
            TodoVisuals.StyleButton(FullList, look, pixel: pixel);
        }
        else
        {
            TodoMural.IsVisible = false;
            TodoVisuals.ResetStyledButton(Manage);
            TodoVisuals.ResetStyledButton(FullList);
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
        CloseTodoMenu();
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

    internal void CloseTodoMenu() => _todoMenu?.Close();

    internal void SetTodos(TodoOverlayWindow source)
    {
        var list = source.TodoList;
        if (ReferenceEquals(list, _todoList) || HasOpenTodoMenu ||
            TaskList.GetVisualDescendants().OfType<HoldToCompleteCheckBox>().Any(row => row.IsHolding)) return;
        _todoSource = source;
        _todoList = list;
        ShowCompleted.IsEnabled = list.Configured;
        Badge.IsVisible = list.OpenCount > 0;
        Count.Text = list.OpenCount > 99 ? "99+" : list.OpenCount.ToString();
        AutomationProperties.SetName(Todos, $"Todos, {list.OpenCount} open");
        if (TodoPane.IsVisible) ShowTaskRows();
    }

    private void ShowTaskRows()
    {
        var scrollOffset = TodoScroll.Offset;
        TaskList.Children.Clear();
        if (_todoSource is not { } source || _todoList is not { } list) return;
        bool showCompleted = ShowCompleted.IsChecked == true;
        bool showToday = TodayTab.IsChecked == true;
        TodoHeading.Text = showToday || showCompleted ? "Todos" : "Open todos";
        TodoEmpty.Text = !list.Configured ? "Choose a notes folder in Settings." :
            showToday ? "No tasks to show for Today." : showCompleted ? "No todos yet." : "No open todos.";
        foreach (var (entry, priority, inProgress, dueAt, dueState, onToday) in list.Items)
        {
            if ((showToday && !onToday) || (entry.IsCompleted && !showCompleted)) continue;
            string title = TodoDetails.Parse(entry.Text).Body;
            var text = TodoRichText.Create(title, entry.IsCompleted);
            text.FontSize = 14;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Bind(TextBlock.ForegroundProperty, text.GetResourceObservable("PrimaryTextBrush"));
            var row = new HoldToCompleteCheckBox
            {
                Content = text, IsChecked = entry.IsCompleted, IsEnabled = list.CanEdit,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            var card = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
                RowDefinitions = new RowDefinitions("Auto,8,Auto"),
                Margin = new Thickness(0, 0, 0, 4)
            };
            var color = source.PriorityBrush(priority);
            var badge = new Button
            {
                Content = new TextBlock { Text = priority.ToString(), Foreground = color, FontWeight = FontWeight.SemiBold },
                IsEnabled = list.CanEdit, HorizontalContentAlignment = HorizontalAlignment.Center
            };
            if (_todoLook is { } look)
            {
                TodoVisuals.RowSurface(card, look);
                TodoVisuals.Checkbox(row, look, look.Rows == "pixel-voyage", child: true);
                text.FontFamily = TodoVisuals.BodyFont;
                TodoVisuals.PriorityBadge(badge, priority, look);
            }
            badge.Width = badge.Height = badge.MinHeight = 26;
            badge.Padding = new Thickness(0);
            badge.Margin = new Thickness(5, 0, 0, 0);
            badge.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(badge, $"Priority {priority}. Change priority for {title}");
            ToolTip.SetTip(badge, "Change priority · 1 is highest");
            var menu = source.CreatePriorityMenu(badge, priority,
                selected => ShowTodoNotice(source.SetTodoPriority(entry, selected)), compact: true);
            menu.Opened += (_, _) => { row.CancelHold(resetKeyboard: true); _todoMenu = menu; };
            menu.Closed += (_, _) =>
            {
                if (_todoMenu != menu) return;
                _todoMenu = null;
                TodoMenuClosed?.Invoke();
            };
            badge.ContextMenu = menu;
            badge.Click += (_, _) => menu.Open(badge);
            card.Children.Add(badge);

            row.MinHeight = 34;
            row.Padding = new Thickness(5, 4);
            AutomationProperties.SetName(row, title);
            string holdHint = entry.IsCompleted ? "Hold for 1 second to reopen." :
                "Hold for 1 second to complete. Double-click to toggle In progress.";
            AutomationProperties.SetHelpText(row, $"Priority {priority}. {holdHint}");
            ToolTip.SetTip(row, holdHint);
            row.IsCheckedChanged += (_, _) => ShowTodoNotice(source.SetTodoCompleted(entry, row.IsChecked == true));
            row.ProgressToggleRequested += (_, _) => ShowTodoNotice(source.ToggleProgress(entry));
            Grid.SetColumn(row, 1);
            card.Children.Add(row);

            var today = new Button
            {
                Content = onToday ? "−" : "+", IsEnabled = list.CanEdit, Width = 24, Height = 26, MinHeight = 26,
                Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            string todayAction = onToday ? "Remove from Today" : "Add to Today";
            AutomationProperties.SetName(today, $"{todayAction}: {title}");
            ToolTip.SetTip(today, todayAction);
            today.Click += (_, _) => ShowTodoNotice(source.SetTodoToday(entry, !onToday));
            Grid.SetColumn(today, 3);
            card.Children.Add(today);

            var meter = new TodoHoldMeter
            {
                Height = 6, Pixel = TodoPane.Pixel, Ink = color, IsHitTestVisible = false, Margin = new Thickness(5, 0)
            };
            var holdProgress = row.GetObservable(HoldToCompleteCheckBox.HoldProgressProperty);
            meter.Bind(TodoHoldMeter.ValueProperty, holdProgress);
            meter.Bind(IsVisibleProperty, new Binding(nameof(HoldToCompleteCheckBox.HoldProgress))
            {
                Source = row, Converter = new FuncValueConverter<double, bool>(value => value > 0)
            });
            Grid.SetRow(meter, 1);
            Grid.SetColumn(meter, 1);
            card.Children.Add(meter);

            if (inProgress)
            {
                var status = TodoProgressBadge.Create(() => ShowTodoNotice(source.ToggleProgress(entry)));
                status.VerticalAlignment = VerticalAlignment.Center;
                status.Margin = new Thickness(0, 0, 4, 0);
                Grid.SetColumn(status, 2);
                card.Children.Add(status);
            }
            if (dueAt is { } due && !entry.IsCompleted)
            {
                var deadline = new TextBlock
                {
                    Name = "TodoDueLabel", Text = TodoDeadlines.Label(due, dueState), FontSize = 11,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(5, 0, 5, 5)
                };
                deadline.Bind(TextBlock.ForegroundProperty,
                    deadline.GetResourceObservable(dueState == TodoDueState.Overdue ? "DangerTextBrush" : "SecondaryTextBrush"));
                Grid.SetRow(deadline, 2);
                Grid.SetColumn(deadline, 1);
                Grid.SetColumnSpan(deadline, 3);
                card.Children.Add(deadline);
            }
            TaskList.Children.Add(card);
        }
        TodoEmpty.IsVisible = TaskList.Children.Count == 0;
        TodoScroll.IsVisible = !TodoEmpty.IsVisible;
        TodoScroll.Offset = scrollOffset;
    }

    private void ShowTodoNotice(string? message)
    {
        TodoNotice.Text = message;
        TodoNotice.IsVisible = !string.IsNullOrEmpty(message);
    }
}
