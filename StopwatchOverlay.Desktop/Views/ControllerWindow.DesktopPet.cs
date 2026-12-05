using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using StopwatchOverlay.Desktop.Platform;

namespace StopwatchOverlay.Desktop.Views;

public partial class ControllerWindow
{
    private static readonly TimeSpan CountdownHeadsUpThreshold = TimeSpan.FromSeconds(10);
    private DesktopPetWindow? _desktopPet;

    internal void ToggleDesktopPet() => SetDesktopPetVisible(_desktopPet == null);

    private void ToggleDesktopPetPanel(PetToolPanel panel)
    {
        if (_desktopPet == null) SetDesktopPetVisible(true);
        _desktopPet?.ToggleToolPanelFromShortcut(panel);
    }

    private void SetDesktopPetVisible(bool visible)
    {
        if (_isExiting || visible == (_desktopPet != null)) return;

        if (visible)
        {
            var pet = new DesktopPetWindow(_settings.DesktopPetPosition, _settings.DesktopPetSizePercent);
            pet.SetKeyboardLayout(_settings.DesktopPetUseWasd);
            pet.KeyboardControlStarting += () => { if (_isCommandModeActive) ExitShortcutCommandMode(); };
            var menu = new ContextMenu();
            menu.Opening += (_, _) => { pet.HideTools(); PopulateDesktopPetMenu(menu); };
            pet.ContextMenu = menu;
            ConnectPetTools(pet);
            pet.PositionDropped += position =>
            {
                _settings.DesktopPetPosition = position;
                SaveDesktopPetSettings();
            };
            pet.Closed += (_, _) => _desktopPet = null;
            _desktopPet = pet;
            UpdateDesktopPetTimerState();
            pet.SetActivityReviewOpen(_timerCommandDialog is PeriodicReviewWindow { IsVisible: true });
            pet.Show();
            pet.SetCaptureAffinity(_settings.HideOverlayFromCapture);
        }
        else
        {
            _desktopPet!.Close();
        }

        if (_settings.DesktopPetVisible == visible) return;
        _settings.DesktopPetVisible = visible;
        SaveDesktopPetSettings();
    }

    private void SaveDesktopPetSettings()
    {
        if (!_previewMode && !SettingsStore.Save(_settings))
            CrashLogger.LogRecoverable(new IOException("Unable to save desktop pet settings."), "ControllerWindow.DesktopPet");
    }

    private void ConnectPetTools(DesktopPetWindow pet)
    {
        var tools = pet.Tools;
        tools.ApplyTheme(_settings);
        tools.ApplyStopwatchTheme(_settings);
        pet.ToolsOpened += () => EnsureTodoOverlay().StartRefreshing();
        pet.RefreshTools += () =>
        {
            var timer = _timerManager.Active;
            tools.Clock.Text = DateTime.Now.ToString("t");
            var face = tools.PetClockFace;
            face.Text = timer != null ? FormatDisplayTime(timer) : "—";
            face.ProjectName = timer?.DisplayName ?? "No timer selected";
            face.IsRunning = timer?.IsRunning == true;
            face.ShowRec = timer != null && ShowTimerRec(timer);
            face.SetStopwatchPresentationState(new(timer != null, face.IsRunning, timer?.Mode == 1));
            tools.ClockModeName.IsVisible = timer?.Mode == 1;
            tools.ClockModeName.Text = face.ProjectName;
            tools.SetTransport(face.IsRunning ? "Pause" :
                timer != null && TimerRailItemViewModel.StateOf(timer) == "Paused" ? "Resume" : "Start");
            tools.Transport.IsEnabled = timer != null && StartStopButton.IsEnabled;
            tools.Lap.IsEnabled = timer != null && LapButton.IsEnabled;
            tools.SwitchTimer.IsEnabled = _timerManager.Count > 1;
            if (_todoOverlayWindow is { } overlay)
                tools.SetTodos(overlay.PendingTodos, string.IsNullOrWhiteSpace(_settings.ObsidianVaultFolder)
                    ? "Choose a notes folder in Settings." : "No open todos.");
        };
        tools.Transport.Click += (_, _) =>
        {
            if (_timerManager.Active is { } timer && StartStopButton.IsEnabled) ToggleSessionStartPause(timer);
        };
        tools.Lap.Click += (_, _) => { if (LapButton.IsEnabled) AddLap(); };
        tools.SwitchTimer.Click += (_, _) => { pet.HideTools(); OpenTimerPicker(); };
        tools.Compose.Click += (_, _) => { pet.HideTools(); OpenTodoEntry(); };
        tools.CompleteRequested += entry =>
        {
            var notice = EnsureTodoOverlay().SetTodoCompleted(entry, true);
            tools.TodoNotice.Text = notice;
            tools.TodoNotice.IsVisible = !string.IsNullOrEmpty(notice);
        };
        tools.Manage.Click += (_, _) =>
        {
            pet.HideTools();
            var viewer = CreateNotesViewer();
            viewer.SelectTodos();
            viewer.Show();
            ShortcutWindowPresentation.BringForward(viewer);
        };
    }

