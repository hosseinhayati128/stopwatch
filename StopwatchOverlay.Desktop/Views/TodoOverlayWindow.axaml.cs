using System;
using System.IO;
using System.Collections.Generic;
using Avalonia.Platform;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using ShapePath = Avalonia.Controls.Shapes.Path;
using StopwatchOverlay.Desktop.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StopwatchOverlay.Desktop.Platform;
using StopwatchOverlay.Habitica;

namespace StopwatchOverlay.Desktop.Views;

public partial class TodoOverlayWindow : Window
{
    private readonly AppSettings _settings;
    private bool _loadingOrganization;
    private TodoOrganization? _organization;

    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _positionTimer;
    private string? _snapshot;
    private bool _syncRunning;
    private ContextMenu? _openTaskMenu;
    private bool _deleteInProgress;
    private ConfirmationDialogWindow? _deleteDialog;
    private NoteEntryWindow? _taskEditor;
    private bool _closed;
    private DateTime _nextSyncUtc;
    private NoteEntry? _linkEntry;
    private (string Bot, string Vault, string Chat) _linkContext;
    private string? _syncError;
    private Point _pressPoint;
    private PointerPressedEventArgs? _dragPress;
    private bool _dragMoved;
    private bool _positionReady;
    private PixelPoint _anchor;

    public bool IsExpanded { get; private set; }
    internal sealed record TodoListItem(NoteEntry Entry, int Priority, bool InProgress, DateTime? DueAt, TodoDueState DueState, bool OnToday);
    internal sealed record TodoListSnapshot(IReadOnlyList<TodoListItem> Items, int OpenCount, bool Configured, bool CanEdit);
    internal TodoListSnapshot TodoList { get; private set; } = new([], 0, false, false);
    internal bool IsShowingToday => TodayTab.IsChecked == true;
    public event Action? AddTodoRequested;
    internal event Action? TodoCompleted;

    public TodoOverlayWindow() : this(new AppSettings()) { }

