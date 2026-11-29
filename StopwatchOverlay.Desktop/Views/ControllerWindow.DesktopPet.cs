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

    private void SetDesktopPetVisible(bool visible)
    {
        if (_isExiting || visible == (_desktopPet != null)) return;

        if (visible)
        {
            var pet = new DesktopPetWindow(_settings.DesktopPetPosition, _settings.DesktopPetSizePercent);
            var menu = new ContextMenu();
            menu.Opening += (_, _) => PopulateDesktopPetMenu(menu);
            pet.ContextMenu = menu;
            pet.PositionDropped += position =>
            {
                _settings.DesktopPetPosition = position;
                SaveDesktopPetSettings();
            };
            pet.Closed += (_, _) => _desktopPet = null;
            _desktopPet = pet;
            UpdateDesktopPetTimerState();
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