    private void SetPetOverlayVisibility(bool visible)
    {
        _overlaysVisible = visible;
        _overlayVisibilityOverrides.Clear();
        ToggleOverlayButton.Content = visible ? "Hide overlay" : "Show overlay";
        if (visible) EnsureTodoOverlay().Show();
        else
        {
            _todoOverlayWindow?.Hide();
            _activeClocksShelf?.Hide();
        }
        UpdateOverlayStates();
    }

    private void UpdateDesktopPetTimerState() =>
        _desktopPet?.SetWorking(_timerManager.Sessions.Any(static timer => timer.IsRunning));

    private void CelebrateDesktopPet() => _desktopPet?.Celebrate();

    private NotesViewerWindow CreateNotesViewer()
    {
        var viewer = new NotesViewerWindow(_settings);
        viewer.TodoCompleted += CelebrateDesktopPet;
        return viewer;
    }

    private void PopulateDesktopPetMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        var timer = _timerManager.Active;
        menu.Items.Add(new MenuItem { Header = timer?.DisplayName ?? "No timer selected", IsEnabled = false });
        if (timer is { Mode: not 1 })
        {
            bool wasRunning = timer.IsRunning;
            string label = wasRunning ? "Pause" : TimerRailItemViewModel.StateOf(timer) == "Paused" ? "Resume" : "Start";
            AddAction(label, () =>
            {
                if (_timerManager.Active == timer && timer.IsRunning == wasRunning)
                    ToggleSessionStartPause(timer);
            }, StartStopButton.IsEnabled);
        }
        AddAction("Switch timer", OpenTimerPicker, _timerManager.Count > 1);
        menu.Items.Add(new Separator());
        AddAction("Open Todos", OpenTodosFromDesktopPet);
        bool anyOverlay = _timerManager.Sessions.Any(IsTimerOverlayVisible) ||
            _todoOverlayWindow?.IsVisible == true || _activeClocksShelf?.IsVisible == true;
        AddAction(anyOverlay ? "Hide timer and todo overlays" : "Show timer and todo overlays",
            () => SetPetOverlayVisibility(!anyOverlay));
        if (_desktopPet is { IsKeyboardControlled: true } controlled)
            AddAction("Stop controlling Luffy (Esc)", controlled.StopKeyboardControl);
        else
        {
            AddAction("Control Luffy", () => { if (_desktopPet is { IsKeyboardControlled: false } pet) pet.ToggleKeyboardControl(); });
            if (DesktopPetWindow.UsesWayland && _desktopPet is { } waylandPet)
            {
                var floorOnly = new MenuItem
                {
                    Header = "Control Luffy (floor only)",
                    IsEnabled = !waylandPet.IsChoosingLedgeMonitor,
                };
                floorOnly.Click += (_, _) => waylandPet.ToggleKeyboardControlCore();
                menu.Items.Add(floorOnly);
            }
        }
        var movementKeys = new MenuItem { Header = "Movement keys" };
        foreach (bool useWasd in new[] { false, true })
        {
            var choice = new MenuItem
            {
                Header = useWasd ? "WASD" : "Arrow keys",
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = _settings.DesktopPetUseWasd == useWasd,
            };
            choice.Click += (_, _) =>
            {
                _settings.DesktopPetUseWasd = useWasd;
                _desktopPet?.SetKeyboardLayout(useWasd);
                SaveDesktopPetSettings();
            };
            movementKeys.Items.Add(choice);
        }
        menu.Items.Add(movementKeys);
        AddAction("Hide Luffy", () => SetDesktopPetVisible(false));

        void AddAction(string label, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    private void OpenTodosFromDesktopPet()
    {
        var overlay = EnsureTodoOverlay();
        if (!overlay.IsVisible) overlay.Show();
        if (!overlay.IsExpanded) overlay.ToggleExpanded();
        ShortcutWindowPresentation.BringForward(overlay);
    }
}
