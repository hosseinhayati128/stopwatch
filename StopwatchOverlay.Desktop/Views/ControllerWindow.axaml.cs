using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Input;
using StopwatchOverlay.Desktop.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using StopwatchOverlay.Platform;

namespace StopwatchOverlay.Desktop.Views;

public partial class ControllerWindow : Window
{
    private readonly TimerSessionManager _timerManager = new();
    private readonly TimerWorkspaceStore _workspaceStore = new();
    private readonly ProjectTimeStore _projectTimeStore = new();
    private ProjectTimeHistory _projectHistory = new();
    private AppSettings _settings = new();
    private TodoOverlayWindow? _todoOverlayWindow;

    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _idleTimer;

    private OverlayWindow? _herdOverlay;
    private readonly Dictionary<Guid, OverlayWindow> _overlays = new();
    private ProjectDashboardWindow? _dashboardWindow;
    private SettingsWindow? _settingsWindow;
    private ShortcutsWindow? _shortcutsWindow;
    private Window? _commandHintWindow;
    private ShortcutAction _activeCommandLeader;
    private bool _petShortcutConflict;
    private DesktopPetWindow? _petControlledAtShortcut;
    private DispatcherTimer? _commandModeTimer;
    private bool _isCommandModeActive;
    private string? _windowsShortcutError;
    private bool _overlaysVisible = true;

    private bool _updatingUi;
    private bool _isExiting;
    private bool _closePromptShowing;
    private readonly bool _previewMode;
    private bool _settingsInteractionActive,_pendingPageScale;
    private bool _pendingDesktopPetSizeSave;

    private TimerSession CurrentTimer => _timerManager.Active ?? _timerManager.Sessions.FirstOrDefault() ?? _emptyTimer;
    private readonly TimerSession _emptyTimer = new(1);

    public ControllerWindow() : this(null)
    {
    }

