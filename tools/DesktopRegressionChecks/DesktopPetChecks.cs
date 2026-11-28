using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StopwatchOverlay;
using StopwatchOverlay.Desktop.Controls;
using StopwatchOverlay.Desktop.Views;

internal static class DesktopPetChecks
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static void Run()
    {
        var vault = Directory.CreateTempSubdirectory("stopwatch-pet-check-");
        var settings = new AppSettings { ObsidianVaultFolder = vault.FullName, CloseAction = CloseActionChoice.Minimize };
        var controller = (ControllerWindow)typeof(ControllerWindow)
            .GetConstructor(Hidden, null, [typeof(AppSettings)], null)!.Invoke([settings]);
        try
        {
            controller.Show();
            SetField(controller, "_overlaysVisible", false);
            Call(controller, "SetDesktopPetVisible", true);
            var pet = Pet(controller);
            Require(pet.IsVisible && pet.Topmost && !pet.ShowInTaskbar && !pet.ShowActivated,
                "Luffy must show as an independent, non-activating overlay.");
            Require(Animation(pet) == "idle", "Luffy should start idle.");

            var area = pet.Screens.Primary!.WorkingArea;
            var drop = new PixelPoint(area.X + 210, area.Y + 180);
            SetField(pet, "_dragMoved", true);
            pet.Position = drop;
            ClockOverlayChecks.Pump(300);
            Call(controller, "SetDesktopPetVisible", false);
            Require(!pet.IsVisible, "Hide must close the old pet window.");
            Call(controller, "SetDesktopPetVisible", true);
            pet = Pet(controller);
            Require(pet.Position == drop, "Reopening Luffy did not restore the drag position.");

            drop = new PixelPoint(drop.X + 40, drop.Y + 25);
            SetField(pet, "_dragMoved", true);
            pet.Position = drop;
            ClockOverlayChecks.Pump(30);
            Call(pet, "OnScreensChanged", null, EventArgs.Empty);
            Require(pet.Position == drop && settings.DesktopPetPosition == new DesktopPetPosition(drop.X, drop.Y),
                "Changing the display layout discarded the most recent drop.");

            var pointer = new Avalonia.Input.Pointer(4901, PointerType.Mouse, true);
            TodoReorderChecks.Press(pet, pointer, pet);
            TodoReorderChecks.Release(pet, pointer, pet, new Point(48, 48));
            Require(Animation(pet) == "greet" && pet.Position == drop, "A left-click must wave in place.");
            for (int frame = 0; frame < 4; frame++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "idle", "Luffy must return to idle after waving.");

            var settingsPath = Path.Combine(vault.FullName, "settings.json");
            Require(SettingsStore.Save(settings, settingsPath), "Could not write isolated settings.");
            var reopened = SettingsStore.Load(settingsPath);
            Require(reopened.DesktopPetPosition == settings.DesktopPetPosition && reopened.DesktopPetVisible,
                "Pet visibility and position did not round-trip through settings.");

            var timers = (TimerSessionManager)GetField(controller, "_timerManager")!;
            var foreground = timers.Active!;
            var other = timers.Sessions[0];
            var menu = pet.ContextMenu!;
            pet.RaiseEvent(new ContextRequestedEventArgs());
            var transport = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Resume"));
            transport.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Close();
            Require(foreground.IsRunning && Animation(pet) == "working", "The pet menu must start the selected timer.");
            Call(controller, "ToggleSessionStartPause", other);
            pet.RaiseEvent(new ContextRequestedEventArgs());
            var stalePause = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Pause"));
            Call(controller, "ToggleSessionStartPause", foreground);
            stalePause.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Close();
            Require(!foreground.IsRunning && other.IsRunning && Animation(pet) == "working",
                "Pausing the selected timer should leave Luffy working while another timer runs.");
            timers.Activate(other);
            controller.Hide();
            Require(pet.IsVisible && pet.Position == drop, "Hiding the controller moved or hid Luffy.");
            Call(controller, "ToggleSessionStartPause", other);
            Require(Animation(pet) == "idle", "Luffy should rest after the last timer pauses.");

            var countdown = timers.Sessions[1];
            countdown.Mode = 2;
            countdown.CountdownInitialized = true;
            countdown.CountdownRemaining = TimeSpan.FromMilliseconds(1);
            countdown.LastCountdownUpdateUtc = DateTime.UtcNow.AddSeconds(-1);
            countdown.IsRunning = true;
            Call(controller, "OnTimerTick", null, EventArgs.Empty);
            Require(!countdown.IsRunning && Animation(pet) == "celebrate", "A finished countdown must trigger a celebration.");
            AdvanceCelebration(pet);
            Call(controller, "OnTimerTick", null, EventArgs.Empty);
            Require(Animation(pet) == "idle", "A finished countdown replayed its celebration.");

            Require(ObsidianNotesSync.AppendEntry(vault.FullName, NoteType.Todo, "Pet overlay task").Success,
                "Could not create an isolated Todo.");
            var todos = (TodoOverlayWindow)Call(controller, "EnsureTodoOverlay")!;
            todos.Show();
            todos.ToggleExpanded();
            ClockOverlayChecks.Pump(50);
            var task = todos.GetVisualDescendants().OfType<HoldToCompleteCheckBox>().Single();
            task.IsChecked = true;
            Require(Animation(pet) == "celebrate", "Completing a Todo from its overlay must trigger a celebration.");
            AdvanceCelebration(pet);

            Require(ObsidianNotesSync.AppendEntry(vault.FullName, NoteType.Todo, "Pet viewer task").Success,
                "Could not create the second isolated Todo.");
            var viewer = (NotesViewerWindow)Call(controller, "CreateNotesViewer")!;
            try
            {
                viewer.Show();
                ClockOverlayChecks.Pump(50);
                var checkbox = viewer.GetVisualDescendants().OfType<CheckBox>()
                    .Single(control => AutomationProperties.GetName(control) == "Complete Pet viewer task");
                checkbox.IsChecked = true;
                Require(Animation(pet) == "celebrate", "Completing a Todo from Notes Viewer must trigger a celebration.");
            }
            finally { viewer.Close(); }

            Call(controller, "SetDesktopPetVisible", false);
            var unavailable = new DesktopPetPosition(area.Right + 100_000, area.Bottom + 100_000);
            settings.DesktopPetPosition = unavailable;
            Call(controller, "SetDesktopPetVisible", true);
            pet = Pet(controller);
            Require(pet.Screens.All.Any(screen => screen.WorkingArea.Contains(pet.Position))
                && settings.DesktopPetPosition == unavailable,
                "An unavailable monitor must fall back to an on-screen position and keep the saved drop.");
        }
        finally
        {
            controller.Close();
            vault.Delete(recursive: true);
        }
    }

    private static Window Pet(ControllerWindow controller) => (Window)GetField(controller, "_desktopPet")!;
    private static string Animation(Window pet) => (string)GetField(pet, "_animationName")!;

    private static void AdvanceCelebration(Window pet)
    {
        for (int frame = 0; frame < 5; frame++) Call(pet, "AdvanceFrame");
        Require(Animation(pet) == "idle", "The celebration must finish after its five frames.");
    }

    private static object? Call(object target, string name, params object?[] args) =>
        (target.GetType().GetMethod(name, Hidden) ?? throw new InvalidOperationException($"Missing {name}.")).Invoke(target, args);

    private static object? GetField(object target, string name) => target.GetType().GetField(name, Hidden)!.GetValue(target);
    private static void SetField(object target, string name, object value) => target.GetType().GetField(name, Hidden)!.SetValue(target, value);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