    public TodoOverlayWindow(AppSettings settings)
    {
        InitializeComponent();
        if (OperatingSystem.IsWindows()) SizeChanged += (_, _) => UpdateExpandedVisibility();
        WindowsTopmostGuard.Attach(this);
        OverlayScreenConstraint.Attach(this);
        _settings = settings;
        LinkForm.SaveAction.Click += ConfirmLinkClicked;
        LinkForm.CancelAction.Click += CancelLinkClicked;
        LinkForm.Reference.TextChanged += (_, _) =>
        {
            if (_linkEntry == null || !LinkForm.IsVisible) return;
            LinkForm.UpdateFeedback(_settings);
            SizeLinkEditor();
        };
        _reorderScrollTimer.Tick += (_, _) => AutoScrollCardDrag();
        TodoSortCombo.ItemsSource = new[] { "Priority", "Manual" };
        TodoSortCombo.SelectionChanged += (_, _) =>
        {
            if (_loadingOrganization || TodoSortCombo.SelectedItem is not string mode) return;
            CancelDrag();
            SaveOrganization(TodoOrganizationStore.SetSortMode(_settings.ObsidianVaultFolder, mode, _settings.NotesSubfolder));
            TodoScrollViewer.Offset = default;
        };
        Deactivated += (_, _) => CancelInteractions();
        TodoScrollViewer.ScrollChanged += (_, e) =>
        {
            if (e.OffsetDelta == default) return;
            foreach (var row in TodoRows.GetVisualDescendants().OfType<HoldToCompleteCheckBox>()) row.CancelHold();
        };
        TodoScrollViewer.AddHandler(PointerWheelChangedEvent, (_, _) =>
        {
            foreach (var row in TodoRows.GetVisualDescendants().OfType<HoldToCompleteCheckBox>()) row.CancelHold();
        }, RoutingStrategies.Tunnel);
        PropertyChanged += (_, change) =>
        {
            if (change.Property != IsVisibleProperty) return;
            if (!IsVisible) { _openTaskMenu?.Close(); CancelInteractions(); return; }
            // X11 window managers clear ABOVE when the window is unmapped. Avalonia
            // retains Topmost=true, so force a fresh native request after each show.
            Dispatcher.UIThread.Post(() =>
            {
                if (_closed || !IsVisible) return;
                if (!OperatingSystem.IsWindows())
                {
                    Topmost = false;
                    Topmost = true;
                }
            }, DispatcherPriority.Background);
        };
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _refreshTimer.Tick += async (_, _) => { ReloadTodos(); await SynchronizeTelegramAsync(); };
        TodayTab.IsCheckedChanged += (_, _) =>
        {
            CancelInteractions();
            _openTaskMenu?.Close();
            AddTodoLabel.Text = IsShowingToday ? "Add to Today" : "Add todo";
            TodoScrollViewer.Offset = default;
            ReloadTodos();
        };
        ShowCompletedToggle.IsChecked = _settings.TodoOverlayShowCompleted;
        ShowCompletedToggle.IsCheckedChanged += (_, _) =>
        {
            _settings.TodoOverlayShowCompleted = ShowCompletedToggle.IsChecked == true;
            if (!SettingsStore.Save(_settings)) ShowError("Could not save your completed-task preference.");
            _snapshot = null;
            ReloadTodos();
        };
        _positionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _positionTimer.Tick += (_, _) => RememberDraggedPosition();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && _draggedEntry != null) { e.Handled = true; CancelDrag(); }
            else if (LinkForm.IsVisible && e.Key == Key.Escape) { e.Handled = true; CloseLinkEditor(); }
            else if (LinkForm.Reference.IsFocused && e.Key == Key.Enter && LinkForm.IsVisible)
            {
                e.Handled = true;
                if (LinkForm.SaveAction.IsEnabled) ConfirmLinkClicked(this, e);
            }
            else if (e.Key == Key.Escape && IsExpanded && !TodoSortCombo.IsDropDownOpen) { e.Handled = true; ToggleExpanded(); }
        }, RoutingStrategies.Tunnel);
        // Observe the press before Button consumes it, without stealing a normal click.
        var header = this.FindControl<Grid>("OverlayHeader")!;
        header.AddHandler(PointerPressedEvent, HeaderPointerPressed, RoutingStrategies.Tunnel);
        header.AddHandler(PointerMovedEvent, HeaderPointerMoved, RoutingStrategies.Tunnel);
        header.AddHandler(PointerReleasedEvent, HeaderPointerReleased, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            var area = (Screens.ScreenFromVisual(this) ?? Screens.Primary)?.WorkingArea;
            _anchor = _settings.TodoOverlayHasPosition
                ? new PixelPoint(_settings.TodoOverlayLeft, _settings.TodoOverlayTop)
                : new PixelPoint((area?.Right ?? 1200) - 112, (area?.Y ?? 0) + 160);
            _positionReady = true;
            KeepOnScreen();
            StartRefreshing();
        };
        PositionChanged += (_, _) =>
        {
            if (_positionReady && _dragMoved)
            {
                _positionTimer.Stop();
                _positionTimer.Start();
            }
        };
        Closed += (_, _) => { _closed = true; CancelDrag(); _openTaskMenu?.Close(); if (_taskEditor?.IsVisible == true) _taskEditor.Close(); if (_deleteDialog?.IsVisible == true) _deleteDialog.Close(false); _refreshTimer.Stop(); _positionTimer.Stop(); };
        ApplySettings();
    }

    internal void StartRefreshing()
    {
        if (_refreshTimer.IsEnabled) return;
        _refreshTimer.Start();
        ReloadTodos();
        _ = SynchronizeTelegramAsync();
    }

    public void ApplySettings()
    {
        CancelDrag();
        if (NoticeContext() != _noticeContext)
        {
            _noticeContext = NoticeContext();
            _syncError = _telegramHint = null;
            _localNotice = _telegramNotice = null;
        }
        if (_linkEntry != null && (!_settings.TelegramEnabled || IsNikaTodo != LinkForm.IsVisible || LinkContext() != _linkContext))
            CloseLinkEditor();
        bool pirate = AppThemeCatalog.Normalize(_settings.ThemeMode) is AppThemeCatalog.Pirate or AppThemeCatalog.Nika;
        Classes.Set("pirate", pirate);
        SkullArtwork.IsVisible = pirate;
        PlainLauncher.IsVisible = !pirate;
        ApplyTodoAppearance();
        TodoTaskHoverHint.SetLauncher(LauncherButton, _settings, IsExpanded, IsNikaTodo);
        ShortcutHint.Text = $"{(_settings.NoteLeaderShortcut ?? AppSettings.DefaultNoteLeaderShortcut()).Format()} → Space · Esc to collapse";
        _snapshot = null;
        ShowCompletedToggle.IsChecked = _settings.TodoOverlayShowCompleted;
        _nextSyncUtc = DateTime.MinValue;
        ReloadTodos();
        if (LinkForm.IsVisible && _linkEntry != null) ConfigureLinkForm(_linkEntry);
    }

    public void ToggleExpanded()
    {
        // A click immediately after dragging must use the current monitor, not the old debounced anchor.
        if (_positionTimer.IsEnabled) RememberDraggedPosition();
        IsExpanded = !IsExpanded;
        _dragMoved = false;
        Width = IsExpanded ? 400 : 88;
        Height = IsExpanded ? (IsNikaTodo ? 560 : 500) : 88;
        UpdateExpandedVisibility();
        AutomationProperties.SetName(LauncherButton, IsExpanded ? "Collapse todos" : "Expand todos");
        TodoTaskHoverHint.SetLauncher(LauncherButton, _settings, IsExpanded, IsNikaTodo);
        if (IsExpanded)
        {
            ReloadTodos();
            _refreshTimer.Start();
            Activate();
            Focus();
        }
        if (!IsExpanded)
        {
            CancelInteractions();
            CloseLinkEditor();
            _openTaskMenu?.Close();
            _snapshot = null;
        }
        KeepOnScreen();
    }

    private void UpdateExpandedVisibility()
    {
        // Windows delivers its native resize asynchronously. Do not measure the
        // expanded controls inside the launcher's 88px client area while it resizes.
        bool visible = IsExpanded && (!OperatingSystem.IsWindows() ||
            (ClientSize.Width >= Width - 1 && Bounds.Width >= Width - 1));
        TodoPanel.IsVisible = ExpandedHeading.IsVisible = HeadingSurface.IsVisible = visible;
        UpdateTodoAppearanceVisibility(visible);
    }

    internal string? SetTodoCompleted(NoteEntry entry, bool completed)
    {
        var mutation = HabiticaIntegration.Current.Apply(_settings, entry, entry with { IsCompleted = completed },
            _organization?.GetDueAt(entry), null, false,
            () => ObsidianNotesSync.SetTodoCompleted(_settings.ObsidianVaultFolder, entry, completed, _settings.NotesSubfolder));
        var message = mutation.SyncWarning;
        if (mutation.LocalResult.Success)
        {
            ShowSaveResult(message);
            if (completed && !entry.IsCompleted) TodoCompleted?.Invoke();
        }
        else
        {
            message = mutation.LocalResult.Message ?? "Could not save this todo. Try again.";
            ShowError(message, completed ? "Couldn’t mark task complete" : "Couldn’t reopen task");
        }
        _snapshot = null;
        Dispatcher.UIThread.Post(() => { ReloadTodos(); _nextSyncUtc = DateTime.MinValue; _ = SynchronizeTelegramAsync(); });
        return message;
    }

    public void ReloadTodos()
    {
        try
        {
            if (_openTaskMenu?.IsOpen == true || _draggedEntry != null || TodoRows.GetVisualDescendants().OfType<HoldToCompleteCheckBox>().Any(row => row.IsHolding)) return;
            bool configured = !string.IsNullOrWhiteSpace(_settings.ObsidianVaultFolder) && Directory.Exists(_settings.ObsidianVaultFolder);
            var entries = configured
                ? ObsidianNotesSync.LoadAllNotes(_settings.ObsidianVaultFolder, _settings.NotesSubfolder)
                    .Where(entry => entry.Type == NoteType.Todo).ToArray()
                : Array.Empty<NoteEntry>();
            _organization = configured ? TodoOrganizationStore.Load(_settings.ObsidianVaultFolder, _settings.NotesSubfolder) : null;
            entries = _organization?.Arrange(entries) ?? entries;
            _loadingOrganization = true;
            try { TodoSortCombo.IsEnabled = configured && !_deleteInProgress; TodoSortCombo.SelectedItem = _organization?.SortMode ?? "Priority"; }
            finally { _loadingOrganization = false; }
            var (links, pending) = ReadTelegramState(entries, configured);
            bool Linked(NoteEntry entry) => links.Contains(entry);
            UpdateTelegramNotice(configured && !string.IsNullOrWhiteSpace(_settings.TelegramBotToken) &&
                !string.IsNullOrWhiteSpace(_settings.TelegramChatId), pending, entries.Any(entry => !Linked(entry)));
            var now = DateTime.Now;
            var today = DateOnly.FromDateTime(now);
            bool showToday = IsShowingToday;
            var taskDetails = new Dictionary<NoteEntry, HabiticaTaskDetails>();
            foreach (var entry in entries) taskDetails[entry] = HabiticaIntegration.Current.GetDetails(_settings, entry);
            string snapshot = _settings.ObsidianVaultFolder + "|" + _settings.NotesSubfolder + "|" + DetailAccount() + "|" + (_organization?.SortMode ?? "Priority") + "|" + configured + "|" + _deleteInProgress + "|" + _settings.TodoOverlayShowCompleted + "|" + _settings.TelegramEnabled +
                $"|{showToday}|{today:O}|" +
                string.Join("\n", entries.Select(entry => $"{entry.Timestamp:O}|{entry.IsCompleted}|{Linked(entry)}|{_organization?.GetPriority(entry) ?? 3}|{_organization?.IsInProgress(entry)}|{_organization?.GetDueAt(entry):O}|{TodoDeadlines.GetState(entry, _organization?.GetDueAt(entry), now)}|{_organization?.IsOnToday(entry, today)}|{entry.Text}"));
            snapshot += System.Text.Json.JsonSerializer.Serialize(taskDetails.Values.Select(details => details.Children));
            if (_snapshot == snapshot) return;
            _snapshot = snapshot;
            var scrollOffset = TodoScrollViewer.Offset;
            TodoRows.Children.Clear();
            var items = entries.Select(entry =>
            {
                var dueAt = _organization?.GetDueAt(entry);
                return new TodoListItem(entry, _organization?.GetPriority(entry) ?? 3,
                    _organization?.IsInProgress(entry) == true, dueAt, TodoDeadlines.GetState(entry, dueAt, now),
                    _organization?.IsOnToday(entry, today) == true);
            }).ToArray();
            int remaining = items.Count(item => !item.Entry.IsCompleted);
            TodoList = new(items, remaining, configured, configured && !_deleteInProgress);
            var selected = items.Where(item => !showToday || item.OnToday).ToArray();
            var visible = selected.Where(item => _settings.TodoOverlayShowCompleted || !item.Entry.IsCompleted).ToArray();
            remaining = selected.Count(item => !item.Entry.IsCompleted);
            TodoCount.Text = IsNikaTodo ? $"{remaining} open" : remaining == 1 ? "1 task remaining" : $"{remaining} tasks remaining";
            EmptyMessage.IsVisible = visible.Length == 0 && !IsNikaTodo;
            EmptyMessage.Text = !configured ? "Choose a notes folder in Settings to see your todos here."
                : selected.Length == 0 ? (showToday ? "Add a task below or choose Add to Today from a task’s menu in All." : "No todos yet. Add your first task below.")
                : "All done. Turn on Show completed to see finished tasks.";
            UpdateTodoEmptyState(configured,selected.Length,visible.Length);
            foreach (var (entry, priority, inProgress, dueAt, dueState, onToday) in visible)
            {
                var text = Controls.TodoRichText.Create(TodoDetails.Parse(entry.Text).Body, entry.IsCompleted);
                text.MaxWidth = _organization?.SortMode == "Manual" ? 210 : 230;
                text.Margin = new Thickness(7, 0, 0, 0);
                var row = new HoldToCompleteCheckBox { Content = text, IsChecked = entry.IsCompleted, IsEnabled = !_deleteInProgress };
                row.Classes.Add("todoRow");
                AutomationProperties.SetName(row, (inProgress ? "In progress: " : "") + entry.Text);
                row.ProgressToggleRequested += (_, _) => ToggleProgress(entry);
                row.IsCheckedChanged += (_, _) => SetTodoCompleted(entry, row.IsChecked == true);
                var container = new Grid { Tag = entry, RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto"), ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,20"), Margin = new Thickness(0, 0, 0, 6) };
                if (!IsNikaTodo && (dueState is TodoDueState.Soon or TodoDueState.Overdue))
                {
                    bool dark = AppThemeCatalog.Normalize(_settings.ThemeMode) == AppThemeCatalog.Midnight;
                    bool overdue = dueState == TodoDueState.Overdue;
                    var deadlineSurface = new Border { Name = "DeadlineSurface", CornerRadius = new CornerRadius(5),
                        Background = new SolidColorBrush(Color.Parse(overdue ? (dark ? "#30F08080" : "#20C42635") : (dark ? "#32D5972C" : "#25B87816"))),
                        BorderBrush = new SolidColorBrush(Color.Parse(overdue ? (dark ? "#806E4343" : "#607E3030") : (dark ? "#807D622A" : "#60865F24"))),
                        BorderThickness = new Thickness(1), Margin = new Thickness(-4, 0, -4, 0), IsHitTestVisible = false };
                    Grid.SetRowSpan(deadlineSurface, 5); Grid.SetColumnSpan(deadlineSurface, 4);
                    container.Children.Add(deadlineSurface);
                }
                string? deadline = dueAt.HasValue && (!IsNikaTodo || !entry.IsCompleted) ? TodoDeadlines.Label(dueAt.Value, dueState) : null;
                if (deadline != null)
                {
                    var dueLabel = new TextBlock { Name = "TodoDueLabel", Text = deadline, FontSize = 11,
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(7, 0, 0, 7) };
                    if (Application.Current?.TryFindResource(dueState == TodoDueState.Overdue ? "DangerTextBrush" : "SecondaryTextBrush", out var dueBrush) == true && dueBrush is IBrush brush) dueLabel.Foreground = brush;
                    Grid.SetRow(dueLabel, 2); Grid.SetColumn(dueLabel, 2); container.Children.Add(dueLabel);
                }
                if (IsNikaTodo)
                    TodoTaskHoverHint.Attach(container, row, _settings, entry.IsCompleted, inProgress, _organization?.SortMode == "Manual", deadline);
                else
                    ToolTip.SetTip(row, "Hold for 1 second to " + (entry.IsCompleted ? "mark incomplete" : "complete") +
                        (entry.IsCompleted ? " · " : " · Double-click to toggle In progress · ") + (deadline ?? entry.Timestamp.ToString("g")));
                if (inProgress)
                {
                    var statusBadge = TodoProgressBadge.Create(() => ToggleProgress(entry));
                    statusBadge.Margin = new Thickness(0, 9, 0, 0);
                    Grid.SetRow(statusBadge, 0); Grid.SetColumn(statusBadge, 3);
                    container.Children.Add(statusBadge);
                }
                var badge = CreatePriorityBadge(entry, container, priority);
                Grid.SetColumn(badge, 0);
                container.Children.Add(badge);
                if (_organization?.SortMode == "Manual")
                {
                    var handle = CreateDragHandle(entry, container);
                    Grid.SetColumn(handle, 1);
                    container.Children.Add(handle);
                }
                Grid.SetColumn(row, 2);
                var progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 3, Margin = new Thickness(7, 0, 0, 0), IsHitTestVisible = false, Background = Brushes.Transparent };
                progress.Bind(ProgressBar.ValueProperty, row.GetObservable(HoldToCompleteCheckBox.HoldProgressProperty));
                progress.Foreground = PriorityBrush(priority);
                Grid.SetColumn(progress, 2); Grid.SetRow(progress, 1);
                container.Children.Add(progress);
                container.ContextMenu = CreateTaskContextMenu(entry, Linked(entry), onToday);
                row.ContextMenu = CreateTaskContextMenu(entry, Linked(entry), onToday);
                text.ContextMenu = CreateTaskContextMenu(entry, Linked(entry), onToday, text.ContextMenu);
                container.Children.Add(row);
                AddDetailControls(container, entry, TodoDetails.Parse(entry.Text), taskDetails[entry].Children);
                StyleTodoRow(container, row, text, badge, entry, dueState);
                AttachCardDrag(container, row, text, entry);
                TodoRows.Children.Add(container);
            }
            TodoScrollViewer.Offset = scrollOffset;
        }
        catch (Exception ex)
        {
            CrashLogger.LogRecoverable(ex, "TodoOverlayWindow.ReloadTodos");
            ShowError("Could not read your todos. Check the notes folder in Settings.");
        }
    }

    private static readonly string[] PriorityTitles = Enumerable.Range(1, 10).Select(level => level.ToString()).ToArray();

    internal IBrush PriorityBrush(int priority)
    {
        if (IsNikaTodo) return TodoVisuals.Priority(priority);
        bool dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        string[] colors = dark
            ? new[] { "#FF8A83", "#FFA279", "#FFBC75", "#E0CC7C", "#A6D59A", "#86D4CB", "#91C1FF", "#B0B7F0", "#C4B3DA", "#BBC2CD" }
            : new[] { "#A6202D", "#A13C20", "#944900", "#776000", "#3C7136", "#216F69", "#245BA6", "#5258A0", "#72538B", "#4C535C" };
        return new SolidColorBrush(Color.Parse(colors[Math.Clamp(priority, 1, 10) - 1]));
    }

    private Button CreatePriorityBadge(NoteEntry entry, Grid card, int priority)
    {
        var color = PriorityBrush(priority);
        var label = new TextBlock { Text = PriorityTitles[priority - 1], FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = color, HorizontalAlignment = HorizontalAlignment.Center };
        var badge = new Button { IsEnabled = !_deleteInProgress, Content = label, Width = 30, Height = 26, MinHeight = 26, Padding = new Thickness(3, 1), Margin = new Thickness(0, 3, 7, 0), VerticalAlignment = VerticalAlignment.Top };
        badge.Classes.Add("modern"); badge.Classes.Add("priorityBadge");
        AutomationProperties.SetName(badge, $"Priority {priority}. Change priority for {entry.Text}");
        if (IsNikaTodo) TodoTaskHoverHint.AttachPriority(badge, card, _settings, priority);
        else ToolTip.SetTip(badge, "Priority " + priority + " · 1 is highest · Click to change");
        var menu = CreatePriorityMenu(badge, priority, selected => SetTodoPriority(entry, selected));
        badge.ContextMenu = menu;
        badge.Click += (_, _) => menu.Open(badge);
        return badge;
    }

    internal ContextMenu CreatePriorityMenu(Button badge, int priority, Action<int> select, bool compact = false)
    {
        var menu = new ContextMenu();
        ControlTheme? optionTheme = null;
        if (IsNikaTodo)
        {
            menu.Theme = (ControlTheme)this.FindResource("TodoPriorityPicker")!;
            optionTheme = (ControlTheme)this.FindResource("TodoPriorityOption")!;
            if (compact)
            {
                // Luffy's popup lives outside this window's resource tree.
                foreach (var resource in Resources)
                    if (resource.Key is string key && key.StartsWith("TaskMenu", StringComparison.Ordinal))
                        menu.Resources[key] = resource.Value;
            }
            menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
            menu.PlacementTarget = badge;
            menu.VerticalOffset = 4;
            menu.Opened += (_, _) =>
            {
                menu.SelectedIndex = priority - 1;
                ((MenuItem)menu.SelectedItem!).Focus();
            };
            menu.AddHandler(KeyDownEvent, NavigatePriorityPicker, RoutingStrategies.Tunnel);
        }
        for (int level = 1; level <= 10; level++)
        {
            int selected = level;
            var item = new MenuItem { Header = PriorityTitles[level - 1], Foreground = PriorityBrush(level) };
            if (optionTheme != null)
            {
                var marker = new Button { IsHitTestVisible = false, Focusable = false };
                TodoVisuals.PriorityBadge(marker, level, TodoLook);
                marker.Margin = default;
                item.Icon = marker;
                item.Theme = optionTheme;
            }
            item.ToggleType = MenuItemToggleType.Radio;
            item.IsChecked = level == priority;
            AutomationProperties.SetName(item, $"Priority {level}");
            item.Click += (_, _) => { menu.Close(); select(selected); };
            menu.Items.Add(item);
        }
        TrackTaskMenu(menu);
        return menu;
    }

    private static void NavigatePriorityPicker(object? sender, KeyEventArgs e)
    {
        if (sender is not ContextMenu menu || e.KeyModifiers != KeyModifiers.None) return;
        int index = e.Source is MenuItem item ? menu.Items.IndexOf(item) : menu.SelectedIndex;
        if (index < 0) return;
        int next = e.Key switch
        {
            Key.Left => index % 5 == 0 ? index : index - 1,
            Key.Right => index % 5 == 4 ? index : index + 1,
            Key.Up => index < 5 ? index : index - 5,
            Key.Down => index < 5 ? index + 5 : index,
            _ => -1
        };
        if (next < 0) return;
        menu.SelectedIndex = next;
        ((MenuItem)menu.SelectedItem!).Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    internal string? SetTodoPriority(NoteEntry entry, int priority) =>
        SaveOrganization(TodoOrganizationStore.SetPriority(_settings.ObsidianVaultFolder, entry, priority, _settings.NotesSubfolder));

    internal string? SetTodoToday(NoteEntry entry, bool included) =>
        SaveOrganization(TodoOrganizationStore.SetToday(_settings.ObsidianVaultFolder, entry,
            DateOnly.FromDateTime(DateTime.Now), included, _settings.NotesSubfolder));

    internal string? ToggleProgress(NoteEntry entry)
    {
        if (_closed || _deleteInProgress || entry.IsCompleted) return null;
        CrashLogger.RecordUiAction("Toggle todo progress");
        var organization = TodoOrganizationStore.Load(_settings.ObsidianVaultFolder, _settings.NotesSubfolder);
        return SaveOrganization(TodoOrganizationStore.SetInProgress(_settings.ObsidianVaultFolder, entry,
            !organization.IsInProgress(entry), _settings.NotesSubfolder));
    }

    private string? SaveOrganization(NoteSyncResult result)
    {
        if (!result.Success)
        {
            string message = result.Message ?? "Could not save todo organization.";
            ShowError(message);
            return message;
        }
        ShowSaveResult();
        _snapshot = null;
        ReloadTodos();
        return null;
    }

    private void MoveTodo(NoteEntry source, NoteEntry target, bool after)
    {
        try
        {
            var entries = ObsidianNotesSync.LoadAllNotes(_settings.ObsidianVaultFolder, _settings.NotesSubfolder).Where(item => item.Type == NoteType.Todo);
            var organization = TodoOrganizationStore.Load(_settings.ObsidianVaultFolder, _settings.NotesSubfolder);
            if (organization.SortMode != "Manual") { ShowError("The sort mode changed. Choose Manual and try again."); return; }
            var ordered = organization.Arrange(entries).ToList();
            string sourceKey = TodoOrganizationStore.GetKey(source), targetKey = TodoOrganizationStore.GetKey(target);
            if (ordered.Count(item => TodoOrganizationStore.GetKey(item) == sourceKey) != 1 || ordered.Count(item => TodoOrganizationStore.GetKey(item) == targetKey) != 1)
            { ShowError("These tasks changed. Refresh and try reordering again."); return; }
            var moving = ordered.Single(item => TodoOrganizationStore.GetKey(item) == sourceKey);
            var destination = ordered.Single(item => TodoOrganizationStore.GetKey(item) == targetKey);
            if (moving.IsCompleted != source.IsCompleted || destination.IsCompleted != target.IsCompleted || moving.IsCompleted != destination.IsCompleted)
            { ShowError("These tasks changed. Refresh and try reordering again."); return; }
            ordered.Remove(moving);
            int index = ordered.FindIndex(item => TodoOrganizationStore.GetKey(item) == targetKey);
            ordered.Insert(index + (after ? 1 : 0), moving);
            var result = TodoOrganizationStore.SetManualOrder(_settings.ObsidianVaultFolder, ordered, _settings.NotesSubfolder);
            SaveOrganization(result);
            if (result.Success)
            {
                var movedRow = TodoRows.Children.OfType<Grid>().FirstOrDefault(row => row.Tag is NoteEntry item && TodoOrganizationStore.GetKey(item) == sourceKey);
                movedRow?.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.Classes.Contains("todoDragHandle"))?.Focus();
            }
        }
        catch (Exception ex) { CrashLogger.LogRecoverable(ex, "TodoOverlayWindow.MoveTodo"); ShowError("Could not reorder todos. Check the notes folder and try again."); }
    }

    private void CancelInteractions()
    {
        foreach (var row in TodoRows.GetVisualDescendants().OfType<HoldToCompleteCheckBox>()) row.CancelHold(resetKeyboard: true);
        CancelDrag();
    }

    private ContextMenu CreateTaskContextMenu(NoteEntry entry, bool linked, bool onToday, ContextMenu? menu = null)
    {
        menu ??= new ContextMenu();
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var edit = new MenuItem { Header = "Edit task" };
        AutomationProperties.SetName(edit, "Edit todo " + entry.Text);
        edit.Click += async (_, e) => { e.Handled = true; menu.Close(); await EditTaskAsync(entry); };
        menu.Items.Add(edit);
        string detailVault = _settings.ObsidianVaultFolder;
        string? detailSubfolder = _settings.NotesSubfolder;
        string detailAccount = DetailAccount();
        var add = new MenuItem { Header = "Add" };
        foreach (var kind in new[] { TodoDetailKind.Note, TodoDetailKind.Subtask })
        {
            var item = new MenuItem { Header = kind.ToString() };
            item.Click += async (_, e) =>
            {
                e.Handled = true; menu.Close();
                if (detailVault != _settings.ObsidianVaultFolder || detailSubfolder != _settings.NotesSubfolder || detailAccount != DetailAccount())
                { DetailConflict(); return; }
                await EditDetailAsync(entry, kind);
            };
            add.Items.Add(item);
        }
        menu.Items.Add(add);
        var today = new MenuItem { Header = onToday ? "Remove from Today" : "Add to Today" };
        today.Click += (_, e) => { e.Handled = true; menu.Close(); SetTodoToday(entry, !onToday); };
        menu.Items.Add(today);
        if (_settings.TelegramEnabled)
        {
            var link = new MenuItem { Header = linked ? "Relink" : "Link" };
            link.Click += (_, e) => { e.Handled = true; menu.Close(); OpenLinkEditor(entry); };
            menu.Items.Add(link);
        }
        var delete = new MenuItem { Header = "Delete" };
        if (IsNikaTodo) menu.Items.Add(new Separator());
        else if (Application.Current?.TryFindResource("DangerTextBrush", out var danger) == true && danger is IBrush brush) delete.Foreground = brush;
        AutomationProperties.SetName(delete, "Delete todo " + entry.Text);
        delete.Click += async (_, e) => { e.Handled = true; menu.Close(); await DeleteTodoAsync(entry); };
        menu.Items.Add(delete);
        TrackTaskMenu(menu, taskActions: true);
        return menu;
    }

    private void TrackTaskMenu(ContextMenu menu, bool taskActions = false)
    {
        if (taskActions && IsNikaTodo) StyleTaskActions(menu);
        menu.Opening += (_, e) =>
        {
            if (_closed || _deleteInProgress) { e.Cancel = true; return; }
            if (_openTaskMenu != menu) _openTaskMenu?.Close();
            CancelInteractions();
        };
        menu.Opened += (_, _) => _openTaskMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (_openTaskMenu == menu) _openTaskMenu = null;
            Dispatcher.UIThread.Post(() => { if (!_closed) ReloadTodos(); });
        };
    }

    private async Task EditTaskAsync(NoteEntry entry)
    {
        if (_closed || _deleteInProgress) return;
        if (_taskEditor?.IsVisible == true) { _taskEditor.Activate(); return; }
        CancelInteractions();
        _taskEditor = new NoteEntryWindow(NoteType.Todo, _settings, entry);
        _taskEditor.TodoSavedLocally += ShowSaveResult;
        try { await _taskEditor.ShowDialog(this); }
        finally
        {
            _taskEditor = null;
            if (!_closed)
            {
                _snapshot = null; _nextSyncUtc = DateTime.MinValue;
                ReloadTodos(); _ = SynchronizeTelegramAsync();
            }
        }
    }

    private async Task DeleteTodoAsync(NoteEntry entry)
    {
        if (_closed || _deleteInProgress) return;
        _deleteInProgress = true;
        try
        {
            // Freeze the account and folder before presenting the confirmation.
            var settings = new AppSettings {
                TelegramEnabled = _settings.TelegramEnabled, TelegramBotToken = _settings.TelegramBotToken,
                TelegramChatId = _settings.TelegramChatId, TelegramTodosTopicId = _settings.TelegramTodosTopicId,
                ObsidianVaultFolder = _settings.ObsidianVaultFolder, NotesSubfolder = _settings.NotesSubfolder,
                HabiticaEnabled = _settings.HabiticaEnabled, HabiticaUserId = _settings.HabiticaUserId, HabiticaClientId = _settings.HabiticaClientId
            };
            var reviewedLink = TelegramNotesSync.GetTodoMessageLink(settings, entry);
            _deleteDialog = new ConfirmationDialogWindow { Topmost = Topmost };
            _deleteDialog.ConfigureDeleteTodo(entry.Text, reviewedLink != null, _settings);
            bool confirmed = await _deleteDialog.ShowDialog<bool>(this);
            _deleteDialog = null;
            if (!confirmed || _closed) return;
            if (settings.TelegramBotToken != _settings.TelegramBotToken ||
                TelegramNotesSync.GetTodoVaultKey(settings) != TelegramNotesSync.GetTodoVaultKey(_settings) ||
                settings.HabiticaUserId != _settings.HabiticaUserId || settings.HabiticaClientId != _settings.HabiticaClientId ||
                settings.HabiticaEnabled != _settings.HabiticaEnabled)
            {
                ShowError("Your sync account or notes folder changed. Review the todo and choose Delete again.");
                return;
            }
            _snapshot = null;
            ReloadTodos();
            var result = await Task.Run(() => TelegramNotesSync.DeleteTodoEverywhereAsync(settings, entry,
                httpClient: null, reviewedTarget: (reviewedLink?.ChatId, reviewedLink?.MessageId)));
            if (_closed) return;
            if (!result.Success) ShowError(result.ErrorMessage ?? "Could not finish deleting the todo. Try again.");
            else ShowSaveResult(result.ErrorMessage);
            _nextSyncUtc = DateTime.MinValue;
        }
        catch (Exception)
        {
            if (!_closed) ShowError("Deletion could not finish. Refresh and try again.");
        }
        finally
        {
            _deleteDialog = null;
            _deleteInProgress = false;
            if (!_closed)
            {
                _snapshot = null;
                ReloadTodos();
            }
        }
    }

    private async Task SynchronizeTelegramAsync()
    {
        if (_closed || _syncRunning || _deleteInProgress || !_settings.TelegramEnabled || DateTime.UtcNow < _nextSyncUtc) return;
        _syncRunning = true;
        var context = NoticeContext();
        // Keep one coherent account/destination while an HTTP request is in flight.
        var settings = new AppSettings {
            TelegramEnabled = _settings.TelegramEnabled, TelegramBotToken = _settings.TelegramBotToken,
            TelegramChatId = _settings.TelegramChatId, TelegramTodosTopicId = _settings.TelegramTodosTopicId,
            TelegramNotesTopicId = _settings.TelegramNotesTopicId, TelegramRemindersTopicId = _settings.TelegramRemindersTopicId,
            ObsidianVaultFolder = _settings.ObsidianVaultFolder, NotesSubfolder = _settings.NotesSubfolder
        };
        try
        {
            var result = await Task.Run(() => TelegramNotesSync.SyncTodoCompletionsAsync(settings));
            if (_closed || NoticeContext() != context) return;
            _syncError = result.Success ? null : result.ErrorMessage;
            _nextSyncUtc = DateTime.UtcNow.AddSeconds(result.Success ? 2 : 15);
        }
        catch (Exception)
        {
            if (_closed || NoticeContext() != context) return;
            _syncError = "Telegram sync will retry automatically.";
            _nextSyncUtc = DateTime.UtcNow.AddSeconds(15);
        }
        finally { _syncRunning = false; if (!_closed) ReloadTodos(); }
    }

    private void OpenLinkEditor(NoteEntry entry)
    {
        _linkEntry = entry;
        _linkContext = LinkContext();
        ShowSaveResult();
        TodoContentGrid.RowDefinitions = new RowDefinitions("Auto,0,*,Auto,Auto,Auto");
        TodoScrollViewer.IsVisible = TodoOptionsRow.IsVisible = AddTodoButton.IsVisible = ShortcutHint.IsVisible = false;
        TelegramSyncStatus.IsVisible = false;
        TelegramLinkPanel.IsVisible = true;
        LegacyLinkForm.IsVisible = !IsNikaTodo;
        LinkForm.IsVisible = IsNikaTodo;
        if (IsNikaTodo)
        {
            LinkForm.Reference.Text = "";
            ConfigureLinkForm(entry);
            LinkForm.Reference.Focus();
        }
        else
        {
            LinkTaskText.Text = "Link Telegram message for: " + entry.Text;
            TelegramMessageLink.Text = "";
            TelegramMessageLink.Focus();
        }
    }

    private (string Bot, string Vault, string Chat) LinkContext() =>
        (TelegramNotesSync.GetBotIdentity(_settings), TelegramNotesSync.GetTodoVaultKey(_settings),
            TelegramNotesSync.ResolveDestination(_settings, NoteType.Todo).targetChatId);

    private void ConfigureLinkForm(NoteEntry entry)
    {
        LinkForm.Configure(_settings, entry, _organization?.GetPriority(entry) ?? 3, TelegramNotesSync.GetTodoMessageLink(_settings, entry));
        LinkForm.UpdateFeedback(_settings);
        SizeLinkEditor();
    }

    private void SizeLinkEditor()
    {
        double zoom = AppUiScale.Normalize(_settings.UiScalePercent) / 100;
        TodoRoot.Width = 382;
        if ((TodoLayout.LayoutTransform as ScaleTransform)?.ScaleX != zoom)
            TodoLayout.LayoutTransform = zoom == 1 ? null : new ScaleTransform(zoom, zoom);
        TodoOutline.Margin = new Thickness(8 * zoom);
        LinkForm.Measure(new Size(354, double.PositiveInfinity));
        double height = Math.Ceiling((109 + LinkForm.DesiredSize.Height) * zoom);
        if (Width != 400 * zoom || Height != height)
        {
            Width = 400 * zoom;
            Height = height;
            KeepOnScreen();
        }
    }

    private void ConfirmLinkClicked(object? sender, RoutedEventArgs e)
    {
        if (_linkEntry == null) return;
        var input = LinkForm.IsVisible ? LinkForm.Reference : TelegramMessageLink;
        var result = TelegramNotesSync.LinkTodoMessage(_settings, _linkEntry, input.Text ?? "");
        if (!result.Success)
        {
            string error = result.ErrorMessage ?? "Could not save this message link.";
            if (LinkForm.IsVisible) { LinkForm.UpdateFeedback(_settings, error); SizeLinkEditor(); }
            else ShowError(error);
            return;
        }
        ShowSaveResult();
        CloseLinkEditor();
        _nextSyncUtc = DateTime.MinValue;
        _snapshot = null;
        ReloadTodos();
        _ = SynchronizeTelegramAsync();
    }
    private void CloseLinkEditor()
    {
        TelegramLinkPanel.IsVisible = false;
        _linkEntry = null;
        if (LinkForm.IsVisible)
        {
            LinkForm.IsVisible = false;
            TodoLayout.LayoutTransform = null;
            TodoRoot.Width = double.NaN;
            TodoOutline.Margin = new Thickness(8);
            if (IsExpanded) { Width = 400; Height = IsNikaTodo ? 560 : 500; }
            KeepOnScreen();
        }
        TodoContentGrid.RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto,Auto,Auto");
        TodoScrollViewer.IsVisible = TodoOptionsRow.IsVisible = AddTodoButton.IsVisible = ShortcutHint.IsVisible = true;
        ShortcutHint.IsVisible = !IsNikaTodo;
        RefreshNotice();
        if (IsExpanded) Focus();
    }
    private void CancelLinkClicked(object? sender, RoutedEventArgs e) => CloseLinkEditor();

    private void ToggleClicked(object? sender, RoutedEventArgs e) { if (!_dragMoved) ToggleExpanded(); }
    private void AddClicked(object? sender, RoutedEventArgs e) => AddTodoRequested?.Invoke();
    private void HeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressPoint = e.GetPosition(this);
        _dragPress = e;
        _dragMoved = false;
    }
    private void HeaderPointerMoved(object? sender, PointerEventArgs e)
    {
        var delta = e.GetPosition(this) - _pressPoint;
        if (_dragMoved || _dragPress == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || delta.X * delta.X + delta.Y * delta.Y < 36) return;
        _dragMoved = true;
        BeginMoveDrag(_dragPress);
        e.Handled = true;
    }
    private void HeaderPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragMoved) return;
        _positionTimer.Stop();
        _positionTimer.Start();
        e.Handled = true;
    }
    private void RememberDraggedPosition()
    {
        _positionTimer.Stop();
        Position = ClampToScreens(Position, Bounds.Size, Screens.All);
        _anchor = Position;
        _settings.TodoOverlayHasPosition = true;
        _settings.TodoOverlayLeft = Position.X;
        _settings.TodoOverlayTop = Position.Y;
        if (!SettingsStore.Save(_settings)) ShowError("Could not remember the overlay position.");
    }

    private void KeepOnScreen()
    {
        if (_positionReady) Position = ClampToScreens(_anchor, new Size(Width, Height), Screens.All);
    }

    internal static PixelPoint ClampToScreens(PixelPoint anchor, Size logicalSize, IReadOnlyList<Screen> screens)
        => OverlayScreenConstraint.ClampToScreens(anchor, logicalSize, screens);
}