    // Explicit synthetic settings isolate visual regression previews from user data and services.
    internal ControllerWindow(AppSettings? previewSettings)
    {
        _previewMode = previewSettings != null;
        InitializeComponent();
        WorkspaceHeader.SizeChanged += (_, e) =>
        {
            if (e.PreviousSize.Width != e.NewSize.Width) UpdateHeaderTitleFit();
        };
        ActiveWorkspaceTitle.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty || e.Property == TextBlock.FontFamilyProperty ||
                e.Property == TextBlock.FontWeightProperty || e.Property == FlowDirectionProperty)
                UpdateHeaderTitleFit();
        };

        _settings = previewSettings ?? SettingsStore.Load();
        _timerManager.SelectionChanged += () => _desktopPet?.PlayEventReaction("timer.switched");
        ApplyControllerTheme();
        SizeChanged += (_, _) => UpdateControllerLayout();
        if(!_previewMode)Screens.Changed += OverlayScreensChanged;
        if (previewSettings != null)
        {
            _timer = new DispatcherTimer();
            _saveTimer = new DispatcherTimer();
            _idleTimer = new DispatcherTimer();
            foreach (string name in new[] { "Navigation", "Reading", "Illustration", "Research", "Programming" })
            {
                var timer = _timerManager.Create();
                timer.Name = name;
                timer.Category = "";
                if (name == "Illustration")
                {
                    timer.RestoreElapsed(TimeSpan.FromSeconds(2667), false);
                    timer.LapTimes.Add("Lap 3: 00:44:27.0");
                    timer.LapTimes.Add("Lap 2: 00:29:18.0");
                    timer.LapTimes.Add("Lap 1: 00:14:36.0");
                }
            }
            _timerManager.Activate(_timerManager.Sessions[2]);
            RefreshTimerRail();
            UpdateActiveTimerDisplay();
            return;
        }
        if (PlatformServices.HotKey is PortalHotKeyService portal)
            portal.RegistrationStatusChanged += OnShortcutRegistrationStatusChanged;
        if (_projectTimeStore.TryLoad(out var loadedHistory) && loadedHistory != null)
        {
            _projectHistory = loadedHistory;
            if (_projectHistory.LastDeduplicationPrunedCount > 0)
            {
                _projectTimeStore.Save(_projectHistory);
                ObsidianLogSync.SyncHistory(_projectHistory.CreateView(DateTime.UtcNow), _settings);
            }
        }
        else
        {
            _projectHistory = new ProjectTimeHistory();
        }

        _projectHistory.MinimumIntervalSeconds = _settings.MinimumIntervalSeconds;

        DateTime now = DateTime.UtcNow;
        bool loaded = _workspaceStore.TryLoad(_timerManager, now, now.ToLocalTime());
        if (!loaded || _timerManager.Sessions.Count == 0)
        {
            _timerManager.Create();
        }

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, OnTimerTick);
        _saveTimer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, OnSaveTimerTick);
        _idleTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, OnIdleTimerTick);

        Opened += OnOpened;
        Closing += OnClosing;
        if(!_previewMode) ConfigureDrive();

        RefreshTimerRail();
        UpdateActiveTimerDisplay();

        _timer.Start();
        _saveTimer.Start();
        _idleTimer.Start();
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        InitializePlatformServices();
        StartHabiticaSync();
        StartActivityWatchSync();
        StartInternetMonitor();
        StartPeriodicReview();
        EnsureTodoOverlay().Show();
        if (_settings.DesktopPetVisible) SetDesktopPetVisible(true);
        UpdateOverlayStates();
    }

    private TodoOverlayWindow EnsureTodoOverlay()
    {
        if (_todoOverlayWindow != null) return _todoOverlayWindow;
        var overlay = new TodoOverlayWindow(_settings);
        _todoOverlayWindow = overlay;
        overlay.TodoCompleted += CelebrateDesktopPet;
        overlay.AddTodoRequested += () => OpenTodoEntry(overlay.IsShowingToday);
        overlay.Closed += (_, _) => { if (ReferenceEquals(_todoOverlayWindow, overlay)) _todoOverlayWindow = null; };
        return overlay;
    }

    private void OpenTodoEntry(bool addToToday = false)
    {
        var entry = CreateTodoEntry(addToToday);
        entry.Show();
        ShortcutWindowPresentation.BringForward(entry);
    }

    private NoteEntryWindow CreateTodoEntry(bool addToToday = false)
    {
        var overlay = EnsureTodoOverlay();
        var entry = new NoteEntryWindow(NoteType.Todo, _settings) { AddToToday = addToToday };
        entry.TodoSavedLocally += overlay.ShowSaveResult;
        entry.TodoSavedLocally += _ => _desktopPet?.PlayEventReaction("todo.created");
        entry.Closed += (_, _) => overlay.ReloadTodos();
        return entry;
    }

    private NoteEntryWindow CreateQuickNoteEntry()
    {
        var entry = new NoteEntryWindow(NoteType.Note, _settings);
        entry.QuickNoteSaved += () => _desktopPet?.PlayEventReaction("note.saved");
        return entry;
    }

    private void OnShortcutRegistrationStatusChanged(object? sender, string status)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ToolTip.SetTip(ShortcutsTopButton, status);
            ToolTip.SetTip(NavyShortcutsButton, status);
            ShortcutsTopButton.Content = status.StartsWith("ERROR ") ? "Shortcuts unavailable" : "Shortcuts";
            _shortcutsWindow?.SetRegistrationStatus(status);
        });
    }

    private void InitializePlatformServices()
    {
        try
        {
            PlatformServices.HotKey.UnregisterAll();
            PlatformServices.HotKey.HotKeyPressed -= OnHotKeyPressed;
            PlatformServices.HotKey.CommandKeyPressed -= OnCommandKeyPressed;
            PlatformServices.HotKey.HotKeyPressed += OnHotKeyPressed;
            PlatformServices.HotKey.CommandKeyPressed += OnCommandKeyPressed;

            var noteLeader = _settings.NoteLeaderShortcut ?? AppSettings.DefaultNoteLeaderShortcut();
            PlatformServices.HotKey.RegisterHotKey(ShortcutAction.NoteCommandLeader, noteLeader.Modifiers, noteLeader.VirtualKey);
            var leader = _settings.LeaderShortcut ?? AppSettings.DefaultLeaderShortcut();
            PlatformServices.HotKey.RegisterHotKey(ShortcutAction.CommandLeader, leader.Modifiers, leader.VirtualKey);

            _settings.Shortcuts.TryGetValue(ShortcutAction.ShowActiveOverlay, out var overlaySc);
            _settings.Shortcuts.TryGetValue(ShortcutAction.OpenController, out var ctrlSc);
            if (overlaySc != null)
            {
                PlatformServices.HotKey.RegisterHotKey(ShortcutAction.ShowActiveOverlay, overlaySc.Modifiers, overlaySc.VirtualKey);
            }
            if (ctrlSc != null)
            {
                PlatformServices.HotKey.RegisterHotKey(ShortcutAction.OpenController, ctrlSc.Modifiers, ctrlSc.VirtualKey);
            }
            var petLeader = AppSettings.PetLeaderShortcut;
            _petShortcutConflict = petLeader == leader || petLeader == noteLeader || petLeader == overlaySc || petLeader == ctrlSc;
            if (!_petShortcutConflict)
                PlatformServices.HotKey.RegisterHotKey(ShortcutAction.PetCommandLeader, petLeader.Modifiers, petLeader.VirtualKey);
            if (_windowsShortcutError != null)
            {
                _windowsShortcutError = null;
                OnShortcutRegistrationStatusChanged(this, "Windows shortcuts are available.");
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogRecoverable(ex, "ControllerWindow.InitializePlatformServices");
            if (OperatingSystem.IsWindows())
            {
                _windowsShortcutError = "ERROR Windows could not start the global shortcuts. " + ex.GetBaseException().Message;
                OnShortcutRegistrationStatusChanged(this, _windowsShortcutError);
            }
        }
    }

    private void OnHotKeyPressed(object? sender, ShortcutAction action)
    {
        Dispatcher.UIThread.Post(() =>
        {
            switch (action)
            {
                case ShortcutAction.ShowActiveOverlay:
                    ShowActiveTimerOverlay();
                    break;
                case ShortcutAction.OpenController:
                    ShowControllerFromShortcut();
                    break;
                case ShortcutAction.NoteCommandLeader:
                    if (_isCommandModeActive) ExitShortcutCommandMode();
                    EnterShortcutCommandMode(noteMode: true);
                    break;
                case ShortcutAction.PetCommandLeader:
                    if (_isCommandModeActive) ExitShortcutCommandMode();
                    _petControlledAtShortcut = _desktopPet is { IsKeyboardControlled: true } pet ? pet : null;
                    ShowCommandHint(ShortcutAction.PetCommandLeader, NoteCommandHintWindow.CreatePetHint(_settings), 2);
                    break;
                case ShortcutAction.CommandLeader:
                    if (_isCommandModeActive && _activeCommandLeader == ShortcutAction.CommandLeader)
                    {
                        AdvanceTimerCommandHint();
                    }
                    else
                    {
                        if (_isCommandModeActive) ExitShortcutCommandMode();
                        EnterShortcutCommandMode();
                    }
                    break;
            }
        });
    }

    private void EnterShortcutCommandMode(bool noteMode = false)
    {
        var leader = noteMode ? ShortcutAction.NoteCommandLeader : ShortcutAction.CommandLeader;
        var hint = noteMode ? (Window)new NoteCommandHintWindow(_settings.NoteCommandModeKeys, _settings)
            : new ShortcutCommandHintWindow(_settings.CommandModeKeys, _settings, _timerManager.Active?.DisplayName);
        ShowCommandHint(leader, hint, noteMode ? 5 : 2);
    }

    private void ShowCommandHint(ShortcutAction leader, Window hint, double timeout)
    {
        _isCommandModeActive = true;
        _activeCommandLeader = leader;
        PlatformServices.HotKey.IsInCommandMode = true;

        _commandHintWindow = hint;
        if (OperatingSystem.IsWindows()) hint.ShowActivated = false;
        if (PlatformServices.HotKey is PortalHotKeyService)
        {
            hint.AddHandler(KeyDownEvent, OnPortalCommandKeyDown, RoutingStrategies.Tunnel);
            // Wayland follow-up keys are local input: the hint must own Avalonia keyboard focus.
            hint.Activated += (_, _) => { if (hint.IsVisible) hint.Focus(); };
        }
        hint.Show();
        if (OperatingSystem.IsWindows()) ShortcutWindowPresentation.BringForward(hint, activate: false);
        if (PlatformServices.HotKey is PortalHotKeyService)
        {
            hint.Activate();
            hint.Focus();
        }

        if (_commandModeTimer == null)
        {
            _commandModeTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(timeout)
            };
            _commandModeTimer.Tick += (_, _) => ExitShortcutCommandMode();
        }
        else
        {
            _commandModeTimer.Stop();
            _commandModeTimer.Interval = TimeSpan.FromSeconds(timeout);
        }

        _commandModeTimer.Start();
    }

    private void OnPortalCommandKeyDown(object? sender, KeyEventArgs e)
    {
        uint key = ShortcutsWindow.KeyToVirtualKey(e.Key);
        if (key == 0) return;
        e.Handled = true;
        OnCommandKeyPressed(sender, key);
    }

    private void AdvanceTimerCommandHint()
    {
        if (_commandHintWindow is not ShortcutCommandHintWindow hint) return;
        bool expanded = hint.AdvanceExpansion();
        hint.Show();
        if (OperatingSystem.IsWindows()) ShortcutWindowPresentation.BringForward(hint, activate: false);
        _commandModeTimer?.Stop();
        if (_commandModeTimer != null) _commandModeTimer.Interval = TimeSpan.FromSeconds(expanded ? 5 : 2);
        _commandModeTimer?.Start();
    }

    private void ExitShortcutCommandMode()
    {
        _isCommandModeActive = false;
        _petControlledAtShortcut = null;
        PlatformServices.HotKey.IsInCommandMode = false;
        _commandModeTimer?.Stop();

        if (_commandHintWindow != null)
        {
            try { _commandHintWindow.Close(); } catch { }
            _commandHintWindow = null;
        }
    }

    private void OnCommandKeyPressed(object? sender, uint vk)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isCommandModeActive) return;

            if (ShortcutCommandMap.IsEscape(vk))
            {
                ExitShortcutCommandMode();
                return;
            }

            if (_activeCommandLeader == ShortcutAction.PetCommandLeader)
            {
                var controlledPet = _petControlledAtShortcut;
                ExitShortcutCommandMode();
                if (vk == ShortcutCommandMap.VK_KEY_O) ToggleDesktopPet();
                else if (vk == ShortcutCommandMap.VK_KEY_S) ToggleDesktopPetPanel(PetToolPanel.Stopwatch);
                else if (vk == ShortcutCommandMap.VK_KEY_T) ToggleDesktopPetPanel(PetToolPanel.Todos);
                else if (vk == ShortcutCommandMap.VK_KEY_G)
                {
                    if (controlledPet != null && controlledPet == _desktopPet)
                    {
                        // The Wayland hint may have already ended play by taking focus.
                        controlledPet.StopKeyboardControl();
                    }
                    else
                    {
                        if (_desktopPet == null) SetDesktopPetVisible(true);
                        _desktopPet?.ToggleKeyboardControl();
                    }
                }
                return;
            }

            if (_activeCommandLeader == ShortcutAction.NoteCommandLeader)
            {
                var noteAction = ResolveNoteCommand(vk);
                if (noteAction == 0 && vk == ShortcutCommandMap.VK_SPACE)
                {
                    ExitShortcutCommandMode();
                    var todoOverlay = EnsureTodoOverlay();
                    if (!todoOverlay.IsVisible)
                    {
                        todoOverlay.Show();
                        if (!todoOverlay.IsExpanded) todoOverlay.ToggleExpanded();
                    }
                    else todoOverlay.ToggleExpanded();
                    if (OperatingSystem.IsWindows())
                        ShortcutWindowPresentation.BringForward(todoOverlay, activate: todoOverlay.IsExpanded);
                    return;
                }
                if (noteAction == 0)
                {
                    ExitShortcutCommandMode();
                    return;
                }
                ExitShortcutCommandMode();
                if (noteAction == NoteCommandAction.ToggleTodoOverlay)
                {
                    var todoOverlay = EnsureTodoOverlay();
                    if (todoOverlay.IsVisible) todoOverlay.Hide();
                    else
                    {
                        todoOverlay.Show();
                        if (OperatingSystem.IsWindows())
                            ShortcutWindowPresentation.BringForward(todoOverlay, activate: todoOverlay.IsExpanded);
                        else if (todoOverlay.IsExpanded) todoOverlay.Activate();
                        if (todoOverlay.IsExpanded) todoOverlay.Focus();
                    }
                    return;
                }
                Window? noteWindow = noteAction switch
                {
                    NoteCommandAction.AddTodo => CreateTodoEntry(),
                    NoteCommandAction.AddNote => CreateQuickNoteEntry(),
                    NoteCommandAction.AddReminder => new NoteEntryWindow(NoteType.Reminder, _settings),
                    NoteCommandAction.ViewNotes => CreateNotesViewer(),
                    _ => null
                };
                if (noteWindow != null)
                {
                    noteWindow.Show();
                    ShortcutWindowPresentation.BringForward(noteWindow);
                }
                return;
            }

            if (vk == 0x71 && !ShortcutCommandMap.TryGetAction(vk, _settings.CommandModeKeys, out _))
            {
                AdvanceTimerCommandHint();
                return;
            }

            if (ShortcutCommandMap.TryGetAction(vk, _settings.CommandModeKeys, out var action))
            {
                // Portal follow-up keys require a focused hint, so dismissal also ends local capture.
                if (PlatformServices.HotKey is PortalHotKeyService
                    || action is ShortcutAction.OpenController or ShortcutAction.OpenDashboard or ShortcutAction.NewTimer
                    or ShortcutAction.RenameTimer or ShortcutAction.EditTimer or ShortcutAction.AddRecord
                    or ShortcutAction.CloseTimer or ShortcutAction.ShowAllClocks or ShortcutAction.PeriodicReview
                    or ShortcutAction.SyncActivityWatch)
                {
                    ExitShortcutCommandMode();
                }
                else
                {
                    _commandModeTimer?.Stop();
                    if (_commandModeTimer != null)
                        _commandModeTimer.Interval = TimeSpan.FromSeconds(_settings.CommandChainingTimeoutSeconds);
                    _commandModeTimer?.Start();
                }

                _commandHintWindow?.Hide();
                ExecuteShortcutAction(action);
                (_commandHintWindow as ShortcutCommandHintWindow)?.UpdateActiveTimer(_timerManager.Active?.DisplayName);
            }
            else
            {
                ExitShortcutCommandMode();
            }
        });
    }

    private void ExecuteShortcutAction(ShortcutAction action)
    {
        switch (action)
        {
            case ShortcutAction.StartStop:
                ToggleStartPause();
                break;
            case ShortcutAction.Reset:
                ResetActiveTimer();
                break;
            case ShortcutAction.ToggleOverlay:
                ToggleActiveTimerOverlay();
                break;
            case ShortcutAction.Lap:
                AddLap();
                break;
            case ShortcutAction.ToggleClock:
                ToggleClockMode();
                break;
            case ShortcutAction.NewTimer:
                CreateNewTimer();
                break;
            case ShortcutAction.NextTimer:
                SelectNextTimer();
                break;
            case ShortcutAction.CloseTimer:
                CloseSession(CurrentTimer);
                break;
            case ShortcutAction.RenameTimer:
                RenameTimerMenuItem_Click(this, new RoutedEventArgs());
                break;
            case ShortcutAction.EditTimer:
                OpenTimerEditor(CurrentTimer);
                break;
            case ShortcutAction.OpenDashboard:
                DashboardButton_Click(this, new RoutedEventArgs());
                if (_dashboardWindow != null) ShortcutWindowPresentation.BringForward(_dashboardWindow);
                break;
            case ShortcutAction.OpenController:
                ShowControllerFromShortcut();
                break;
            case ShortcutAction.UndoTimerEdit:
                UndoTimerEdit();
                break;
            case ShortcutAction.AddRecord:
                OpenAddRecord();
                break;
            case ShortcutAction.SyncActivityWatch:
                SyncActivityWatchFromShortcut();
                break;
            case ShortcutAction.PeriodicReview:
                OpenPeriodicReview();
                break;
            case ShortcutAction.SeparateOverlay:
                SeparateActiveSession();
                break;
            case ShortcutAction.MergeOverlay:
                MergeActiveSession();
                break;
            case ShortcutAction.NextSeparatedOverlay:
                SwitchSeparatedOverlay();
                break;
            case ShortcutAction.ShowAllClocks:
                OpenTimerPicker();
                break;
            case ShortcutAction.ToggleActiveClocks:
                ToggleActiveClocksShelf();
                break;
            case ShortcutAction.ToggleCombinedOverlay:
                ToggleCombinedOverlay();
                break;
            case ShortcutAction.ShowActiveOverlay:
                ShowActiveTimerOverlay();
                break;
        }
    }

    private TimerSession? GetActiveHerdSession()
    {
        var herd = _timerManager.HerdSessions;
        if (herd.Count == 0) return null;
        if (_timerManager.Active != null && !_timerManager.Active.IsSeparated)
            return _timerManager.Active;
        return herd[0];
    }

    private OverlayWindow EnsureHerdOverlay()
    {
        if (_herdOverlay != null) return _herdOverlay;

        _herdOverlay = new OverlayWindow();
        var overlay = _herdOverlay;
        overlay.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_herdOverlay, overlay)) return;
            _herdOverlay = null;
            ClearDisplayOverlays(overlay);
            if (!_isExiting && GetActiveHerdSession() is { } session)
            {
                _overlayVisibilityOverrides[session.Id] = false;
                RefreshSettingsOverlayVisibility();
            }
        };
        _herdOverlay.SetSeparateMergeState(false);
        _herdOverlay.SetClickThrough(_settings.ClickThrough);
        _herdOverlay.SetHideFromCapture(_settings.HideOverlayFromCapture);

        WireOverlayCommands(_herdOverlay,GetActiveHerdSession);

        ApplyOverlayStyle(_herdOverlay);
        return _herdOverlay;
    }

    private OverlayWindow GetOrCreateSeparatedOverlay(TimerSession session)
    {
        if (_overlays.TryGetValue(session.Id, out var existing))
            return existing;

        var overlay = new OverlayWindow();
        overlay.Closed += (_, _) =>
        {
            if (_overlays.GetValueOrDefault(session.Id) != overlay) return;
            _overlays.Remove(session.Id);
            ClearDisplayOverlays(overlay);
            // Merge/delete change membership before closing their old window.
            // A native close hides the overlay while leaving its timer intact.
            if (!_isExiting && session.IsSeparated && _timerManager.Sessions.Contains(session))
            {
                _overlayVisibilityOverrides[session.Id] = false;
                RefreshSettingsOverlayVisibility();
            }
        };
        overlay.SetTimerName(session.Name);
        overlay.UpdateTime(FormatDisplayTime(session));
        overlay.SetRunning(session.IsRunning);
        overlay.SetSeparateMergeState(true);
        overlay.SetClickThrough(_settings.ClickThrough);
        overlay.SetHideFromCapture(_settings.HideOverlayFromCapture);

        WireOverlayCommands(overlay,()=>session);

        ApplyOverlayStyle(overlay);
        if (_herdOverlay != null)
        {
            var herdPos = _herdOverlay.Position;
            overlay.Position = new PixelPoint(herdPos.X + 40, herdPos.Y + 40);
        }
        _overlays[session.Id] = overlay;
        return overlay;
    }

    private void UpdateOverlayStates()
    {
        UpdateDesktopPetTimerState();
        var herd = _timerManager.HerdSessions;
        var active = _timerManager.Active;

        if (herd.Count > 0)
        {
            var herdOverlay = EnsureHerdOverlay();
            var herdSession = GetActiveHerdSession();
            if (herdSession != null)
            {
                herdOverlay.SetTimerName(herdSession.Name);
                herdOverlay.UpdateTime(FormatDisplayTime(herdSession));
                herdOverlay.SetRunning(herdSession.IsRunning);
                herdOverlay.SetRecIndicatorVisible(ShowTimerRec(herdSession));
                herdOverlay.SetPauseResumeEnabled(herdSession.Mode != 1);

                bool isHerdActive = active != null && !active.IsSeparated && herdSession == active;
                herdOverlay.SetActive(isHerdActive);
                herdOverlay.SetInactiveSeparated(!isHerdActive, StopwatchAppearancePolicy.ResolveInactiveOpacityPercent(_settings) / 100.0);
                herdOverlay.SetSeparateMergeState(false);
                ApplyTimerOverlayVisibility(herdOverlay, herdSession);
            }
        }
        else if (_herdOverlay != null)
        {
            _herdOverlay.Hide();
            ClearDisplayOverlays(_herdOverlay);
        }

        var separatedIds = _timerManager.SeparatedSessions.Select(s => s.Id).ToHashSet();
        var toRemove = _overlays.Keys.Where(id => !separatedIds.Contains(id)).ToList();
        foreach (var id in toRemove)
        {
            _overlays[id].Close();
            _overlays.Remove(id);
        }

        foreach (var session in _timerManager.SeparatedSessions)
        {
            var overlay = GetOrCreateSeparatedOverlay(session);
            overlay.SetTimerName(session.Name);
            overlay.UpdateTime(FormatDisplayTime(session));
            overlay.SetRunning(session.IsRunning);
            overlay.SetRecIndicatorVisible(ShowTimerRec(session));
            overlay.SetPauseResumeEnabled(session.Mode != 1);

            bool isSessionActive = session == active;
            overlay.SetActive(isSessionActive);
            overlay.SetInactiveSeparated(!isSessionActive, StopwatchAppearancePolicy.ResolveInactiveOpacityPercent(_settings) / 100.0);
            overlay.SetSeparateMergeState(true);
            ApplyTimerOverlayVisibility(overlay, session);
        }

        RefreshSettingsOverlayVisibility();
        if (_activeClocksShelf?.IsVisible == true)
            UpdateActiveClocksShelf();
    }

    private void RefreshSettingsOverlayVisibility()
    {
        if (_settingsWindow == null) return;
        var active = _timerManager.Active;
        _settingsWindow.SetActiveOverlayVisibility(active != null ? IsTimerOverlayVisible(active) : null);
        var overlay = active?.IsSeparated == true ? _overlays.GetValueOrDefault(active.Id) : _herdOverlay;
        _settingsWindow.SetPlacementSource(active, overlay?.Bounds.Size ?? default);
    }

    private void SeparateActiveSession()
    {
        var session = CurrentTimer;
        if (session == null || session.IsSeparated) return;
        _timerManager.Separate(session);
        GetOrCreateSeparatedOverlay(session);
        UpdateOverlayStates();
        RefreshTimerRail();
        UpdateActiveTimerDisplay();
        _desktopPet?.PlayEventReaction("overlay.separated");
    }

    private void MergeActiveSession()
    {
        var session = CurrentTimer;
        if (session == null || !session.IsSeparated) return;
        _timerManager.Merge(session);
        if (_overlays.TryGetValue(session.Id, out var overlay))
        {
            overlay.Close();
            _overlays.Remove(session.Id);
        }
        UpdateOverlayStates();
        RefreshTimerRail();
        UpdateActiveTimerDisplay();
        _desktopPet?.PlayEventReaction("overlay.merged");
    }

    private void SwitchSeparatedOverlay()
    {
        var next = _timerManager.CycleNextSeparatedOrHerd();
        if (next != null)
        {
            RefreshTimerRail();
            UpdateActiveTimerDisplay();
            UpdateOverlayStates();
        }
    }

    private void ApplyOverlayStyle(OverlayWindow overlay)
        => overlay.ApplyAppearance(_settings);

    private static Color ParseColor(string name, Color fallback) => name switch
    {
        "White" => Colors.White,
        "Yellow" => Colors.Yellow,
        "Cyan" => Colors.Cyan,
        "Lime" => Colors.Lime,
        "Orange" => Colors.Orange,
        "Red" => Colors.Red,
        "Magenta" => Colors.Magenta,
        "Charcoal" => Color.FromRgb(44, 41, 36),
        "Dark Gray" => Colors.DarkGray,
        "Blue" => Colors.Blue,
        "Black" => Colors.Black,
        _ => fallback
    };

    private void OnTimerTick(object? sender, EventArgs e)
    {
        DateTime now = DateTime.UtcNow;

        foreach (var session in _timerManager.Sessions)
        {
            int runningMode = session.Mode == 1 ? session.LastNonClockMode : session.Mode;
            if (!session.IsRunning || runningMode != 2) continue;

            var delta = session.LastCountdownUpdateUtc == default ? TimeSpan.Zero : now - session.LastCountdownUpdateUtc;
            session.LastCountdownUpdateUtc = now;
            var previousRemaining = session.CountdownRemaining;
            var remaining = session.UseClockTarget && session.ClockTarget != default
                ? session.ClockTarget - now.ToLocalTime()
                : previousRemaining - delta;
            session.CountdownRemaining = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
            if (remaining <= TimeSpan.Zero)
            {
                PauseBehaviorTimer(session, now);
                CelebrateDesktopPet();
            }
            else if (previousRemaining >= CountdownHeadsUpThreshold && remaining < CountdownHeadsUpThreshold)
            {
                _desktopPet?.PlayEventReaction("countdown.near_end");
            }
        }

        UpdateOverlayStates();
        UpdateActiveTimerDisplayAt(now);
        UpdateLiveRail(now);
        UpdateInternetTimerState();
    }

    private void UpdateActiveTimerDisplay() => UpdateActiveTimerDisplayAt(DateTime.UtcNow);

    private void UpdateActiveTimerDisplayAt(DateTime nowUtc)
    {
        var session = CurrentTimer;
        bool nika = Classes.Contains("nika");
        bool navyCountdown = nika && session.Mode == 2;
        if (navyCountdown) UpdateCountdownSetup(session, nowUtc.ToLocalTime());
        else _lastCountdownView = null;
        TimeDisplay.Text = navyCountdown && !session.IsRunning && !session.CountdownInitialized && _setupRemaining is { } pending
            ? FormatTime(pending, false, _settings.TimeFormat)
            : FormatDisplayTime(session, nowUtc);
        bool empty = _timerManager.Active == null;
        WorkspaceHeader.Classes.Set("emptyHeader", empty);
        ActiveWorkspaceTitle.Text = empty ? (nika ? "No timers yet" : "No timers") : session.DisplayName;

        bool hasProject = !string.IsNullOrWhiteSpace(session.Name);
        string catBadge = !string.IsNullOrWhiteSpace(session.Category) ? $" [{session.Category}]" : "";
        ProjectSubtitle.IsVisible = !Classes.Contains("nika") && (hasProject || !string.IsNullOrWhiteSpace(session.Category));
        ProjectSubtitle.Text = hasProject ? $"Project: {session.Name}{catBadge}" : $"[{session.Category}]";

        bool clock = session.Mode == 1;
        string state = TimerRailItemViewModel.StateOf(session);
        if (TimerRailList.SelectedItem is TimerRailItemViewModel row && row.Session == session)
            row.UpdateDisplay(TimeDisplay.Text!, state);
        StartStopButton.Content = session.IsRunning ? "Pause" : nika && state == "Paused" ? "Resume" : "Start";
        LapButton.IsEnabled = ResetButton.IsEnabled = _timerManager.Active != null && !clock;
        StartStopButton.IsEnabled = ResetButton.IsEnabled && (!navyCountdown || session.IsRunning || _setupRemaining.HasValue);
        if (_openTimerActions != null) DismissStaleTimerActions();
        RecIndicator.IsVisible = ShowTimerRec(session) && !Classes.Contains("nika");

        StatusDot.Fill = session.IsRunning ? Brushes.LimeGreen : Classes.Contains("nika") ? Brushes.Peru : Brushes.Gray;
        bool hasShortcutFeedback = nowUtc < _shortcutFeedbackUntil;
        StatusText.Text = hasShortcutFeedback ? _shortcutFeedback : session.IsRunning ? "Running" : "Paused";
        if (nika)
        {
            Classes.Set("controllerClock", clock);
            ActiveTimerCaption.Text = session.Mode switch { 1 => "Local time", 2 => "Time remaining", 3 => "Timecode", _ => "Elapsed time" };
            ActiveTimerState.Classes.Set("live", clock || session.IsRunning);
            ActiveTimerStatus.Text = hasShortcutFeedback ? _shortcutFeedback
                : _timerManager.Active == null ? "No timer" : clock ? "Live" : state;
            UpdateControllerFooter(_timerManager.Active, state);
        }

        LapListBox.ItemsSource = nika ? null : session.LapTimes;
        LapPlaceholder.IsVisible = session.LapTimes.Count == 0;
        UpdateNikaDetails();

        UpdateModeRadios();
        ToggleCombinedMenuItem.Header = session.IsSeparated ? "Merge with herd overlay" : "Separate clock overlay";
        CombinedRailStatus.Text = session.IsSeparated ? "Separated overlay" : "Herd overlay";
    }

    private void ToggleClockMode()
    {
        if (_timerManager.Active == null) return;
        var session = CurrentTimer;
        if (session.Mode == 1)
        {
            session.Mode = session.LastNonClockMode;
        }
        else
        {
            session.LastNonClockMode = session.Mode;
            session.Mode = 1;
        }
        UpdateModeRadios();
        RefreshTimerRail();
        UpdateActiveTimerDisplay();
        UpdateOverlayStates();
    }

    private void UpdateModeRadios()
    {
        _updatingUi = true;
        try
        {
            ControllerModeTrack.IsEnabled = _timerManager.Active != null || !Classes.Contains("nika");
            int mode = ControllerModeTrack.IsEnabled ? CurrentTimer.Mode : -1;
            StopwatchModeRadio.IsChecked = mode == 0;
            ClockModeRadio.IsChecked = mode == 1;
            CountdownModeRadio.IsChecked = mode == 2;
            TimecodeModeRadio.IsChecked = mode == 3;
            CountdownPanel.IsVisible = mode == 2;
            if (mode == 2) UpdateCountdownInputs(CurrentTimer);
        }
        finally
        {
            _updatingUi = false;
        }
    }

    private string FormatDisplayTime(TimerSession session) => FormatDisplayTime(session, DateTime.UtcNow);

    private string FormatDisplayTime(TimerSession session, DateTime nowUtc) => FormatDisplayTime(session, nowUtc, _settings.TimeFormat);

    private string FormatDisplayTime(TimerSession session, DateTime nowUtc, int format)
    {
        TimeSpan time = session.Mode switch
        {
            1 => nowUtc.ToLocalTime().TimeOfDay,
            2 => session.CountdownRemaining,
            _ => session.Elapsed
        };

        string text = FormatTime(time, session.Mode == 1, format);
        return session.Mode == 1 && _settings.BlinkColon && nowUtc.Millisecond >= 500 ? text.Replace(':', ' ') : text;
    }

    internal static string FormatTime(TimeSpan time, bool clock, int format)
    {
        string sign = time < TimeSpan.Zero ? "-" : "";
        time = time.Duration();
        long hours = (long)time.TotalHours;
        long minutes = clock ? time.Minutes : (long)time.TotalMinutes;
        return format switch
        {
            1 => $"{sign}{hours:00}:{time.Minutes:00}:{time.Seconds:00}",
            2 => $"{sign}{minutes:00}:{time.Seconds:00}.{time.Milliseconds / 100:0}",
            3 => $"{sign}{minutes:00}:{time.Seconds:00}",
            4 => $"{sign}{hours:00}:{time.Minutes:00}",
            _ => $"{sign}{hours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds / 100:0}"
        };
    }

    private List<TimerRailItemViewModel> _railItems = [];
    private long _lastRailTick = -1;
    private void UpdateLiveRail(DateTime now)
    {
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        long tick = now.Ticks / (TimeSpan.TicksPerMillisecond * 100);
        if (_lastRailTick == tick) return;
        _lastRailTick = tick;
        foreach (var row in _railItems)
        {
            var timer = row.Session;
            if (timer == _timerManager.Active || (timer.Mode != 1 && !timer.IsRunning && !row.IsRunning)) continue;
            row.UpdateDisplay(FormatDisplayTime(timer, now), TimerRailItemViewModel.StateOf(timer));
        }
    }

    private void RefreshTimerRail()
    {
        _updatingUi = true;
        try
        {
            var sessions = _timerManager.Sessions;
            bool replace = !_railItems.Select(row => row.Session).SequenceEqual(sessions);
            if (replace) _railItems = sessions.Select(s => new TimerRailItemViewModel(s)).ToList();
            var now = DateTime.UtcNow;
            foreach (var row in _railItems)
            {
                row.UpdateMetadata();
                row.UpdateDisplay(FormatDisplayTime(row.Session, now), TimerRailItemViewModel.StateOf(row.Session));
            }
            if (replace) TimerRailList.ItemsSource = _railItems;
            TimerRailList.SelectedItem = _railItems.FirstOrDefault(row => row.Session == _timerManager.Active);
        }
        finally
        {
            _updatingUi = false;
        }
    }

    private void OnSaveTimerTick(object? sender, EventArgs e)
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            _workspaceStore.Save(_timerManager, now);
        }
        catch (Exception ex)
        {
            CrashLogger.LogRecoverable(ex, "ControllerWindow.SaveSnapshot");
        }
    }

    private void OnIdleTimerTick(object? sender, EventArgs e)
    {
        try
        {
            ApplyIdleStop(PlatformServices.IdleDetection.GetIdleTime(), DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            CrashLogger.LogRecoverable(ex, "ControllerWindow.IdleCheck");
        }
    }

    private void ToggleStartPause()
    {
        ToggleSessionStartPause(CurrentTimer);
    }

    private void ToggleSessionStartPause(TimerSession session)
    {
        if (session.Mode == 1 || !_timerManager.Sessions.Contains(session)) return;
        bool pausing = session.IsRunning;
        if (pausing) PauseBehaviorTimer(session, DateTime.UtcNow);
        else if (!StartBehaviorTimer(session)) return;

        UpdateActiveTimerDisplay();
        RefreshTimerRail();

        UpdateOverlayStates();
        if (pausing && !_timerManager.Sessions.Any(timer => timer.IsRunning))
            _desktopPet?.OnLastTimerPaused();
    }

    private void ResetActiveTimer()
    {
        ResetSession(CurrentTimer);
    }

    private void ResetSession(TimerSession session)
    {
        if (!_timerManager.Sessions.Contains(session) || session.Mode == 1) return;
        session.IsRunning = false;
        session.ResetElapsed();
        session.LastPauseUtc = null;
        _behaviorRunStarts.Remove(session.Id);
        session.LapTimes.Clear();
        session.LapCount = 0;
        session.CountdownRemaining = session.UseClockTarget ? TimeSpan.Zero : session.CountdownDuration;
        session.CountdownInitialized = false;
        ClearCountdownError(session);
        session.LastCountdownUpdateUtc = default;

        UpdateActiveTimerDisplay();
        RefreshTimerRail();

        UpdateOverlayStates();
        _desktopPet?.PlayEventReaction("timer.reset");
    }

    private void AddLap()
    {
        var session = CurrentTimer;
        if (_timerManager.Active == null || session.Mode == 1) return;
        int format = Classes.Contains("nika") ? 0 : _settings.TimeFormat;
        string lapStr = $"Lap {session.LapTimes.Count + 1}: {FormatDisplayTime(session, DateTime.UtcNow, format)}";
        session.LapTimes.Insert(0, lapStr);
        _desktopPet?.PlayEventReaction("timer.lap");
        UpdateActiveTimerDisplay();
    }

    private void ToggleOverlayVisibility()
    {
        var active = _timerManager.Active;
        bool wasVisible = active != null && IsTimerOverlayVisible(active);
        _overlaysVisible = !_overlaysVisible;
        _overlayVisibilityOverrides.Clear();
        ToggleOverlayButton.Content = _overlaysVisible ? "Hide overlay" : "Show overlay";
        if (active != null && !wasVisible && _overlaysVisible) AutoStartShownTimer(active);
        UpdateOverlayStates();
    }

    private async void CreateNewTimer()
    {
        if (RaiseOpenTimerDialog()) return;
        var dialog = CreateProjectChooser(null);
        await ShowTimerCommandDialog(dialog);
        if (!dialog.WasAccepted || _isExiting) return;

        var session = _timerManager.Create();
        ApplyProjectChoice(session, dialog);
        RefreshTimerRail();
        UpdateActiveTimerDisplay();
        UpdateOverlayStates();
        _desktopPet?.PlayEventReaction("timer.created");
    }

    private void SelectNextTimer()
    {
        var next = _timerManager.CycleNext();
        if (next != null)
        {
            RefreshTimerRail();
            UpdateActiveTimerDisplay();
            UpdateOverlayStates();
        }
    }

    private void ToggleCombinedOverlay()
    {
        if (CurrentTimer.IsSeparated)
        {
            MergeActiveSession();
        }
        else
        {
            SeparateActiveSession();
        }
    }

    private async void CloseSession(TimerSession session)
    {
        if (RaiseOpenTimerDialog() || !_timerManager.Sessions.Contains(session)) return;
        string targetName = session.DisplayName;
        var dialog = new ConfirmationDialogWindow(
            "Close Timer",
            "Close Timer",
            $"Are you sure you want to close '{targetName}'?",
            "Close",
            destructive: true);
        dialog.ConfigureCloseTimer(session, FormatDisplayTime(session), _settings);
        await ShowTimerCommandDialog(dialog);

        if (dialog.Result) CompleteCloseSession(session);
    }

    private void CompleteCloseSession(TimerSession session)
    {
        if (_isExiting || !_timerManager.Close(session)) return;
        _behaviorRunStarts.Remove(session.Id);
        ClearCountdownError(session);
        _overlayVisibilityOverrides.Remove(session.Id);
        if (_lastTimerEdit?.Session == session) _lastTimerEdit = null;

        if (_overlays.TryGetValue(session.Id, out var overlay))
        {
            overlay.Close();
            _overlays.Remove(session.Id);
        }

        RefreshTimerRail();
        UpdateActiveTimerDisplay();
        UpdateOverlayStates();
        _desktopPet?.PlayEventReaction("timer.closed");
    }

    private async void OpenTimerEditor(TimerSession session)
    {
        if (RaiseOpenTimerDialog() || !_timerManager.Sessions.Contains(session)) return;
        var projectNames = _projectHistory.ProjectNames.ToList();
        var intervals = _projectHistory.GetIntervalsForTimer(session.Id);
        var editor = new TimerEditorWindow(session, projectNames, intervals, canUndo: _lastTimerEdit?.Session == session, settings: _settings);
        await ShowTimerCommandDialog(editor);
        if (_isExiting || !_timerManager.Sessions.Contains(session)) return;
        if (editor.UndoRequested)
        {
            UndoTimerEdit();
        }
        else if (editor.DeleteTimerRequested)
        {
            CompleteCloseSession(session);
        }
        else if (editor.WasSaved)
        {
            SaveTimerEditUndo(session);
            if (editor.DiscardRecordsRequested)
                _projectHistory.DiscardAllIntervalsForTimer(session.Id);
            else if (editor.Delta != TimeSpan.Zero)
                _projectHistory.AdjustIntervalsForTimer(session.Id, editor.Delta, session.Name, DateTime.UtcNow, editor.NewIsRunning);
            session.IsRunning = session.Mode != 1 && editor.NewIsRunning;
            if (session.Mode == 2)
            {
                session.CountdownRemaining = editor.NewTimeValue;
                if (session.UseClockTarget) session.ClockTarget = DateTime.Now + session.CountdownRemaining;
                session.RestoreElapsed(session.Elapsed, session.IsRunning);
            }
            else if (session.Mode != 1)
                session.RestoreElapsed(editor.NewTimeValue, session.IsRunning);
            ResetBehaviorRunBoundary(session);
            session.LastCountdownUpdateUtc = session.IsRunning ? DateTime.UtcNow : default;
            session.Name = editor.NewProjectName ?? "";
            session.Category = editor.NewCategory;
            session.ScorePerHour = editor.NewScorePerHour;
            if (!string.IsNullOrWhiteSpace(session.Name))
            {
                _projectHistory.SetProjectCategory(session.Name, editor.NewCategory);
                _projectHistory.SetProjectScorePerHour(session.Name, editor.NewScorePerHour);
            }
            _projectTimeStore.Save(_projectHistory);
            if (_settings.AddProjectCategory(editor.NewCategory))
            {
                SettingsStore.Save(_settings);
            }
            UpdateActiveTimerDisplay();
            RefreshTimerRail();
            UpdateOverlayStates();
        }
    }

    private void TimerRailList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi) return;
        if (TimerRailList.SelectedItem is TimerRailItemViewModel vm)
        {
            var session = _timerManager.Sessions.FirstOrDefault(s => s.Id == vm.Id);
            if (session != null)
            {
                _timerManager.Activate(session);
                UpdateActiveTimerDisplay();
                UpdateOverlayStates();
            }
        }
    }

    private void ModeRadio_Checked(object? sender, RoutedEventArgs e)
    {
        if (_updatingUi || sender is not RadioButton { IsChecked: true } selected) return;

        // Checked can fire before the group unchecks its previous selection.
        // Only the event's button identifies the user's requested mode reliably.
        int mode = selected == StopwatchModeRadio ? 0
            : selected == ClockModeRadio ? 1
            : selected == CountdownModeRadio ? 2
            : selected == TimecodeModeRadio ? 3 : -1;
        if (mode < 0) return;

        var session = CurrentTimer;
        if (mode == 1 && session.Mode != 1) session.LastNonClockMode = session.Mode;
        session.Mode = mode;
        UpdateActiveTimerDisplay();
        RefreshTimerRail();
    }

    private void CountdownTypeRadio_Checked(object? sender, RoutedEventArgs e)
    {
        if (_updatingUi || sender is not RadioButton { IsChecked: true } selected || SmartCountdownInputBox == null) return;
        if (_timerManager.Active is not { Mode: 2, IsRunning: false } session) return;
        if (session.UseClockTarget && selected == CountdownDurationRadio)
        {
            var resolved = ParseCountdownInput(CountdownInput(session), true, DateTime.Now);
            if (resolved.Target is { } target)
            {
                session.ClockTargetHoursText = target.ToString("HH");
                session.ClockTargetMinutesText = target.ToString("mm");
                session.ClockTargetSecondsText = target.ToString("ss");
            }
            session.SmartInputText = $"{session.CountdownMinutesText}m {session.CountdownSecondsText}s";
        }
        else if (selected == CountdownUntilRadio)
            session.SmartInputText = "";
        session.UseClockTarget = selected == CountdownUntilRadio;
        session.CountdownInitialized = false;
        session.CountdownRemaining = session.UseClockTarget ? TimeSpan.Zero : session.CountdownDuration;
        if (!session.UseClockTarget && int.TryParse(session.CountdownMinutesText, out int minutes)
            && int.TryParse(session.CountdownSecondsText, out int seconds))
            session.CountdownDuration = session.CountdownRemaining = TimeSpan.FromSeconds(Math.Clamp(minutes, 0, 999) * 60 + Math.Clamp(seconds, 0, 59));
        ClearCountdownError(session);
        UpdateActiveTimerDisplay();
    }

    private void PresetButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int minutes))
        {
            if (_timerManager.Active is not { Mode: 2, IsRunning: false } session) return;
            session.CountdownMinutesText = minutes.ToString();
            session.CountdownSecondsText = "00";
            session.SmartInputText = $"{minutes}m";
            session.UseClockTarget = false;
            session.CountdownInitialized = false;
            CurrentTimer.CountdownDuration = TimeSpan.FromMinutes(minutes);
            CurrentTimer.CountdownRemaining = CurrentTimer.CountdownDuration;
            ClearCountdownError(session);
            UpdateActiveTimerDisplay();
        }
    }

    private void StartStopButton_Click(object? sender, RoutedEventArgs e) => ToggleStartPause();
    private void LapButton_Click(object? sender, RoutedEventArgs e) => AddLap();
    private void ResetButton_Click(object? sender, RoutedEventArgs e) => ResetActiveTimer();
    private void ToggleOverlayButton_Click(object? sender, RoutedEventArgs e) => ToggleOverlayVisibility();
    private void NewTimerMenuItem_Click(object? sender, RoutedEventArgs e) => CreateNewTimer();
    private void NextTimerMenuItem_Click(object? sender, RoutedEventArgs e) => SelectNextTimer();
    private void ToggleCombinedOverlayMenuItem_Click(object? sender, RoutedEventArgs e) => ToggleCombinedOverlay();
    private void EditTimerMenuItem_Click(object? sender, RoutedEventArgs e) => OpenTimerEditor(CurrentTimer);
    private void CloseTimerMenuItem_Click(object? sender, RoutedEventArgs e) => CloseSession(CurrentTimer);

    private async void RenameTimerMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        var session = CurrentTimer;
        if (RaiseOpenTimerDialog() || !_timerManager.Sessions.Contains(session)) return;
        var dialog = CreateProjectChooser(session);
        await ShowTimerCommandDialog(dialog);
        if (!dialog.WasAccepted || _isExiting || !_timerManager.Sessions.Contains(session)) return;
        ApplyProjectChoice(session, dialog);
        UpdateActiveTimerDisplay();
        RefreshTimerRail();
        UpdateOverlayStates();
    }

    private bool SetProjectScore(string projectName, double scorePerHour)
    {
        if (string.IsNullOrWhiteSpace(projectName))
            return false;

        bool updated = _projectHistory.SetProjectScorePerHour(projectName, scorePerHour);
        if (updated)
        {
            foreach (var timer in _timerManager.Sessions.Where(t => string.Equals(t.Name, projectName, StringComparison.OrdinalIgnoreCase)))
            {
                timer.ScorePerHour = scorePerHour;
            }
            _projectTimeStore.Save(_projectHistory);
        }
        return updated;
    }

    private void DashboardButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_dashboardWindow == null || !_dashboardWindow.IsVisible)
        {
            _dashboardWindow = new ProjectDashboardWindow(
                () => _projectHistory.CreateView(DateTime.UtcNow),
                AddProjectRecord,
                (id, name, start, end) =>
                {
                    var result = _projectHistory.UpdateClosedInterval(id, name, start, end);
                    if (result.Status == ProjectRecordMutationStatus.Success)
                    {
                        _projectTimeStore.Save(_projectHistory);
                    }
                    return result;
                },
                id =>
                {
                    var result = _projectHistory.DeleteClosedInterval(id);
                    if (result.Status == ProjectRecordMutationStatus.Success)
                    {
                        _projectTimeStore.Save(_projectHistory);
                    }
                    return result;
                },
                () => true,
                () => null,
                _settings,
                projectName =>
                {
                    var result = _projectHistory.DeleteProject(projectName);
                    if (result.Status == ProjectDeletionStatus.Success)
                    {
                        _projectTimeStore.Save(_projectHistory);
                    }
                    return result;
                },
                SetProjectScore);
            _dashboardWindow.Closed += (_, _) => _dashboardWindow = null;
            _dashboardWindow.Show();
        }
        else
        {
            _dashboardWindow.Activate();
        }
    }

    private void SettingsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_settingsWindow == null || !_settingsWindow.IsVisible)
        {
            if (PlatformServices.Startup.IsSupported)
                _settings.StartWithWindows = PlatformServices.Startup.IsEnabled();
            UpdateInternetTimerState();
            _settingsWindow = new SettingsWindow(_settings, () => _projectHistory.CreateView(DateTime.UtcNow), null, null, null,
                _internetMonitorService is {} monitor ? monitor.TestConnectionAsync : null,
                () => System.Threading.Volatile.Read(ref _internetHasRunningTimer) != 0);
            if (_internetLastResult != null) _settingsWindow.UpdateInternetConnection(_internetLastResult);
            _settingsWindow.SettingsChanged += OnSettingsChanged;
            _settingsWindow.DriveConfigurationChanged += ConfigureDrive;
            ShowDriveStatus();
            _settingsWindow.SettingsInteractionStarted += () => _settingsInteractionActive = _settingsWindow?.IsDesktopPetSizeInteractionActive != true;
            _settingsWindow.SettingsInteractionCompleted += CompleteSettingsInteraction;
            _settingsWindow.ShowOverlayRequested += ToggleActiveTimerOverlay;
            RefreshSettingsOverlayVisibility();
            _settingsWindow.PeriodicReviewRequested += OpenPeriodicReview;
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        else
        {
            _settingsWindow.Activate();
        }
    }

    private PocketAuto? _driveAuto;
    private void ShowDriveStatus() => _settingsWindow?.ShowDriveStatus(_driveAuto?.Status ??
        (_settings.DriveSyncSeconds==0 ? "Auto-sync off." : "Confirm a first sync to enable automatic updates."));

    private void ConfigureDrive()
    {
        _driveAuto?.Dispose();
        _driveAuto=null;
        if (OperatingSystem.IsWindows() && !_previewMode && _settings.DriveSyncSeconds>0 &&
            !string.IsNullOrWhiteSpace(_settings.ObsidianVaultFolder))
        {
            try
            {
                var folder=ObsidianNotesSync.GetNotesFolder(_settings.ObsidianVaultFolder,_settings.NotesSubfolder);
                if (Directory.Exists(folder) && File.Exists(PocketDrive.StatePath(folder)) && new PocketDrive().Saved)
                    _driveAuto=new PocketAuto(folder,_settings.DriveSyncSeconds);
            }
            catch(Exception ex) { CrashLogger.LogRecoverable(ex,"Drive auto-sync"); }
        }
        ShowDriveStatus();
    }

    private bool _pendingTypography;
    private void OnSettingsChanged(SettingsChangeKind change)
    {
        if ((change & SettingsChangeKind.ObsidianExport) != 0) ConfigureDrive();
        if ((change & SettingsChangeKind.PeriodicReview) != 0) RestartPeriodicReview();
        if ((change & SettingsChangeKind.InternetMonitor) != 0) RestartInternetMonitor();
        if ((change & (SettingsChangeKind.ActivityWatch | SettingsChangeKind.ObsidianExport)) != 0)
            _activityWatchSyncService?.RestartTimer();
        if ((change & SettingsChangeKind.DesktopPetSize) != 0)
            _desktopPet?.SetDisplaySize(_settings.DesktopPetSizePercent);
        bool skipOverlayRefresh = (change & ~(SettingsChangeKind.ApplicationScale | SettingsChangeKind.BackgroundSelection
            | SettingsChangeKind.BackgroundStrength | SettingsChangeKind.Typography | SettingsChangeKind.ControllerStyle
            | SettingsChangeKind.DesktopPetSize)) == 0;
        if ((change & SettingsChangeKind.ControllerStyle) != 0) ApplyActiveTimerStyle();
        if((change & (SettingsChangeKind.OverlayScreen|SettingsChangeKind.OverlayPosition))!=0)
            InvalidateOverlayPlacement((change & SettingsChangeKind.OverlayPosition)!=0);
        if ((change & SettingsChangeKind.Startup) != 0 && PlatformServices.Startup.IsSupported)
        {
            PlatformServices.Startup.SetEnabled(_settings.StartWithWindows);
            bool enabled = PlatformServices.Startup.IsEnabled();
            if (_settings.StartWithWindows != enabled)
            {
                _settings.StartWithWindows = enabled;
                _settingsWindow?.ReloadFromSettings();
            }
        }
        if (!skipOverlayRefresh) _todoOverlayWindow?.ApplySettings();
        else if ((change & SettingsChangeKind.ApplicationScale) != 0) _todoOverlayWindow?.ApplyTaskMenuScale();
        if ((change & SettingsChangeKind.Theme) != 0)
        {
            ThemeResources.ApplyApplication(_settings.ThemeMode);
            ApplyControllerTheme();
        }
        if ((change & (SettingsChangeKind.Theme | SettingsChangeKind.TodoAppearance)) != 0)
            _desktopPet?.Tools.ApplyTheme(_settings);
        if ((change & (SettingsChangeKind.Theme | SettingsChangeKind.OverlayTheme |
            SettingsChangeKind.OverlayAppearance | SettingsChangeKind.OverlayGeometry)) != 0)
            _desktopPet?.Tools.ApplyStopwatchTheme(_settings);
        if((change & SettingsChangeKind.ApplicationScale)!=0)_pendingPageScale=true;
        if((change & (SettingsChangeKind.Typography|SettingsChangeKind.Theme))!=0)
        {
            _pendingTypography=_settingsInteractionActive;
            if(!_pendingTypography)DesktopTypography.Apply(_settings.Typography);
        }
        if(SettingsChangePolicy.RequiresBackgroundApply(change)||(change & SettingsChangeKind.ApplicationScale)!=0)
            DesktopPageAppearance.Apply(_settings,!_settingsInteractionActive);
        if(!_settingsInteractionActive)_pendingPageScale=false;
        if (change == SettingsChangeKind.DesktopPetSize && _settingsWindow?.IsDesktopPetSizeInteractionActive == true)
            _pendingDesktopPetSizeSave = true;
        else
            PersistSettings();
        if (skipOverlayRefresh) return;
        if ((change & SettingsChangeKind.OverlayGeometry) != 0) RefreshTimerRail();
        if (_herdOverlay != null)
        {
            ApplyOverlayStyle(_herdOverlay);
            _herdOverlay.SetClickThrough(_settings.ClickThrough);
            _herdOverlay.SetHideFromCapture(_settings.HideOverlayFromCapture);
        }
        foreach (var overlay in _overlays.Values)
        {
            ApplyOverlayStyle(overlay);
            overlay.SetClickThrough(_settings.ClickThrough);
            overlay.SetHideFromCapture(_settings.HideOverlayFromCapture);
        }
        _desktopPet?.SetCaptureAffinity(_settings.HideOverlayFromCapture);
        RefreshDisplayOverlayAppearance();
        UpdateOverlayStates();
        UpdateActiveTimerDisplay();
    }

    private void PersistSettings()
    {
        bool settingsSaved = _previewMode || SettingsStore.Save(_settings);
        if (settingsSaved)
            _pendingDesktopPetSizeSave = false;
        _settingsWindow?.ReportPersistenceResult(settingsSaved);
        if (!settingsSaved)
        {
            CrashLogger.LogRecoverable(
                new IOException("Unable to save application settings."),
                "ControllerWindow.OnSettingsChanged");
        }
    }

    private void CompleteSettingsInteraction()
    {
        _settingsInteractionActive=false;
        if (_pendingDesktopPetSizeSave) PersistSettings();
        if(_pendingTypography){_pendingTypography=false;DesktopTypography.Apply(_settings.Typography);}
        if(!_pendingPageScale)return;
        _pendingPageScale=false;
        DesktopPageAppearance.Apply(_settings,true);
    }

    private async void ShortcutsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_shortcutsWindow == null || !_shortcutsWindow.IsVisible)
        {
            _shortcutsWindow = new ShortcutsWindow(
                _settings.Shortcuts,
                _settings.CommandChainingTimeoutSeconds,
                _settings.CommandModeKeys,
                _settings.NoteCommandModeKeys);
            _shortcutsWindow.ApplyNavigatorLayout(_settings.ThemeMode);
            if (_petShortcutConflict)
                _shortcutsWindow.SetRegistrationStatus("Win+F4 is assigned to another shortcut. Free it to enable Luffy’s shortcuts.");
            else if (PlatformServices.HotKey is PortalHotKeyService portal)
                _shortcutsWindow.SetRegistrationStatus(portal.RegistrationStatus);
            else if (_windowsShortcutError != null)
                _shortcutsWindow.SetRegistrationStatus(_windowsShortcutError);
            ExitShortcutCommandMode();
            bool temporarilyUnregistered = PlatformServices.HotKey is SharpHookHotKeyService;
            if (temporarilyUnregistered) PlatformServices.HotKey.UnregisterAll();
            bool saved = false;
            try
            {
                await _shortcutsWindow.ShowDialog(this);
                if (_shortcutsWindow.DialogResult == true)
                {
                    _settings.Shortcuts[ShortcutAction.CommandLeader] = _shortcutsWindow.ResultLeader;
                    _settings.LeaderShortcut = _shortcutsWindow.ResultLeader;
                    _settings.NoteLeaderShortcut = _shortcutsWindow.ResultNoteLeader;
                    _settings.Shortcuts[ShortcutAction.NoteCommandLeader] = _shortcutsWindow.ResultNoteLeader;
                    _settings.Shortcuts[ShortcutAction.ShowActiveOverlay] = _shortcutsWindow.ResultShowActiveOverlay;
                    _settings.Shortcuts[ShortcutAction.OpenController] = _shortcutsWindow.ResultOpenController;
                    _settings.CommandChainingTimeoutSeconds = _shortcutsWindow.ResultChainingTimeoutSeconds;
                    _settings.CommandModeKeys = _shortcutsWindow.ResultCommandModeKeys;
                    _settings.NoteCommandModeKeys = _shortcutsWindow.ResultNoteCommandModeKeys;
                    saved = true;
                    SettingsStore.Save(_settings);
                }
            }
            finally
            {
                _shortcutsWindow = null;
                if (!_isExiting && (saved || temporarilyUnregistered)) InitializePlatformServices();
            }
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_isExiting)
            return;

        string action = CloseActionChoice.Normalize(_settings.CloseAction);
        if (action == CloseActionChoice.Ask)
        {
            e.Cancel = true;
            if (_closePromptShowing) return;
            _closePromptShowing = true;
            (CloseDialogResult choice, bool remember) result;
            try { result = await CloseActionDialogWindow.ShowAsync(this, _settings.ThemeMode, _settings); }
            finally { _closePromptShowing = false; }
            var (choice, remember) = result;
            if (_isExiting || choice == CloseDialogResult.Cancel)
                return;

            if (remember)
            {
                _settings.CloseAction = choice == CloseDialogResult.MinimizeToTray ? CloseActionChoice.Minimize : CloseActionChoice.Exit;
                if (!_previewMode) SettingsStore.Save(_settings);
            }

            if (choice == CloseDialogResult.MinimizeToTray)
            {
                Hide();
            }
            else
            {
                _isExiting = true;
                Close();
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                {
                    desktop.Shutdown();
                }
            }
        }
        else if (action == CloseActionChoice.Minimize)
        {
            e.Cancel = true;
            Hide();
        }
        else
        {
            _isExiting = true;
            _herdOverlay?.Close();
            _herdOverlay = null;
            foreach (var overlay in _overlays.Values.ToArray())
                overlay.Close();
            _overlays.Clear();
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _driveAuto?.Dispose();
        if (_lapSource != null) _lapSource.CollectionChanged -= MarkLapsChanged;
        _isExiting = true;
        if (_pendingDesktopPetSizeSave) PersistSettings();
        StopPeriodicReview();
        StopInternetMonitor();
        StopActivityWatchSync();
        _behaviorFocusQueue.Clear();
        _behaviorFocusPrompt?.Close();
        if(!_previewMode)Screens.Changed -= OverlayScreensChanged;
        InvalidateOverlayPlacement();
        _timerCommandDialog?.Close();
        _activeClocksShelf?.Close();
        if(!_previewMode)StopHabiticaSync();
        _todoOverlayWindow?.Close();
        _todoOverlayWindow = null;
        _desktopPet?.Close();
        _timer.Stop();
        _saveTimer.Stop();
        _idleTimer.Stop();
        _commandModeTimer?.Stop();
        _herdOverlay?.Close();
        _herdOverlay = null;
        foreach (var overlay in _overlays.Values.ToArray())
            overlay.Close();
        _overlays.Clear();
        if(_previewMode){base.OnClosed(e);return;}
        PlatformServices.HotKey.HotKeyPressed -= OnHotKeyPressed;
        PlatformServices.HotKey.CommandKeyPressed -= OnCommandKeyPressed;
        ExitShortcutCommandMode();
        if (PlatformServices.HotKey is PortalHotKeyService portal)
            portal.RegistrationStatusChanged -= OnShortcutRegistrationStatusChanged;
        PlatformServices.HotKey.Dispose();
        base.OnClosed(e);
    }
}
