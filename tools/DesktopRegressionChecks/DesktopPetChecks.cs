using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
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
            VerifyUprightSceneScale(pet);
            ClockOverlayChecks.Pump(60);
            Require(pet.IsVisible && pet.Topmost && !pet.ShowInTaskbar && !pet.ShowActivated,
                "Luffy must show as an independent, non-activating overlay.");
            Require(Animation(pet) == "idle", "Luffy should start idle.");
            VerifyQuickNoteReaction(controller, pet, settings);
            var selection = (TimerSessionManager)GetField(controller, "_timerManager")!;
            var originalIndex = selection.Sessions.ToList().IndexOf(selection.Active!);
            var grabPosition = pet.Position;
            Call(controller, "SelectNextTimer");
            Require(selection.Active != selection.Sessions[originalIndex] && Animation(pet) == "clock_grab", "Cycling timers must play the grab.");
            for (int i = 0; i < 6; i++) Call(pet, "AdvanceFrame");
            void Pick(int index)
            {
                Call(controller, "OpenTimerPicker");
                Call(GetField(controller, "_timerCommandDialog")!, "SelectClock", index);
                ClockOverlayChecks.Pump(50);
            }
            Pick(selection.Sessions.ToList().IndexOf(selection.Active!));
            Require(Animation(pet) == "idle", "Picking the current timer must not replay the grab.");
            Pick(originalIndex);
            Require(selection.Active == selection.Sessions[originalIndex] && Animation(pet) == "clock_grab", "Choosing a different clock must play the grab.");
            for (int i = 0; i < 6; i++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "idle" && pet.Position == grabPosition, "The grab must finish in place.");
            Call(controller, "AttachPeriodicReviewService", new StopwatchOverlay.PeriodicReview.PeriodicReviewService(() => settings));
            Call(controller, "ShowPeriodicReviewPrompt", DateTime.UtcNow.AddMinutes(-30), DateTime.UtcNow);
            var snoozePrompt = (Window)GetField(controller, "_periodicReviewPrompt")!;
            var napPosition = pet.Position;
            snoozePrompt.Close();
            Require(Animation(pet) == "fake_nap", "Closing the review reminder must start the fake nap.");
            for (int i = 0; i < 5; i++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "idle" && pet.Position == napPosition, "The fake nap must finish in place.");

            var area = (pet.Screens.Primary ?? pet.Screens.All.First()).WorkingArea;
            var drop = new PixelPoint(area.X + 210, area.Y + 180);
            SetField(pet, "_dragMoved", true);
            pet.Position = drop;
            ClockOverlayChecks.Pump(300);
            Call(controller, "SetDesktopPetVisible", false);
            Require(!pet.IsVisible, "Hide must close the old pet window.");
            Call(controller, "SetDesktopPetVisible", true);
            pet = Pet(controller);
            ClockOverlayChecks.Pump(60);
            Require(pet.Position == drop, "Reopening Luffy did not restore the drag position.");

            drop = new PixelPoint(drop.X + 40, drop.Y + 25);
            SetField(pet, "_dragMoved", true);
            pet.Position = drop;
            ClockOverlayChecks.Pump(30);
            Call(pet, "OnScreensChanged", null, EventArgs.Empty);
            Require(pet.Position == drop && settings.DesktopPetPosition == new DesktopPetPosition(drop.X, drop.Y),
                "Changing the display layout discarded the most recent drop.");

            if (OperatingSystem.IsWindows())
                drop = VerifyNativeDrag(pet, settings);
            else if (OperatingSystem.IsLinux())
                drop = VerifyLinuxDrag(pet, settings);

            VerifyGlances(pet);
            VerifyCursorPunch(pet);
            VerifyManualPunch(pet);
            var pointer = new Avalonia.Input.Pointer(4901, PointerType.Mouse, true);
            TodoReorderChecks.Press(pet, pointer, pet);
            Call(pet, "UpdateGlance", CursorDirection(pet, 0));
            Require(LookIndex(pet) == -1, "A pressed or dragged pet must leave its look pose.");
            TodoReorderChecks.Release(pet, pointer, pet, new Point(48, 48));
            Call(pet, "UpdateGlance", CursorDirection(pet, 0));
            Require(Animation(pet) == "greet" && LookIndex(pet) == -1 && pet.Position == drop,
                "A left-click must wave in place, with priority over a glance.");
            for (int frame = 0; frame < 4; frame++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "idle", "Luffy must return to idle after waving.");

            TodoReorderChecks.Press(pet, pointer, pet);
            TodoReorderChecks.Release(pet, pointer, pet, new Point(48, 48));
            Require(Animation(pet) == "laugh" && pet.Position == drop,
                "The second greeting must play Luffy's laugh in place.");
            for (int frame = 0; frame < 7; frame++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "idle", "Luffy must settle back to idle after laughing.");
            if (OperatingSystem.IsWindows()) VerifyIdleSleep(pet);

            var settingsPath = Path.Combine(vault.FullName, "settings.json");
            Require(SettingsStore.Save(settings, settingsPath), "Could not write isolated settings.");
            var reopened = SettingsStore.Load(settingsPath);
            Require(reopened.DesktopPetPosition == settings.DesktopPetPosition && reopened.DesktopPetVisible,
                "Pet visibility and position did not round-trip through settings.");

            Call(pet, "OnLastTimerPaused");
            Require(Animation(pet) == "take_a_breather", "The pause pose must be playing before opening the review.");
            VerifyActivityReviewReaction(controller, pet, drop, "idle");
            var timers = (TimerSessionManager)GetField(controller, "_timerManager")!;
            var foreground = timers.Active!;
            var other = timers.Sessions[0];
            foreground.ResetElapsed();
            var menu = pet.ContextMenu!;
            pet.RaiseEvent(new ContextRequestedEventArgs());
            var transport = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Start"));
            transport.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Close();
            Call(pet, "UpdateGlance", CursorDirection(pet, 0));
            Require(foreground.IsRunning && Animation(pet) == "ready_to_work" && LookIndex(pet) == -1,
                "Starting the first timer must trigger Luffy's hat pull.");
            for (int frame = 0; frame < 3; frame++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "working" && pet.Position == drop, "The hat pull must settle into work in place.");
            var regular = new[] { "beetle", "stolen_bite", "pirate_flag", "island_song", "fishing", "ninja" };
            var workingTime = (Stopwatch)GetField(pet, "_workingTime")!;
            int FrameCount()
            {
                var clip = pet.GetType().GetProperty("CurrentClip", Hidden)!.GetValue(pet)!;
                return ((Array)clip.GetType().GetProperty("Frames")!.GetValue(clip)!).Length;
            }
            void FinishLookout()
            {
                int lastFrame = FrameCount() - 1;
                for (int i = (int)GetField(pet, "_frameIndex")!; i < lastFrame; i++)
                    Call(pet, "AdvanceFrame");
                Require(Animation(pet) == "working" && (int)GetField(pet, "_frameIndex")! == lastFrame,
                    "The lookout must finish its own gesture even when the next activity is due.");
            }
            Require((long)GetField(pet, "_nextDiversion")! is >= 18000 and <= 24000,
                "Luffy should give the timer time to settle before the first activity.");
            FinishLookout();
            Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "working" && (int)GetField(pet, "_frameIndex")! == FrameCount() - 1,
                "The quiet lookout must hold its final pose until the next activity.");
            var recent = new Queue<string>();
            for (int round = 0; round < 2; round++)
            {
                var seen = new HashSet<string>();
                foreach (var _ in regular)
                {
                    if (round == 0 && seen.Count == 0)
                    {
                        SetField(pet, "_nextDiversion", workingTime.ElapsedMilliseconds + 250);
                        Call(pet, "AdvanceFrame");
                        var wait = Stopwatch.StartNew();
                        while (Animation(pet) == "working" && wait.ElapsedMilliseconds < 3000)
                            ClockOverlayChecks.Pump(80);
                    }
                    else
                    {
                        SetField(pet, "_nextDiversion", 0L);
                        FinishLookout();
                        Call(pet, "AdvanceFrame");
                    }
                    var clip = Animation(pet);
                    Require(regular.Contains(clip) && seen.Add(clip) && !recent.Contains(clip),
                        "Each lookout round must vary its clips and respect recent choices.");
                    recent.Enqueue(clip);
                    if (recent.Count > 3) recent.Dequeue();
                    SetField(pet, "_nextDiversion", 0L);
                    int frames = FrameCount();
                    for (int frame = 0; frame < frames - 1; frame++) Call(pet, "AdvanceFrame");
                    Require(Animation(pet) == clip && FrameCount() == frames && (int)GetField(pet, "_frameIndex")! == frames - 1,
                        "The complete motion must reach its final frame even if the scheduler is overdue.");
                    long finished = workingTime.ElapsedMilliseconds;
                    Call(pet, "AdvanceFrame");
                    Require(Animation(pet) == "working", "Each diversion should settle back onto lookout.");
                    long next = (long)GetField(pet, "_nextDiversion")!;
                    Require(next >= finished + 30000 && next <= workingTime.ElapsedMilliseconds + 45000,
                        "The full quiet interval must begin when Luffy actually finishes.");
                    Require((int)GetField(pet, "_restPoseIndex")! == seen.Count % 2,
                        "Standing watch and sitting on the Merry must alternate between diversions.");
                }
            }
            SetField(pet, "_nextRare", 0L);
            SetField(pet, "_nextDiversion", 0L);
            FinishLookout();
            Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "chopsticks", "A long-running timer should include a rare diversion.");
            VerifyActivityReviewReaction(controller, pet, drop, "working");
            Require(foreground.IsRunning, "Opening Activity Review must leave the timer running.");
            int previousLaps = foreground.LapTimes.Count;
            Call(controller, "AddLap");
            Require(foreground.LapTimes.Count == previousLaps + 1 && Animation(pet) == "lap_salute",
                "Recording a lap must trigger Luffy's hat salute.");
            Call(controller, "AddLap");
            Require(foreground.LapTimes.Count == previousLaps + 2, "A second lap during the salute must still count.");
            for (int frame = 0; frame < 4; frame++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "working" && foreground.IsRunning && pet.Position == drop,
                "Luffy must resume working in place after a lap.");
            Call(controller, "ToggleSessionStartPause", other);
            pet.RaiseEvent(new ContextRequestedEventArgs());
            Require(Animation(pet) == "working", "Starting a second timer must preserve the working loop.");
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
            Require(Animation(pet) == "take_a_breather" && pet.Position == drop,
                "Pausing the last running timer should let Luffy sit back in place.");
            Call(controller, "ToggleSessionStartPause", other);
            Require(Animation(pet) == "resume_hop" && other.IsRunning, "Resume must play the Gear 5 hop immediately.");
            for (int frame = 0; frame < 5; frame++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "working" && pet.Position == drop, "The hop must finish in place and return to work.");
            Call(controller, "ToggleSessionStartPause", other);
            for (int frame = 0; frame < 6; frame++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "idle", "Luffy should return to idle after his break.");

            Call(controller, "ToggleSessionStartPause", other);
            Call(controller, "ResetSession", foreground);
            Require(Animation(pet) == "pocket_reset" && foreground.LapTimes.Count == 0 && other.IsRunning,
                "Reset must clear the selected timer immediately and play the pocket watch reaction while another timer runs.");
            int resetFrames = FrameCount();
            for (int frame = 0; frame < resetFrames; frame++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "working" && pet.Position == drop, "Reset should return to lookout in place.");
            Call(controller, "ResetSession", other);
            Require(!other.IsRunning && Animation(pet) == "pocket_reset", "Reset must stop the last timer immediately.");
            for (int frame = 0; frame < resetFrames; frame++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "idle" && pet.Position == drop, "Reset should settle to idle after the last timer stops.");

            var countdown = timers.Sessions[1];
            countdown.Mode = 2;
            countdown.CountdownInitialized = true;
            countdown.CountdownRemaining = TimeSpan.FromSeconds(11);
            countdown.LastCountdownUpdateUtc = DateTime.UtcNow;
            countdown.IsRunning = true;
            Call(controller, "OnTimerTick", null, EventArgs.Empty);
            Require(Animation(pet) == "working", "A countdown above ten seconds must keep its working loop.");

            countdown.CountdownRemaining = TimeSpan.FromSeconds(10);
            countdown.LastCountdownUpdateUtc = DateTime.UtcNow.AddSeconds(-1);
            Call(controller, "OnTimerTick", null, EventArgs.Empty);
            Require(countdown.IsRunning && Animation(pet) == "heads_up" && pet.Position == drop,
                "Crossing ten seconds must play Luffy's heads-up in place.");
            for (int frame = 0; frame < 5; frame++) Call(pet, "AdvanceFrame");
            Call(controller, "OnTimerTick", null, EventArgs.Empty);
            Require(Animation(pet) == "working",
                "Luffy must return to working without replaying the heads-up on each tick.");

            countdown.CountdownRemaining = TimeSpan.FromSeconds(11);
            countdown.LastCountdownUpdateUtc = DateTime.UtcNow.AddSeconds(-2);
            Call(controller, "OnTimerTick", null, EventArgs.Empty);
            Require(Animation(pet) == "heads_up", "Extending the countdown must allow another threshold crossing.");

            countdown.CountdownRemaining = TimeSpan.FromMilliseconds(1);
            countdown.LastCountdownUpdateUtc = DateTime.UtcNow.AddSeconds(-1);
            Call(controller, "OnTimerTick", null, EventArgs.Empty);
            Call(pet, "UpdateGlance", CursorDirection(pet, 0));
            Require(!countdown.IsRunning && Animation(pet) == "celebrate" && LookIndex(pet) == -1,
                "A countdown celebration must take priority over a heads-up or glance.");
            var nextGreeting = GetField(pet, "_nextGreeting");
            TodoReorderChecks.Press(pet, pointer, pet);
            TodoReorderChecks.Release(pet, pointer, pet, new Point(48, 48));
            Require(Animation(pet) == "celebrate" && Equals(nextGreeting, GetField(pet, "_nextGreeting")),
                "Clicking during a celebration must preserve both the celebration and the next greeting.");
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

            VerifySizeSettings(controller, pet, settings, settingsPath);

            Call(controller, "SetDesktopPetVisible", false);
            var unavailable = new DesktopPetPosition(area.Right + 100_000, area.Bottom + 100_000);
            settings.DesktopPetPosition = unavailable;
            Call(controller, "SetDesktopPetVisible", true);
            pet = Pet(controller);
            Require(pet.Screens.All.Any(screen => screen.WorkingArea.Contains(pet.Position))
                && settings.DesktopPetPosition == unavailable,
                "An unavailable monitor must fall back to an on-screen position and keep the saved drop.");
            VerifyHoverTools(controller, pet, todos, settings);

            var closePosition = pet.Position;
            int timerCount = timers.Count;
            Call(controller, "CreateNewTimer");
            ((TimerNameWindow)GetField(controller, "_timerCommandDialog")!).Close();
            ClockOverlayChecks.Pump(50);
            Require(timers.Count == timerCount && Animation(pet) == "idle", "Canceling New Timer must skip the Log Pose.");
            Call(controller, "CreateNewTimer");
            var chooser = (TimerNameWindow)GetField(controller, "_timerCommandDialog")!;
            chooser.FindControl<Button>("SaveButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClockOverlayChecks.Pump(50);
            Require(timers.Count == timerCount + 1 && Animation(pet) == "log_pose",
                "Creating a timer must play the Log Pose reaction.");
            var closingTimer = timers.Active!;
            int compassFrames = FrameCount();
            for (int i = (int)GetField(pet, "_frameIndex")!; i < compassFrames; i++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "idle" && pet.Position == closePosition, "The Log Pose must finish once in place.");
            Call(controller, "ToggleCombinedOverlay");
            Require(closingTimer.IsSeparated && Animation(pet) == "vivre_tear", "Separating an overlay must tear the Vivre Card.");
            Call(pet, "AdvanceFrame");
            Call(controller, "SeparateActiveSession");
            Require((int)GetField(pet, "_frameIndex")! == 1, "An already separated timer must not restart the tear.");
            Call(controller, "ToggleCombinedOverlay");
            Require(!closingTimer.IsSeparated && Animation(pet) == "vivre_return", "Merging during the tear must recall the scrap.");
            int returnFrames = FrameCount();
            for (int i = 0; i < returnFrames; i++) Call(pet, "AdvanceFrame");
            Call(controller, "MergeActiveSession");
            Require(Animation(pet) == "idle" && pet.Position == closePosition, "The scrap must return once, in place.");
            Call(controller, "CloseSession", closingTimer);
            var cancelClose = (ConfirmationDialogWindow)GetField(controller, "_timerCommandDialog")!;
            Require(cancelClose.IsVisible && Animation(pet) == "idle", "Opening Close Timer must leave Luffy idle.");
            cancelClose.FindControl<Button>("CancelButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClockOverlayChecks.Pump(50);
            Require(timers.Sessions.Contains(closingTimer) && Animation(pet) == "idle",
                "Canceling Close Timer must keep the timer and skip the send-off.");

            foreach (bool otherRunning in new[] { false, true })
            {
                if (otherRunning)
                {
                    Call(controller, "ToggleSessionStartPause", other);
                    int startFrames = FrameCount();
                    for (int i = 0; i < startFrames; i++) Call(pet, "AdvanceFrame");
                    Call(pet, "PlayEventReaction", "timer.lap");
                    Require(Animation(pet) == "lap_salute", "The salute must be playing before confirming Close Timer.");
                    closingTimer = timers.Create();
                }

                Call(controller, "CloseSession", closingTimer);
                var close = (ConfirmationDialogWindow)GetField(controller, "_timerCommandDialog")!;
                close.FindControl<Button>("ConfirmButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ClockOverlayChecks.Pump(50);
                Require(!timers.Sessions.Contains(closingTimer) && timers.Active != closingTimer && other.IsRunning == otherRunning,
                    "Confirming Close Timer must remove the selected timer and preserve the other timer's running state.");
                Require(Animation(pet) == "paper_boat" && pet.Position == closePosition,
                    "Confirming Close Timer must start the paper-boat send-off in place.");
                int sendOffFrames = FrameCount();
                for (int i = (int)GetField(pet, "_frameIndex")!; i < sendOffFrames; i++)
                {
                    Require(Animation(pet) == "paper_boat", "The send-off must play through its last frame.");
                    Call(pet, "AdvanceFrame");
                }
                Require(Animation(pet) == (otherRunning ? "working" : "idle") && pet.Position == closePosition,
                    "The send-off must play once and return to the expected loop in place.");
            }
        }
        finally
        {
            controller.Close();
            vault.Delete(recursive: true);
        }
    }

    private static Window Pet(ControllerWindow controller) => (Window)GetField(controller, "_desktopPet")!;
    private static string Animation(Window pet) => (string)GetField(pet, "_animationName")!;
    private static int LookIndex(Window pet) => (int)GetField(pet, "_lookIndex")!;

    private static void VerifyHoverTools(ControllerWindow controller, Window pet, TodoOverlayWindow overlay,
        AppSettings settings)
    {
        pet.RaiseEvent(new ContextRequestedEventArgs());
        var menu = pet.ContextMenu!;
        menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Hide timer and todo overlays"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        Require(!overlay.IsVisible, "Luffy must hide the todo overlay for this session.");

        var area = (pet.Screens.Primary ?? pet.Screens.All.First()).WorkingArea;
        Call(pet, "SetDisplaySize", 200);
        pet.Position = new PixelPoint(area.X + 210, area.Y + 180);
        ClockOverlayChecks.Pump(60);
        var origin = pet.Position;
        var surface = (Control)pet.Content!;
        var popup = (Popup)GetField(pet, "_toolsPopup")!;
        var panel = popup.Child!;
        void Hover() => RunningClocksChecks.Pointer(pet, surface, RawPointerEventType.Move);
        void Click(string name)
        {
            var button = panel.FindControl<Control>(name)!;
            var root = TopLevel.GetTopLevel(panel)!;
            RunningClocksChecks.Pointer(root, button, RawPointerEventType.Move);
            RunningClocksChecks.Pointer(root, button, RawPointerEventType.LeftButtonDown, RawInputModifiers.LeftMouseButton);
            RunningClocksChecks.Pointer(root, button, RawPointerEventType.LeftButtonUp);
            ClockOverlayChecks.Pump(50);
        }

        Hover();
        ClockOverlayChecks.Pump(400);
        Require(popup.IsOpen && panel.PointToScreen(default).Y >= pet.PointToScreen(new Point(0, surface.Bounds.Height)).Y - 1,
            "Hovering Luffy must reveal his strip below his feet.");
        Require(Animation(pet) == "idle", "Opening the toolbar below Luffy must preserve his idle animation.");
        var root = TopLevel.GetTopLevel(panel)!;
        RunningClocksChecks.Pointer(pet, surface, RawPointerEventType.LeaveWindow);
        RunningClocksChecks.Pointer(root, panel.FindControl<Button>("Time")!, RawPointerEventType.Move);
        ClockOverlayChecks.Pump(550);
        Require(popup.IsOpen, "The strip disappeared while crossing from the pet onto a button.");
        Click("Time");
        var timers = (TimerSessionManager)GetField(controller, "_timerManager")!;
        var timer = timers.Active!;
        Require(panel.FindControl<StackPanel>("TimerPane")!.IsVisible &&
            !string.IsNullOrEmpty(panel.FindControl<TextBlock>("Clock")!.Text), "Clock button must reveal the local time.");
        var face = panel.FindControl<ThemedClockFace>("PetClockFace")!;
        var actions = panel.FindControl<Border>("TimerActions")!;
        string originalOverlay = settings.OverlayTheme;
        string originalAppTheme = settings.ThemeMode;
        settings.ThemeMode = AppThemeCatalog.Nika;
        // The popup resizes with the clock artwork. Keep the pointer over its stationary owner.
        Hover();
        Call(controller, "OnSettingsChanged", SettingsChangeKind.Theme);
        foreach (string theme in OverlayThemeCatalog.All.Append(OverlayThemeCatalog.Pirate).Append(OverlayThemeCatalog.Nika))
        {
            settings.OverlayTheme = theme;
            Call(controller, "OnSettingsChanged", SettingsChangeKind.OverlayTheme);
            ClockOverlayChecks.Pump(60);
            string expected = OverlayThemeCatalog.Resolve(theme, settings.ApplicationTheme);
            var labels = actions.GetVisualDescendants().OfType<NikaActionIcon>().Select(icon => icon.Label).ToArray();
            if (expected is OverlayThemeCatalog.Nika or OverlayThemeCatalog.Pirate &&
                Environment.GetEnvironmentVariable("STOPWATCH_PET_TOOLS_PREVIEW") is { Length: > 0 } preview)
                CaptureHoverStrip(surface, panel, Path.ChangeExtension(preview, face.IsNavigator ? "navigator.png" : "nika.png"));
            Require(face.EffectiveOverlayTheme == expected && face.ProjectName == timer.DisplayName &&
                face.HasStopwatchAppearance == (expected == OverlayThemeCatalog.Nika) &&
                labels.SequenceEqual(new[] { "Add lap", panel.FindControl<NikaActionIcon>("TransportGlyph")!.Label, "Next" }) &&
                AutomationProperties.GetName(panel.FindControl<Button>("SwitchTimer")!) == "Switch timer",
                $"Luffy's {expected} stopwatch: theme {face.EffectiveOverlayTheme}, name {face.ProjectName}, Nika {face.HasStopwatchAppearance}, icons [{string.Join(", ", labels)}], popup open {popup.IsOpen}.");
        }
        var savedLook = settings.StopwatchAppearance.Copy();
        settings.StopwatchAppearance.HoverControls = "pixel-controls";
        Call(controller, "OnSettingsChanged", SettingsChangeKind.OverlayAppearance);
        ClockOverlayChecks.Pump(60);
        Require(panel.FindControl<NikaActionIcon>("LapGlyph")!.Pixel && face.HasStopwatchAppearance,
            "Editing the stopwatch's control style must update Luffy's open panel.");
        Click("Transport");
        ClockOverlayChecks.Pump(270);
        Require(timer.IsRunning && face.IsRunning && AutomationProperties.GetName(panel.FindControl<Button>("Transport")!) == "Pause timer",
            "The strip must resume the selected timer and show its running state.");
        int laps = timer.LapTimes.Count;
        Click("Lap");
        Click("Transport");
        Require(timer.LapTimes.Count == laps + 1 && !timer.IsRunning && pet.Position == origin,
            "Lap and pause must operate the timer without moving Luffy.");
        Call(controller, "ToggleClockMode");
        ClockOverlayChecks.Pump(270);
        Require(panel.FindControl<TextBlock>("ClockModeName") is { IsVisible: true } clockName &&
            clockName.Text == timer.DisplayName && !panel.FindControl<Button>("Transport")!.IsEnabled &&
            !panel.FindControl<Button>("Lap")!.IsEnabled,
            "Clock mode must keep the selected timer identifiable and disable stopwatch commands.");
        Call(controller, "ToggleClockMode");
        Click("SwitchTimer");
        Require(!popup.IsOpen && GetField(controller, "_timerCommandDialog") is Window { IsVisible: true },
            "Switch timer must open the existing clock picker.");
        Call(GetField(controller, "_timerCommandDialog")!, "SelectClock", timers.Sessions.ToList().IndexOf(timer));
        settings.ThemeMode = originalAppTheme;
        settings.OverlayTheme = originalOverlay;
        settings.StopwatchAppearance = savedLook;
        Call(controller, "OnSettingsChanged", SettingsChangeKind.Theme | SettingsChangeKind.OverlayTheme);
        Hover();
        ClockOverlayChecks.Pump(400);

        NoteEntryWindow? editor = null;
        NotesViewerWindow? viewer = null;
        using var watch = Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            if (window is NoteEntryWindow entry) editor = entry;
            if (window is NotesViewerWindow notes) viewer = notes;
        });
        Click("Todos");
        Click("TodayTab");
        Click("AddTodayTodo");
        Require(!popup.IsOpen && editor?.IsVisible == true, "Add task from Today must open the todo editor.");
        var todoEditor = editor!;
        todoEditor.FindControl<TextBox>("NoteInputBox")!.Text = "From Luffy's hover panel";
        todoEditor.FindControl<Button>("SaveButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(Animation(pet) == "eager_step" && pet.Position == origin,
            "Saving a new todo must play the eager step at Luffy's current desktop position.");
        ClockOverlayChecks.Pump(150);
        Require(!todoEditor.IsVisible && !overlay.IsVisible, "Saving from Luffy must leave the desktop todo overlay hidden.");

        var savedTask = ObsidianNotesSync.LoadAllNotes(settings.ObsidianVaultFolder, settings.NotesSubfolder)
            .Single(entry => entry.Text == "From Luffy's hover panel");
        var today = DateOnly.FromDateTime(DateTime.Now);
        Require(TodoOrganizationStore.Load(settings.ObsidianVaultFolder, settings.NotesSubfolder).IsOnToday(savedTask, today),
            "A task saved directly to Today must appear in both Today and the main list.");
        var mainRows = overlay.FindControl<StackPanel>("TodoRows")!;
        Grid? FindMainTask() => mainRows.Children.OfType<Grid>().SingleOrDefault(card => Equals(card.Tag, savedTask));
        overlay.FindControl<RadioButton>("TodayTab")!.IsChecked = true;
        var todayCard = FindMainTask();
        Require(todayCard != null, "A task created in Luffy's Today must appear in the main Today tab.");
        todayCard!.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Remove from Today"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(FindMainTask() == null, "Removing a task from Today must hide it from Today.");
        overlay.FindControl<RadioButton>("TodayTab")!.IsChecked = false;
        overlay.FindControl<RadioButton>("AllTab")!.IsChecked = true;
        var allCard = FindMainTask();
        Require(allCard != null, "Removing a task from Today must leave it in All.");
        allCard!.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Add to Today"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(TodoOrganizationStore.Load(settings.ObsidianVaultFolder, settings.NotesSubfolder).IsOnToday(savedTask, today),
            "The main task menu did not add the shared task back to Today.");
        Require(TodoOrganizationStore.SaveTodo(settings.ObsidianVaultFolder, savedTask, savedTask.Text, 2,
            DateTime.Now.AddDays(1), settings.NotesSubfolder).Success, "Could not set the fixture task's priority and deadline.");
        overlay.ReloadTodos();
        Hover();
        ClockOverlayChecks.Pump(400);
        Require(popup.IsOpen && panel.FindControl<Border>("Badge")!.IsVisible &&
            panel.FindControl<TextBlock>("Count")!.Text == "1", "The badge must count pending todos after a save.");
        Click("Todos");
        Click("AllTab");
        Require(panel.FindControl<RadioButton>("TodayTab")!.IsChecked == false,
            "The All tab must deselect Today while Luffy's popup is open.");
        Click("Todos");
        var toolbar = panel.FindControl<TodoFrame>("ToolRow")!;
        string originalTheme = settings.ThemeMode, originalProfile = settings.TodoAppearance.Profile;
        var appearances = AppThemeCatalog.All.Select(theme => (theme, "classic"))
            .Append((AppThemeCatalog.Nika, "pixel")).Append((originalTheme, originalProfile));
        foreach (var (theme, profile) in appearances)
        {
            var change = settings.ThemeMode == theme && settings.TodoAppearance.Profile != profile
                ? SettingsChangeKind.TodoAppearance : SettingsChangeKind.Theme;
            settings.ThemeMode = theme;
            settings.TodoAppearance.Profile = profile;
            Call(controller, "OnSettingsChanged", change);
            ClockOverlayChecks.Pump(50);
            bool nika = theme == AppThemeCatalog.Nika;
            bool pixel = nika ? settings.TodoAppearance.Current.Toolbar == "pixel-controls" :
                theme is AppThemeCatalog.PixelDeckDay or AppThemeCatalog.PixelDeckNight;
            var buttons = toolbar.GetVisualDescendants().OfType<Button>().ToArray();
            Require(buttons.Length == 3, "The hover strip must contain all three tools.");
            foreach (var button in buttons)
            {
                var glyph = button.GetVisualDescendants().OfType<NikaActionIcon>().Single();
                var ink = toolbar.FindResource("OverlayActionForegroundBrush");
                Require(button.Bounds.Size == new Size(46, 36) && glyph.Pixel == pixel && Equals(glyph.Ink, ink),
                    $"{button.Name} in {theme}/{profile}: size {button.Bounds.Size}, pixel {glyph.Pixel}/{pixel}, ink {glyph.Ink}/{ink}, foreground {button.Foreground}, toolbar open {popup.IsOpen}.");
            }
            var counter = panel.FindControl<Border>("Badge")!;
            Require(toolbar.Pixel == pixel && toolbar.Background != null &&
                Equals(toolbar.Background, nika ? TodoVisuals.Navy : toolbar.FindResource("OverlayToolbarSurfaceBrush")) &&
                counter.IsVisible && Equals(counter.Background, nika ? TodoVisuals.Gold : toolbar.FindResource("PrimaryActionBrush")),
                $"The toolbar frame and visible todo badge must follow {theme}/{profile}.");
            if (nika && Environment.GetEnvironmentVariable("STOPWATCH_PET_TOOLS_PREVIEW") is { Length: > 0 } preview)
                CaptureHoverStrip(surface, panel, Path.ChangeExtension(preview, profile + ".png"));
            Click("Todos");
            var todoPane = panel.FindControl<TodoFrame>("TodoPane")!;
            var task = todoPane.GetVisualDescendants().OfType<HoldToCompleteCheckBox>().Single();
            var meter = todoPane.GetVisualDescendants().OfType<TodoHoldMeter>().Single();
            var footer = panel.FindControl<Button>("Manage")!.GetVisualDescendants().OfType<TodoFrame>().SingleOrDefault();
            var paper = nika ? TodoVisuals.Paper(settings.TodoAppearance.Current) : todoPane.FindResource("DialogSurfaceBrush");
            Require(todoPane.IsVisible && todoPane.Background is ISolidColorBrush actualPaper &&
                paper is ISolidColorBrush expectedPaper && actualPaper.Color == expectedPaper.Color &&
                panel.FindControl<TodoArtwork>("TodoEmblem")!.IsVisible == nika &&
                ((Grid)task.Parent!).Children.OfType<TodoFrame>().Any() == nika &&
                (nika ? footer?.Pixel == pixel : footer == null) &&
                AutomationProperties.GetHelpText(task)!.Contains("Priority 2") && !meter.IsVisible &&
                todoPane.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Name == "TodoDueLabel"),
                $"The compact Todo list must use the active paper, task style and saved priority in {theme}/{profile}.");
            if (nika && Environment.GetEnvironmentVariable("STOPWATCH_PET_TOOLS_PREVIEW") is { Length: > 0 } todoPreview)
                CaptureHoverStrip(surface, panel, Path.ChangeExtension(todoPreview, $"todos.{profile}.png"));
            Click("Todos");
        }
        if (Environment.GetEnvironmentVariable("STOPWATCH_PET_TOOLS_PREVIEW") is { Length: > 0 } path)
        {
            ClockOverlayChecks.Pump(700);
            CaptureHoverStrip(surface, panel, path);
        }
        var todosButton = panel.FindControl<Button>("Todos")!;
        var presenter = todosButton.GetVisualDescendants().OfType<ContentPresenter>().First();
        root = TopLevel.GetTopLevel(panel)!;
        RunningClocksChecks.Pointer(root, todosButton, RawPointerEventType.Move);
        ClockOverlayChecks.Pump(150);
        Require(Equals(presenter.Background, toolbar.FindResource("OverlayHoverBrush")),
            $"Hovering Todos must use the toolbar hover color (got {presenter.Background}).");
        RunningClocksChecks.Pointer(root, todosButton, RawPointerEventType.LeftButtonDown, RawInputModifiers.LeftMouseButton);
        ClockOverlayChecks.Pump(150);
        Require(Equals(presenter.Background, toolbar.FindResource("OverlayPressedBrush")),
            $"Pressing Todos must use the toolbar pressed color (got {presenter.Background}).");
        RunningClocksChecks.Pointer(root, todosButton, RawPointerEventType.LeftButtonUp);
        RunningClocksChecks.Pointer(root, panel.FindControl<Button>("Time")!, RawPointerEventType.Move);
        ClockOverlayChecks.Pump(150);
        Require(Equals(presenter.Background, toolbar.FindResource("OverlayPressedBrush")),
            "The Todos button must stay highlighted while its panel is open.");
        var row = panel.FindControl<StackPanel>("TaskList")!.GetVisualDescendants().OfType<HoldToCompleteCheckBox>().Single();
        Require(AutomationProperties.GetName(row) == "From Luffy's hover panel" && !panel.FindControl<StackPanel>("TimerPane")!.IsVisible,
            "Todos must show the saved task in the strip.");
        var todoRoot = TopLevel.GetTopLevel(row)!;
        var priority = panel.FindControl<StackPanel>("TaskList")!.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button)?.StartsWith("Priority 2.") == true);
        RunningClocksChecks.Pointer(todoRoot, priority, RawPointerEventType.Move);
        RunningClocksChecks.Pointer(todoRoot, priority, RawPointerEventType.LeftButtonDown, RawInputModifiers.LeftMouseButton);
        RunningClocksChecks.Pointer(todoRoot, priority, RawPointerEventType.LeftButtonUp);
        ClockOverlayChecks.Pump(550);
        var picker = priority.ContextMenu!;
        Require(popup.IsOpen && picker.IsOpen, "The priority picker must stay open in Luffy's hover panel.");
        var choice = picker.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "5"));
        choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        ClockOverlayChecks.Pump(320);
        Require(TodoOrganizationStore.Load(settings.ObsidianVaultFolder, settings.NotesSubfolder).GetPriority(savedTask) == 5,
            "Luffy's priority picker must save to the shared task.");
        var taskList = panel.FindControl<StackPanel>("TaskList")!;
        row = taskList.GetVisualDescendants().OfType<HoldToCompleteCheckBox>().Single();
        Require(AutomationProperties.GetHelpText(row)!.Contains("Priority 5"), "The compact row did not refresh after changing priority.");
        var meterAfterChange = taskList.GetVisualDescendants().OfType<TodoHoldMeter>().Single();
        RunningClocksChecks.Pointer(todoRoot, row, RawPointerEventType.Move);
        RunningClocksChecks.Pointer(todoRoot, row, RawPointerEventType.LeftButtonDown, RawInputModifiers.LeftMouseButton);
        Require(row.IsHolding, $"Pressing the todo must start a hold (hovered={row.IsPointerOver}, open={popup.IsOpen}, size={row.Bounds.Size}).");
        ClockOverlayChecks.Pump(240);
        Require(meterAfterChange.IsVisible && meterAfterChange.Value is > 0 and < 1, "The hold bar must fill before completion.");
        RunningClocksChecks.Pointer(todoRoot, row, RawPointerEventType.LeftButtonUp);
        Require(!meterAfterChange.IsVisible && meterAfterChange.Value == 0 && row.IsChecked == false,
            "Releasing early must reset the hold bar and leave the task open.");
        ClockOverlayChecks.Pump(520);
        RunningClocksChecks.Pointer(todoRoot, row, RawPointerEventType.LeftButtonDown, RawInputModifiers.LeftMouseButton);
        var badge = panel.FindControl<Border>("Badge")!;
        var wait = Stopwatch.StartNew();
        while (badge.IsVisible && wait.Elapsed < TimeSpan.FromSeconds(3)) ClockOverlayChecks.Pump(40);
        RunningClocksChecks.Pointer(todoRoot, panel, RawPointerEventType.LeftButtonUp);
        bool saved = ObsidianNotesSync.LoadAllNotes(settings.ObsidianVaultFolder, settings.NotesSubfolder)
            .Single(e => e.Text == "From Luffy's hover panel").IsCompleted;
        var count = panel.FindControl<TextBlock>("Count")!.Text;
        Require(saved && !badge.IsVisible && panel.FindControl<TextBlock>("TodoEmpty") is { IsVisible: true, Text: "No open todos." } && Animation(pet) == "celebrate",
            $"Holding a task must complete it (saved={saved}, count={count}, animation={Animation(pet)}, open={popup.IsOpen}).");
        var showCompleted = panel.FindControl<CheckBox>("ShowCompleted")!;
        showCompleted.IsChecked = true;
        ClockOverlayChecks.Pump(30);
        Require(taskList.GetVisualDescendants().OfType<HoldToCompleteCheckBox>().Any(task =>
            AutomationProperties.GetName(task) == "From Luffy's hover panel" && task.IsChecked == true) && !badge.IsVisible,
            "Show completed must reveal the finished task without changing the open count.");
        showCompleted.IsChecked = false;
        ClockOverlayChecks.Pump(100);
        Click("Manage");
        for (int i = 0; i < 10 && viewer == null; i++) ClockOverlayChecks.Pump(50);
        var todosSelected = viewer?.FindControl<RadioButton>("FilterTodosRadio")?.IsChecked;
        bool timerOverlayVisible = (bool)Call(controller, "IsTimerOverlayVisible", timer)!;
        Require(todosSelected == true && !overlay.IsVisible && !timerOverlayVisible,
            $"Manage must open the Todos filter and leave overlays hidden (viewer={viewer != null}, filter={todosSelected}, todo overlay={overlay.IsVisible}, timer overlay={timerOverlayVisible}).");
        viewer!.Close();

        var petPixels = PixelSize.FromSize(pet.ClientSize, pet.RenderScaling);
        for (int i = 0; i < 64 && Animation(pet) == "celebrate"; i++) Call(pet, "AdvanceFrame");
        pet.Position = new PixelPoint(area.Right - petPixels.Width, area.Bottom - petPixels.Height);
        ClockOverlayChecks.Pump(40);
        Hover();
        ClockOverlayChecks.Pump(400);
        var corner = panel.PointToScreen(new Point(panel.Bounds.Width - 1, panel.Bounds.Height - 1));
        Require(popup.IsOpen && area.Contains(panel.PointToScreen(default)) && area.Contains(corner) && corner.Y <= pet.Position.Y,
            "The hover strip must fit above Luffy at the bottom-right corner.");
        Require(Animation(pet) == "idle", "Opening the toolbar above Luffy must preserve his idle animation.");
        RunningClocksChecks.Pointer(pet, surface, RawPointerEventType.LeaveWindow);
        var timeButton = panel.FindControl<Button>("Time")!;
        var buttonY = timeButton.PointToScreen(default).Y;
        Click("Time");
        Require(Math.Abs(timeButton.PointToScreen(default).Y - buttonY) <= 2,
            "Opening timer details above Luffy must keep the buttons beside him.");
        RunningClocksChecks.Pointer(TopLevel.GetTopLevel(panel)!, timeButton, RawPointerEventType.LeaveWindow);
        ClockOverlayChecks.Pump(550);
        Require(!popup.IsOpen, "Leaving Luffy and the strip must dismiss the panel.");
    }

    private static void CaptureHoverStrip(Control pet, Control panel, string path)
    {
        var width = Math.Max(pet.Bounds.Width, panel.Bounds.Width);
        var height = pet.Bounds.Height + panel.Bounds.Height;
        using var image = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(width + 16), (int)Math.Ceiling(height + 16)), new Vector(96, 96));
        using (var dc = image.CreateDrawingContext())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.Parse("#232326")), null, new Rect(image.Size));
            foreach (var (control, y) in new[] { (pet, 8d), (panel, 8 + pet.Bounds.Height) })
                dc.DrawRectangle(new VisualBrush(control), null, new Rect(new Point(8 + (width - control.Bounds.Width) / 2, y), control.Bounds.Size));
        }
        image.Save(path);
    }

    private static void VerifyUprightSceneScale(Window pet)
    {
        using var source = Avalonia.Platform.AssetLoader.Open(new Uri("avares://StopwatchOverlay.Desktop/Assets/DesktopPet/Luffy/pet.json"));
        using var pack = JsonDocument.Parse(source);
        var animations = pack.RootElement.GetProperty("animations");
        var atlas = (Bitmap)GetField(pet, "_atlas")!;
        int side = pack.RootElement.GetProperty("frame_size")[0].GetInt32();
        var pixels = GC.AllocateArray<byte>(side * side * 4, pinned: true);

        (int Top, int Sole, int HatWidth) Measure(string name, int pose)
        {
            var frame = animations.GetProperty(name).GetProperty("frames")[pose];
            var rect = new PixelRect(frame.GetProperty("x").GetInt32(), frame.GetProperty("y").GetInt32(), side, side);
            atlas.CopyPixels(rect, Marshal.UnsafeAddrOfPinnedArrayElement(pixels, 0), pixels.Length, side * 4);
            int top = side, sole = -1, hatWidth = 0;
            for (int y = 0; y < side; y++)
            {
                int left = side, right = -1, ink = 0;
                for (int x = 0; x < side; x++)
                {
                    if (pixels[(y * side + x) * 4 + 3] < 70) continue;
                    left = Math.Min(left, x);
                    right = x;
                    ink++;
                }
                if (ink < 6) continue;
                top = Math.Min(top, y);
                sole = y;
                if (y - top is >= 25 and < 65) hatWidth = Math.Max(hatWidth, right - left + 1);
            }
            return (top, sole, hatWidth);
        }

        var idle = Measure("idle", 0);
        Require(idle.HatWidth > 0, "The idle sprite must contain a visible straw hat.");
        var idleCel = animations.GetProperty("idle").GetProperty("frames")[0];
        bool IsIdleCel(JsonElement frame) =>
            frame.GetProperty("x").GetInt32() == idleCel.GetProperty("x").GetInt32() &&
            frame.GetProperty("y").GetInt32() == idleCel.GetProperty("y").GetInt32();
        var rotation = pack.RootElement.GetProperty("activity_rotations").GetProperty("working");
        foreach (var group in new[] { "rest_poses", "clips", "rare" })
        foreach (var entry in rotation.GetProperty(group).EnumerateArray())
        {
            var name = entry.GetString()!;
            var cels = animations.GetProperty(name).GetProperty("frames").EnumerateArray().ToArray();
            Require(IsIdleCel(cels[0]) && IsIdleCel(cels[^1]), $"{name} must join the next scene on the shared idle drawing.");
            Require(cels.Any(f => f.GetProperty("duration_ms").GetInt32() <= 125) &&
                cels.Any(f => f.GetProperty("duration_ms").GetInt32() >= 700),
                $"{name} needs a quick gesture and a readable held pose.");
        }
        // Sample the upright recovery poses. Props, bows and jumps have their own silhouettes.
        (string Name, int Pose)[] settled = [("thinking", 0), ("working", 12), ("watch_seated", 18),
            ("beetle", 16), ("stolen_bite", 16), ("pirate_flag", 17), ("island_song", 15),
            ("fishing", 16), ("ninja", 15), ("chopsticks", 16), ("barrel", 21)];
        foreach (var (name, pose) in settled)
        {
            var measured = Measure(name, pose);
            Require(Math.Abs(measured.Top - idle.Top) <= 3 && Math.Abs(measured.Sole - idle.Sole) <= 2
                && Math.Abs(measured.HatWidth - idle.HatWidth) <= 7,
                $"The upright {name} pose must match idle at scene changes. Expected {idle}, got {measured}.");
        }
    }

    private static void VerifySizeSettings(ControllerWindow controller, Window pet, AppSettings settings, string settingsPath)
    {
        var origin = pet.Position;
        Call(controller, "SettingsButton_Click", null, new RoutedEventArgs());
        var panel = (SettingsWindow)GetField(controller, "_settingsWindow")!;
        try
        {
            var navigation = panel.FindControl<ListBox>("NavigationList")!;
            navigation.SelectedItem = navigation.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, "Appearance"));
            ClockOverlayChecks.Pump(60);
            var slider = panel.GetVisualDescendants().OfType<Slider>().SingleOrDefault(control => control.Name == "DesktopPetSizeSlider");
            Require(slider?.IsVisible == true && slider.Bounds.Width > 0, "Appearance must expose a visible Luffy size slider.");
            Require(slider!.Value == 100 && slider.Minimum == 50 && slider.Maximum == 200,
                "Luffy must start at 100% with a size range from 50% to 200%.");

            slider.Value = 50;
            ClockOverlayChecks.Pump(60);
            Require(Math.Abs(pet.ClientSize.Width - 48) < 1 && Math.Abs(pet.ClientSize.Height - 48) < 1,
                "The minimum setting must display the pet at half size.");
            var sprite = (Image)GetField(pet, "_sprite")!;
            var smallSizeSampling = RenderOptions.GetBitmapInterpolationMode(sprite);
            slider.Value = 150;
            ClockOverlayChecks.Pump(60);
            Require(ReferenceEquals(Pet(controller), pet) && pet.Position == origin
                && Math.Abs(pet.ClientSize.Width - 144) < 1 && Math.Abs(pet.ClientSize.Height - 144) < 1,
                "Changing the setting must resize the existing pet in place.");
            var grip = pet.PointToScreen(new Point(90 * pet.ClientSize.Width / 128, 21 * pet.ClientSize.Height / 128));
            var cursor = new PixelPoint(grip.X + 23, grip.Y + 17);
            Require(Equals(Call(pet, "PositionAtDragGrip", cursor), new PixelPoint(origin.X + 23, origin.Y + 17)),
                "A resized pet must still line up its vest grip with the cursor.");

            var screen = pet.Screens.Primary ?? pet.Screens.All.First();
            var area = screen.WorkingArea;
            int side = (int)Math.Ceiling(144 * screen.Scaling);
            var corner = new PixelPoint(area.Right - side, area.Bottom - side);
            SetField(pet, "_dragMoved", true);
            pet.Position = corner;
            ClockOverlayChecks.Pump(260);
            Call(pet, "OnScreensChanged", null, EventArgs.Empty);
            slider.Value = 200;
            ClockOverlayChecks.Pump(60);
            Require(sprite.Source is CroppedBitmap frame && frame.SourceRect.Size == new PixelSize(256, 256),
                "Luffy must use the full-resolution artwork at 200%.");
            double displayPixels = Math.Min(sprite.Bounds.Width, sprite.Bounds.Height) * pet.RenderScaling;
            var expectedSampling = displayPixels > 256 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality;
            Require(RenderOptions.GetBitmapInterpolationMode(sprite) == expectedSampling,
                "Luffy must sample the artwork according to its physical display size.");
            int expanded = (int)Math.Ceiling(192 * screen.Scaling);
            Require(pet.Position == new PixelPoint(area.Right - expanded, area.Bottom - expanded)
                && settings.DesktopPetPosition == new DesktopPetPosition(corner.X, corner.Y),
                "Growing at a screen edge must fit the pet on-screen and preserve the saved position.");
            slider.Value = 50;
            ClockOverlayChecks.Pump(60);
            Require(RenderOptions.GetBitmapInterpolationMode(sprite) == smallSizeSampling,
                "Shrinking Luffy must restore the appropriate sampling for the smaller size.");
            slider.Value = 150;
            ClockOverlayChecks.Pump(60);
            Require(pet.Position == corner, "Shrinking must restore the saved position.");

            var savedSizeSampling = RenderOptions.GetBitmapInterpolationMode(sprite);
            Require(SettingsStore.Save(settings, settingsPath), "Could not persist Luffy's size in isolated settings.");
            var saved = SettingsStore.Load(settingsPath);
            Require(saved.DesktopPetSizePercent == 150,
                "Luffy's size must round-trip through settings.");
            Call(controller, "SetDesktopPetVisible", false);
            Call(controller, "SetDesktopPetVisible", true);
            ClockOverlayChecks.Pump(60);
            var reopened = Pet(controller);
            Require(Math.Abs(reopened.ClientSize.Width - 144) < 1 && reopened.Position == corner,
                "Showing the pet again must use its saved size and position.");
            Require(RenderOptions.GetBitmapInterpolationMode((Image)GetField(reopened, "_sprite")!) == savedSizeSampling,
                "Showing Luffy again must apply the sampling for his saved size.");
        }
        finally { panel.Close(); }
    }

    private static void VerifyIdleSleep(Window pet)
    {
        var origin = pet.Position;
        var near = new Point(-40, pet.ClientSize.Height / 2);
        var far = new Point(-200, pet.ClientSize.Height / 2);
        void AgeIdle(int seconds) =>
            SetField(pet, "_lastActivityAt", Stopwatch.GetTimestamp() - Stopwatch.Frequency * seconds);

        AgeIdle(34);
        Call(pet, "UpdateIdleSleep", far);
        Require(Animation(pet) == "idle", "A fresh idle stretch must start quietly.");
        AgeIdle(35);
        var lastActivity = GetField(pet, "_lastActivityAt");
        Call(pet, "UpdateIdleSleep", far);
        Require(Animation(pet) == "fidget" && pet.Position == origin, "Luffy must fidget in place after 35 quiet seconds.");
        var frameTimer = (Avalonia.Threading.DispatcherTimer)GetField(pet, "_frameTimer")!;
        int boredMs = 0;
        while (boredMs < 25000)
        {
            Require(Animation(pet) == "fidget" && pet.Position == origin, "Luffy must stay bored in place for 25 seconds.");
            int holdMs = (int)frameTimer.Interval.TotalMilliseconds;
            Require(holdMs > 0, "Every bored pose needs a positive duration.");
            boredMs += holdMs;
            Call(pet, "AdvanceFrame");
        }
        Require(boredMs == 25000 && Animation(pet) == "sleep" && Equals(lastActivity, GetField(pet, "_lastActivityAt")),
            "The last drowsy pose must lead directly into sleep at 60 seconds.");
        Call(pet, "WakePet", false);
        AgeIdle(35);
        Call(pet, "UpdateIdleSleep", far);
        AgeIdle(59);
        Call(pet, "UpdateIdleSleep", far);
        Require(Animation(pet) == "fidget", "The clock must keep Luffy awake until the full minute.");
        AgeIdle(60);
        Call(pet, "UpdateIdleSleep", far);
        Require(Animation(pet) == "sleep", "The sleep deadline must hold even if frame playback runs late.");
        Call(pet, "WakePet", false);
        AgeIdle(61);
        Call(pet, "UpdateIdleSleep", near);
        Require(Animation(pet) == "idle", "A cursor close to Luffy must keep him awake.");
        AgeIdle(35);
        Call(pet, "UpdateIdleSleep", far);
        Require(Animation(pet) == "fidget", "Activity must rearm the fidget.");
        Call(pet, "UpdateIdleSleep", near);
        Call(pet, "UpdateGlance", near);
        Require(Animation(pet) == "idle" && LookIndex(pet) >= 0, "An approaching cursor must take over the fidget immediately.");
        AgeIdle(35);
        Call(pet, "UpdateIdleSleep", far);
        Call(pet, "PlayEventReaction", "timer.lap");
        Require(Animation(pet) == "lap_salute", "An app event must take priority over the fidget.");
        for (int frame = 0; frame < 4; frame++) Call(pet, "AdvanceFrame");
        AgeIdle(35);
        Call(pet, "UpdateIdleSleep", far);
        Call(pet, "SetWorking", true);
        Require(Animation(pet) == "working", "Starting a timer must immediately end the fidget.");
        Call(pet, "SetWorking", false);
        AgeIdle(61);
        for (int frame = 0; frame < 12; frame++) Call(pet, "AdvanceFrame");
        Call(pet, "UpdateIdleSleep", far);
        Require(Animation(pet) == "sleep" && pet.Position == origin && LookIndex(pet) == -1,
            "Luffy must doze in place after a minute away from the cursor.");
        Require(((Avalonia.Threading.DispatcherTimer)GetField(pet, "_lookTimer")!).IsEnabled,
            "Sleeping Luffy must still watch for a nearby cursor.");
        var sleepingSprite = (Image)GetField(pet, "_sprite")!;
        var settled = sleepingSprite.Source;
        int breathMs = 0;
        for (int frame = 0; frame < 80; frame++)
        {
            Require(frameTimer.Interval == TimeSpan.FromMilliseconds(80), "Every sleeping breath frame must have an even cadence.");
            breathMs += (int)frameTimer.Interval.TotalMilliseconds;
            Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "sleep" && pet.Position == origin,
                "Luffy must breathe in place until a wake trigger arrives.");
            if (frame == 39) Require(!ReferenceEquals(settled, sleepingSprite.Source),
                "Luffy must reach the raised breathing pose halfway through the cycle.");
        }
        Require(breathMs == 6400 && ReferenceEquals(settled, sleepingSprite.Source),
            "One slow breath must return to the settled pose.");
        Call(pet, "UpdateIdleSleep", near);
        Require(Animation(pet) == "wake" && pet.Position == origin,
            "A nearby cursor must play Luffy's wake-up animation in place.");
        Call(pet, "UpdateGlance", near);
        Require(LookIndex(pet) == -1, "A glance must wait until the wake-up animation finishes.");
        Call(pet, "AdvanceFrame");
        Call(pet, "UpdateIdleSleep", near);
        Require((int)GetField(pet, "_frameIndex")! == 1, "A nearby cursor must not restart the wake-up animation.");
        for (int frame = 1; frame < 4; frame++) Call(pet, "AdvanceFrame");
        Require(Animation(pet) == "idle" && pet.Position == origin,
            "Luffy must return to idle in place after waking.");
        Call(pet, "UpdateGlance", near);
        Require(LookIndex(pet) >= 0, "Luffy must be able to glance after waking.");
        Call(pet, "UpdateIdleSleep", far);
        Require(Animation(pet) == "idle", "Waking must restart the inactivity delay.");

        AgeIdle(61);
        Call(pet, "UpdateIdleSleep", far);
        Call(pet, "SetWorking", true);
        Require(Animation(pet) == "working", "Starting a timer must wake Luffy into his working pose.");
        AgeIdle(61);
        Call(pet, "UpdateIdleSleep", far);
        Require(Animation(pet) == "working", "A running timer must keep Luffy awake.");
        Call(pet, "SetWorking", false);
        Call(pet, "UpdateIdleSleep", far);
        Require(Animation(pet) == "idle", "Pausing the last timer must start a fresh inactivity delay.");

        AgeIdle(61);
        Call(pet, "UpdateIdleSleep", far);
        Call(pet, "UpdateIdleSleep", near);
        Call(pet, "SetWorking", true);
        Require(Animation(pet) == "working", "Starting a timer must interrupt the wake-up animation.");
        Call(pet, "SetWorking", false);

        AgeIdle(61);
        Call(pet, "UpdateIdleSleep", far);
        Call(pet, "UpdateIdleSleep", near);
        var pointer = new Avalonia.Input.Pointer(4910, PointerType.Mouse, true);
        TodoReorderChecks.Press(pet, pointer, pet);
        Require(Animation(pet) == "idle", "A press must end the wake-up animation before a click or drag.");
        TodoReorderChecks.Release(pet, pointer, pet, new Point(48, 48));
        Require(Animation(pet) == "greet", "A click during wake-up must still greet immediately.");
        for (int frame = 0; frame < 4; frame++) Call(pet, "AdvanceFrame");
        Require(Animation(pet) == "idle", "Luffy must return to idle after greeting on wake.");
    }

    private static PixelPoint VerifyNativeDrag(Window pet, AppSettings settings)
    {
        const uint enterSizeMove = 0x0231;
        const uint exitSizeMove = 0x0232;
        var handle = pet.TryGetPlatformHandle()!.Handle;
        var origin = pet.Position;
        var before = settings.DesktopPetPosition;
        var drop = new PixelPoint(origin.X + 30, origin.Y + 20);
        var grip = new Point(90 * pet.ClientSize.Width / 128, 21 * pet.ClientSize.Height / 128);
        var gripOnScreen = pet.PointToScreen(grip);
        var cursor = new PixelPoint(gripOnScreen.X + 30, gripOnScreen.Y + 20);

        SendMessage(handle, enterSizeMove, 0, 0);
        Require(Animation(pet) == "held" && LookIndex(pet) == -1,
            "Starting a native drag must lift Luffy into the held pose.");
        var sprite = (Image)GetField(pet, "_sprite")!;
        var sway = sprite.RenderTransform as RotateTransform
            ?? throw new Exception("The held pose must rotate about the vest.");
        int x = (int)GetField(pet, "_lastSwayX")!;
        long sample = (long)GetField(pet, "_lastSwaySample")!;
        long step = Stopwatch.Frequency / 10;
        Call(pet, "UpdateDragSway", x + 600, sample + step);
        Require(sway.Angle is > 1 and <= 4 && sprite.PointToScreen(grip) == gripOnScreen,
            "Dragging right must swing the feet left while the vest stays pinned.");
        Call(pet, "UpdateDragSway", x - 600, sample + step * 2);
        Require(sway.Angle is < -1 and >= -4, "Reversing direction must reverse the sway.");
        Call(pet, "UpdateDragSway", x - 600, sample + Stopwatch.Frequency);
        Require(sway.Angle == 0, "The held pose must settle when the grip stops moving.");
        var pinned = Call(pet, "PositionAtDragGrip", cursor);
        Require(Equals(pinned, drop), "The drag position must put the vest grip at the cursor.");
        pet.Position = (PixelPoint)pinned!;
        Call(pet, "AdvanceFrame");
        Require(pet.PointToScreen(grip) == cursor, "The Hoy wave must keep the vest grip under the cursor.");
        ClockOverlayChecks.Pump(450);
        Require(Animation(pet) == "held" && settings.DesktopPetPosition == before,
            "Pausing in a native move must hold the pose and wait to save the drop.");
        Call(pet, "SetWorking", true);
        Require(Animation(pet) == "held", "A timer changing state must not interrupt the held pose.");
        SendMessage(handle, exitSizeMove, 0, 0);
        Require(sprite.RenderTransform == null, "The drop must clear the held rotation before landing.");
        Require(Animation(pet) == "place" && pet.Position == drop
            && settings.DesktopPetPosition == new DesktopPetPosition(drop.X, drop.Y),
            "Holding still before release must play the gentle placement at the saved drop point.");
        for (int frame = 0; frame < 3; frame++) Call(pet, "AdvanceFrame");
        Require(Animation(pet) == "working", "The landing must return to the latest timer state.");
        Call(pet, "SetWorking", false);

        SendMessage(handle, enterSizeMove, 0, 0);
        ClockOverlayChecks.Pump(450);
        drop = new PixelPoint(drop.X + 10, drop.Y);
        pet.Position = drop;
        SendMessage(handle, exitSizeMove, 0, 0);
        Require(Animation(pet) == "land", "Moving again before release must restore the lively landing.");
        for (int frame = 0; frame < 4; frame++) Call(pet, "AdvanceFrame");

        SendMessage(handle, enterSizeMove, 0, 0);
        pet.Position = origin;
        pet.Position = drop;
        SendMessage(handle, exitSizeMove, 0, 0);
        Require(Animation(pet) == "idle" && pet.Position == drop,
            "A move that ends at its original position must return to idle without a landing.");

        SendMessage(handle, enterSizeMove, 0, 0);
        Call(pet, "Celebrate");
        pet.Position = origin;
        SendMessage(handle, exitSizeMove, 0, 0);
        Require(Animation(pet) == "celebrate" && pet.Position == origin,
            "Dropping Luffy must leave a celebration playing when a timer finishes during the move.");
        AdvanceCelebration(pet);
        return origin;
    }

    private static PixelPoint VerifyLinuxDrag(Window pet, AppSettings settings)
    {
        var display = (nint)GetField(pet, "_x11Display")!;
        Require(display != 0, "The X11 pet must open a cursor connection.");
        var origin = pet.Position;
        var saved = settings.DesktopPetPosition;
        var center = pet.PointToScreen(new Point(pet.ClientSize.Width / 2, pet.ClientSize.Height / 2));
        void Move(int x, int y)
        {
            Require(XTestFakeMotionEvent(display, -1, x, y, 0) != 0, "Could not move the X11 test pointer.");
            XSync(display, 0);
            ClockOverlayChecks.Pump(80);
        }
        void Button(int pressed)
        {
            Require(XTestFakeButtonEvent(display, 1, pressed, 0) != 0, "Could not send the X11 test button.");
            XSync(display, 0);
            ClockOverlayChecks.Pump(30);
        }

        Move(origin.X - 25, center.Y);
        Require(LookIndex(pet) == 12, "The pet must follow an X11 cursor outside its window.");
        Move(center.X, center.Y);
        Button(1);
        try
        {
            Move(center.X + 100, center.Y + 70);
            Require(Animation(pet) == "held" && pet.Position != origin && settings.DesktopPetPosition == saved,
                "An X11 drag must lift the pet and preserve the saved location until release.");
            ClockOverlayChecks.Pump(470);
            Require(Animation(pet) == "held" && settings.DesktopPetPosition == saved,
                "Holding the button still must not save the position early.");
        }
        finally { Button(0); }
        Require(Animation(pet) == "place" && settings.DesktopPetPosition == new DesktopPetPosition(pet.Position.X, pet.Position.Y),
            "An X11 release must play the gentle landing and save the drop.");
        for (int i = 0; i < 3; i++) Call(pet, "AdvanceFrame");
        Move(pet.Position.X - 25, pet.Position.Y + (center.Y - origin.Y));
        Require(Animation(pet) == "idle" && LookIndex(pet) == 12, "The pet must follow the pointer again after landing.");
        Move(0, 0);
        SetField(pet, "_lastActivityAt", Stopwatch.GetTimestamp() - Stopwatch.Frequency * 61);
        ClockOverlayChecks.Pump(120);
        Require(Animation(pet) == "sleep", "On X11 the idle timer must put the pet to sleep.");
        Move(pet.Position.X - 25, pet.Position.Y + (center.Y - origin.Y));
        Require(Animation(pet) == "wake", "An approaching X11 cursor must wake the pet.");
        for (int i = 0; i < 4; i++) Call(pet, "AdvanceFrame");
        Move(0, 0);
        return pet.Position;
    }

    [DllImport("libXtst.so.6")]
    private static extern int XTestFakeMotionEvent(nint display, int screen, int x, int y, nuint delay);

    [DllImport("libXtst.so.6")]
    private static extern int XTestFakeButtonEvent(nint display, uint button, int pressed, nuint delay);

    [DllImport("libX11.so.6")]
    private static extern int XSync(nint display, int discard);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    private static Point CursorDirection(Window pet, double degrees)
    {
        double angle = degrees * Math.PI / 180;
        return new Point(pet.ClientSize.Width / 2 + 55 * Math.Sin(angle),
            pet.ClientSize.Height / 2 - 55 * Math.Cos(angle));
    }

    private static void VerifyGlances(Window pet)
    {
        var sprite = (Image)GetField(pet, "_sprite")!;
        var anchor = pet.Position;
        Call(pet, "UpdateGlance", CursorDirection(pet, 0));
        var directions = (Array)GetField(pet, "_lookFrames")!;
        Require(directions.Length == 16, "The bundled Luffy pack must expose all 16 directions.");
        for (int index = 0; index < directions.Length; index++)
        {
            Call(pet, "UpdateGlance", CursorDirection(pet, index * 22.5));
            Require(LookIndex(pet) == index && ReferenceEquals(sprite.Source, directions.GetValue(index)),
                $"Luffy selected the wrong sprite for direction {index}.");
        }
        Call(pet, "UpdateGlance", CursorDirection(pet, 0));
        Call(pet, "UpdateGlance", CursorDirection(pet, 13));
        Require(LookIndex(pet) == 0, "A small movement across a direction boundary should keep the current glance.");
        Call(pet, "UpdateGlance", CursorDirection(pet, 16));
        Require(LookIndex(pet) == 1, "A sustained change beyond the boundary should pick the new direction.");
        Call(pet, "AdvanceFrame");
        Require(ReferenceEquals(sprite.Source, directions.GetValue(1)), "An idle blink should not interrupt a glance.");

        var centerY = pet.ClientSize.Height / 2;
        Call(pet, "UpdateGlance", new Point(-85, centerY));
        Require(LookIndex(pet) == -1 && !directions.Cast<object>().Contains(sprite.Source!),
            "Luffy should return to the idle animation when the pointer leaves.");
        Call(pet, "UpdateGlance", new Point(-68, centerY));
        Require(LookIndex(pet) == -1, "A pointer outside the entry radius should not wake a new glance.");
        Call(pet, "UpdateGlance", new Point(-60, centerY));
        Require(LookIndex(pet) == 12, "A nearby pointer to the left should turn Luffy left.");
        Call(pet, "UpdateGlance", new Point(-68, centerY));
        Require(LookIndex(pet) == 12 && pet.Position == anchor,
            "A glance should stay steady near its outer edge and keep Luffy in place.");
    }

    private static void VerifyCursorPunch(Window pet)
    {
        var start = pet.Position;
        var right = new Point(75, 52);
        var away = new Point(-60, 0);
        var facing = (ScaleTransform)GetField(pet, "_punchFacing")!;
        void Observe(Point point, long time, bool pressed = false) => Call(pet, "ObservePunch", point, pressed, time);
        void Advance(int count)
        {
            for (int i = 0; i < count; i++) Call(pet, "AdvanceFrame");
        }

        Observe(right, 0);
        Observe(right, 2499);
        Require(Animation(pet) == "idle", "A brief hover must leave Luffy idle.");
        Observe(right, 2500, pressed: true);
        Observe(right, 4000);
        Require(Animation(pet) == "idle", "A held button must reset the hover delay.");
        SetField(pet, "_nativePointerOverTools", true);
        Observe(right, 7000);
        SetField(pet, "_nativePointerOverTools", false);
        Require(Animation(pet) == "idle", "Luffy must not punch the hover toolbar.");
        var targets = new[] { right, new Point(22, 35), new Point(48, 20), new Point(81, 79) };
        long now = 8000;
        for (int attempt = 0; attempt < targets.Length; attempt++, now += 17000)
        {
            var target = targets[attempt];
            Observe(away, now);
            Observe(target, now);
            Observe(target, now + 2500);
            bool rebound = attempt == 3;
            Require(Animation(pet) == (rebound ? "pistol_practice" : "pistol_hit") &&
                facing.ScaleX == (target.X < 48 ? -1 : 1), "Luffy must face the pointer and only occasionally misfire.");
            Advance(21);
            Require((bool)GetField(pet, "_punchArmed")!, "The pointer moved before extension.");
            // Resolve the contact without warping the test machine's cursor.
            var origin = pet.PointToScreen(target);
            var moved = (PixelPoint)Call(pet, "ResolvePunch", target, false)!;
            double distance = Math.Sqrt(Math.Pow(moved.X - origin.X, 2) + Math.Pow(moved.Y - origin.Y, 2));
            Require((target.X < 48 ? moved.X < origin.X : moved.X >= origin.X) &&
                !(bool)Call(pet, "IsCursorNearPet", pet.PointToClient(moved), 80d)! &&
                Call(pet, "ResolvePunch", target, false) == null, "A punch must push the pointer out of sight only once.");
            void Push() => Call(pet, "StartCursorPush", origin, moved, now);
            PixelPoint? Step(PixelPoint position, int ms, bool pressed = false) =>
                (PixelPoint?)Call(pet, "StepCursorPush", position, pressed, now + ms);
            Push();
            var cursor = origin;
            double Travel(int ms)
            {
                cursor = Step(cursor, ms) ?? cursor;
                return Math.Sqrt(Math.Pow(cursor.X - origin.X, 2) + Math.Pow(cursor.Y - origin.Y, 2));
            }
            double first = Travel(35), peak = Travel(70), middle = Travel(140), late = Travel(210);
            Require(first > 0 && peak - first > first && middle - peak > late - middle &&
                late - middle > distance - late && late < distance && Travel(280) == distance &&
                cursor == moved && Step(cursor, 300) == null, "The pointer should accelerate, coast and stop at the original target.");
            Push();
            var midway = Step(origin, 140)!.Value;
            Require(Step(new PixelPoint(midway.X + 1, midway.Y), 160) == null && Step(midway, 280) == null,
                "Even one pixel of mouse movement must cancel the push.");
            Push();
            Require(Step(origin, 70, pressed: true) == null && Step(origin, 280) == null,
                "Pressing a mouse button must cancel the push.");
            Advance(1);
            using var image = new RenderTargetBitmap(new PixelSize(288, 288), new Vector(288, 288));
            image.Render((Control)pet.Content!);
            // A single pixel can fall on an inked line between two knuckles.
            var contact = GC.AllocateArray<byte>(9 * 9 * 4, pinned: true);
            image.CopyPixels(new PixelRect((int)target.X * 3 - 4, (int)target.Y * 3 - 4, 9, 9),
                Marshal.UnsafeAddrOfPinnedArrayElement(contact, 0), contact.Length, 9 * 4);
            Require(Enumerable.Range(0, 81).Count(i => contact[i * 4 + 3] > 200 && contact[i * 4 + 1] > 130) > 40,
                $"The drawn fist missed its contact point at {target}.");
            if (rebound)
            {
                Advance(9);
                PixelRect Pose() => ((CroppedBitmap)((Image)GetField(pet, "_sprite")!).Source!).SourceRect;
                Require(Pose() == new PixelRect(1536, 7424, 256, 256), "The recoil must land once on Luffy's face.");
                Advance(1);
                Require(Pose() == new PixelRect(2816, 7424, 256, 256), "Luffy must fling both hands open after impact.");
            }
            for (int i = 0; i < 40 && Animation(pet).StartsWith("pistol_"); i++) Advance(1);
            Call(pet, "UpdateGlance", pet.PointToClient(moved));
            Require(LookIndex(pet) == -1, "Luffy must look forward after punching the pointer away.");
            Observe(target, now + 12000);
            Observe(target, now + 16000);
            Require(Animation(pet) == "idle" && facing.ScaleX == 1 && pet.Position == start,
                "A parked cursor must not repeat the punch or change the pet's position.");
        }

        Observe(away, now);
        Call(pet, "SetWorking", true);
        Observe(new Point(-5, 48), now);
        Observe(new Point(-5, 48), now + 2600);
        Require(Animation(pet) == "pistol_hit", "A nearby cursor should also trigger while working.");
        Observe(away, now + 2700);
        Require(Call(pet, "ResolvePunch", new Point(9, 50), false) == null, "Leaving before contact must cancel the nudge.");
        Call(pet, "PlayEventReaction", "timer.started");
        Require(Animation(pet) == "ready_to_work", "Timer reactions must interrupt the punch.");
        Advance(3);
        Call(pet, "SetWorking", false);
        Require(Animation(pet) == "idle", "Finishing work must restore idle.");
        Observe(right, now + 3000);
        Observe(right, now + 5600);
        Require(Animation(pet) == "pistol_hit" && Call(pet, "ResolvePunch", right, true) == null,
            "A mouse button held at impact must prevent cursor movement.");
        Advance(31);

        var bounds = pet.Screens.ScreenFromPoint(start)!.Bounds;
        var left = new Point(12, 48);
        pet.Position = new PixelPoint(bounds.X, start.Y);
        Observe(away, now + 9000);
        Observe(left, now + 9100);
        Observe(left, now + 11700);
        Require(Call(pet, "ResolvePunch", left, false) is PixelPoint edge &&
            bounds.Contains(edge) && !(bool)Call(pet, "IsCursorNearPet", pet.PointToClient(edge), 80d)!,
            "A punch aimed off-screen must use an exit outside the glance range on the same monitor.");
        Advance(31);
        pet.Position = start;
    }

    private static void VerifyManualPunch(Window pet)
    {
        var start = pet.Position;
        Call(pet, "ToggleKeyboardControlCore");
        var map = pet.GetType().GetMethod("MovementForKey", BindingFlags.Static | BindingFlags.NonPublic)!;
        var space = map.Invoke(null, [0x20u, false])!;
        Require(space.ToString() == "Punch" && space.Equals(map.Invoke(null, [0x20u, true])),
            "Space must punch with either keyboard layout.");
        for (int attempt = 1; attempt <= 4; attempt++)
        {
            Call(pet, "ApplyMovementKey", space, true);
            Call(pet, "StepKeyboardControl");
            Require(Animation(pet) == "pistol_hit" && GetField(pet, "_movement") == null,
                "Space must start the wind-up without dropping a stationary pet.");
            var aim = attempt switch
            {
                2 => new Point(-120, 115),
                4 => new Point(-80, 320),
                _ => new Point(370, -70)
            };
            SetField(pet, "_frameIndex", 22);
            Call(pet, "PresentFrame");
            Call(pet, "LaunchManualPunch", aim, 0L);
            var window = (Window)GetField(pet, "_armWindow")!;
            var arm = window.Content!;
            var tip = (Point)arm.GetType().GetProperty("Tip")!.GetValue(arm)!;
            double gap = ((Vector)(pet.PointToClient(window.PointToScreen(tip)) - aim)).Length;
            Require(attempt == 4 ? gap > 40 : gap < 3, $"Manual punch {attempt} ended {gap} away from the target.");
            Call(pet, "StepManualPunch", aim, false, 139L);
            Require(GetField(pet, "_cursorPush") == null, "A winding-up fist must not move the cursor.");
            Call(pet, "StepManualPunch", attempt == 3 ? new Point(0, 0) : aim, false, 140L);
            Require((Animation(pet) == "pistol_practice") == (attempt >= 3), "Dodges and short swings must recoil.");
            bool wayland = (bool)pet.GetType().GetProperty("UsesWayland", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            Require((GetField(pet, "_cursorPush") != null) == (attempt <= 2 && !wayland), "Only a hit should push the cursor.");
            Call(pet, "StopCursorPush");
            if (attempt >= 3)
            {
                Vector Fist() => (Vector)arm.GetType().GetProperty("Fist")!.GetValue(arm)!;
                var throwVector = Fist();
                var previous = throwVector;
                foreach (long ms in new long[] { 180, 240, 300, 360, 420, 459 })
                {
                    Call(pet, "StepManualPunch", aim, false, ms);
                    var current = Fist();
                    var travel = previous - current;
                    Require(travel.X * throwVector.X + travel.Y * throwVector.Y > 0,
                        "A miss must keep retracting without a pause or second throw.");
                    if (ms > 300)
                        Require(Math.Abs(travel.X * throwVector.Y - travel.Y * throwVector.X) < .001,
                            "The fist must approach the cheek along the original throw direction.");
                    previous = current;
                }
                Require((previous - new Vector(35, -19)).Length < 2 && window.IsVisible,
                    "The moving fist must reach the cheek before handing off to the impact drawing.");
            }
            if (attempt == 4) break;
            Call(pet, "StepManualPunch", aim, false, 460L);
            Require(!window.IsVisible && GetField(pet, "_armWindow") == null, "The extended arm must retract.");
            Require((int)GetField(pet, "_frameIndex")! == (attempt == 3 ? 31 : 23),
                "Only a miss should skip the horizontal return and go straight to cheek contact.");
            for (int i = 0; i < 60 && Animation(pet).StartsWith("pistol_"); i++) Call(pet, "AdvanceFrame");
            Call(pet, "ApplyMovementKey", space, true);
            Call(pet, "StepKeyboardControl");
            Require(Animation(pet) == "idle", "Holding Space must not repeat a throw.");
            Call(pet, "ApplyMovementKey", space, false);
        }
        Call(pet, "StopKeyboardControl");
        Require(GetField(pet, "_armWindow") == null && ((Image)GetField(pet, "_sprite")!).Clip == null &&
            Animation(pet) == "idle" && pet.Position == start, "Leaving play must restore Luffy in place.");
    }

    private static void AdvanceCelebration(Window pet)
    {
        var clips = (System.Collections.IDictionary)GetField(pet, "_animations")!;
        var celebration = clips["celebrate"]!;
        var frames = (Array)celebration.GetType().GetProperty("Frames")!.GetValue(celebration)!;
        foreach (var frame in frames)
        {
            Require(Animation(pet) == "celebrate", "The celebration ended before its final frame.");
            Call(pet, "AdvanceFrame");
        }
        Require(Animation(pet) == "idle", "The completed celebration must return to idle.");
    }

    private static void VerifyQuickNoteReaction(ControllerWindow controller, Window pet, AppSettings settings)
    {
        var position = pet.Position;
        var entry = (NoteEntryWindow)Call(controller, "CreateQuickNoteEntry")!;
        entry.Show();
        var save = entry.FindControl<Button>("SaveButton")!;
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(entry.IsVisible && Animation(pet) == "idle", "An empty quick note must leave Luffy idle.");
        const string text = "Remember the corner of the note";
        entry.FindControl<TextBox>("NoteInputBox")!.Text = text;
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!entry.IsVisible && Animation(pet) == "tuck_note" &&
            ObsidianNotesSync.LoadAllNotes(settings.ObsidianVaultFolder, settings.NotesSubfolder)
                .Count(note => note.Type == NoteType.Note && note.Text == text) == 1,
            "Saving a new Quick Note must store it and start Luffy's hat tuck.");
        for (int i = 0; i < 6; i++)
        {
            Call(pet, "AdvanceFrame");
            Require(Animation(pet) == "tuck_note", "Luffy must finish the corner poke and grin before returning to idle.");
        }
        Call(pet, "AdvanceFrame");
        Require(Animation(pet) == "idle" && pet.Position == position, "The hat tuck must finish once and settle in place.");
    }

    private static void VerifyActivityReviewReaction(ControllerWindow controller, Window pet, PixelPoint position, string resting)
    {
        Call(controller, "OpenPeriodicReview");
        var review = (PeriodicReviewWindow)GetField(controller, "_timerCommandDialog")!;
        try
        {
            Require(review.IsVisible && Animation(pet) == "thinking", "Opening Activity Review must play the thinking pose.");
            for (int i = 0; i < 13; i++)
            {
                Call(pet, "AdvanceFrame");
                Require(Animation(pet) == "thinking" && pet.Position == position, "Thinking must loop in place throughout review.");
            }
            int previousFrame = (int)GetField(pet, "_frameIndex")!;
            Call(controller, "OpenPeriodicReview");
            Require(ReferenceEquals(review, GetField(controller, "_timerCommandDialog")) && (int)GetField(pet, "_frameIndex")! == previousFrame,
                "Focusing the open review must preserve the current thinking frame.");
        }
        finally
        {
            review.Close();
            ClockOverlayChecks.Pump(50);
        }
        Require(Animation(pet) == resting && pet.Position == position, "Closing review must restore the current resting loop in place.");

        Call(controller, "OpenPeriodicReview");
        var savingReview = (PeriodicReviewWindow)GetField(controller, "_timerCommandDialog")!;
        try
        {
            Call(savingReview, "ExecuteSave", false);
            ClockOverlayChecks.Pump(50);
            Require(!savingReview.IsVisible && savingReview.SavedSlots != null, "Saving must complete and close Activity Review.");
            Require(Animation(pet) == "captains_log" && pet.Position == position,
                "A saved review must play the captain's log reaction in place.");
            var clip = pet.GetType().GetProperty("CurrentClip", Hidden)!.GetValue(pet)!;
            int frames = ((Array)clip.GetType().GetProperty("Frames")!.GetValue(clip)!).Length;
            for (int i = (int)GetField(pet, "_frameIndex")!; i < frames; i++) Call(pet, "AdvanceFrame");
            Require(Animation(pet) == resting && pet.Position == position,
                "The captain's log reaction must play once and return to the current resting loop.");
        }
        finally
        {
            if (savingReview.IsVisible) savingReview.Close();
        }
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
