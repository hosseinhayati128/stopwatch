using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StopwatchOverlay
{
    public enum ShortcutAction
    {
        StartStop = 1,
        Reset = 2,
        ToggleOverlay = 3,
        Lap = 4,
        ToggleClock = 5,
        NewTimer = 6,
        NextTimer = 7,
        CloseTimer = 8,
        RenameTimer = 9,
        OpenDashboard = 10,
        ToggleCombinedOverlay = 11,
        CommandLeader = 12,
        ShowActiveOverlay = 13,
        OpenController = 14,
        NoteCommandLeader = 15,
        EditTimer = 16,
        UndoTimerEdit = 17,
        AddRecord = 18,
        SyncActivityWatch = 19,
        PeriodicReview = 20,
        SeparateOverlay = 21,
        MergeOverlay = 22,
        NextSeparatedOverlay = 23,
        ShowAllClocks = 24,
        ToggleActiveClocks = 25,
        ControlDesktopPet = 26
    }

    // VirtualKey == 0 means the action is unbound (no global hotkey).
    public record Shortcut(uint Modifiers, uint VirtualKey)
    {
        // Win32 modifier flags (used for both registration and capture).
        public const uint MOD_ALT     = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT   = 0x0004;
        public const uint MOD_WIN     = 0x0008;

        public static Func<uint, string>? KeyNameFormatter { get; set; }

        public static string FormatKeyName(uint virtualKey)
        {
            if (KeyNameFormatter != null)
                return KeyNameFormatter(virtualKey);

            if (virtualKey >= 0x70 && virtualKey <= 0x87)
                return $"F{virtualKey - 0x70 + 1}";
            if (virtualKey >= 0x41 && virtualKey <= 0x5A)
                return ((char)virtualKey).ToString();
            if (virtualKey >= 0x30 && virtualKey <= 0x39)
                return ((char)virtualKey).ToString();

            return virtualKey switch
            {
                0x20 => "Space",
                0x0D => "Return",
                0x1B => "Escape",
                0x09 => "Tab",
                0x08 => "Back",
                0x2E => "Delete",
                0x2D => "Insert",
                0x24 => "Home",
                0x23 => "End",
                0x21 => "PageUp",
                0x22 => "PageDown",
                0x25 => "Left",
                0x26 => "Up",
                0x27 => "Right",
                0x28 => "Down",
                _ => $"Key_{virtualKey}"
            };
        }

        // Renders as "Ctrl+Shift+S", "Win+F5", etc. Empty string if unbound.
        public string Format()
        {
            if (VirtualKey == 0) return "";
            var parts = new List<string>();
            if ((Modifiers & MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((Modifiers & MOD_ALT) != 0) parts.Add("Alt");
            if ((Modifiers & MOD_SHIFT) != 0) parts.Add("Shift");
            if ((Modifiers & MOD_WIN) != 0) parts.Add("Win");
            parts.Add(FormatKeyName(VirtualKey));
            return string.Join("+", parts);
        }
    }

    public static class CloseActionChoice
    {
        public const string Ask = "Ask";
        public const string Minimize = "Minimize";
        public const string Exit = "Exit";

        public static readonly IReadOnlyList<string> All = [Ask, Minimize, Exit];

        public static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return Ask;
            string trimmed = value.Trim();
            if (trimmed.Equals(Minimize, StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("Minimize to tray", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("Minimize to system tray", StringComparison.OrdinalIgnoreCase))
                return Minimize;
            if (trimmed.Equals(Exit, StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("Exit application", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("Close completely", StringComparison.OrdinalIgnoreCase))
                return Exit;
            return Ask;
        }
    }

    public sealed class ProjectIdleRule
    {
        public bool Enabled { get; set; } = false;
        public int IdleMinutes { get; set; } = 5;
    }

    public sealed record DesktopPetPosition(int X, int Y)
    {
        public bool FeetAligned { get; init; }
    }

    public class AppSettings
    {
        private const uint VK_F2 = 0x71;
        private const uint VK_F3 = 0x72;
        private const uint VK_F4 = 0x73;
        private const uint VK_F5 = 0x74;
        private const uint VK_F6 = 0x75;
        private const uint VK_F7 = 0x76;
        private const uint VK_F8 = 0x77;
        private const uint VK_F9 = 0x78;
        private const uint VK_F10 = 0x79;
        private const uint VK_F11 = 0x7A;
        private const uint VK_F12 = 0x7B;

        public const double DefaultCommandChainingTimeoutSeconds = 0.5;
        public const double MinimumCommandChainingTimeoutSeconds = 0.2;
        public const double MaximumCommandChainingTimeoutSeconds = 2.0;

        public static readonly IReadOnlyList<string> DefaultProjectCategories =
        [
            "Work",
            "Learning",
            "Health",
            "Hobbies",
            "Chores",
            "Social",
            "Rest"
        ];
        public List<string> ProjectCategories { get; set; } = new(DefaultProjectCategories);

        public int ShortcutSchemaVersion { get; set; } = 2;
        public Shortcut LeaderShortcut { get; set; } = DefaultLeaderShortcut();
        public Shortcut NoteLeaderShortcut { get; set; } = DefaultNoteLeaderShortcut();
        public Dictionary<ShortcutAction, Shortcut> Shortcuts { get; set; } = new();
        public Dictionary<ShortcutAction, uint> CommandModeKeys { get; set; } = DefaultCommandModeKeys();
        public Dictionary<NoteCommandAction, uint> NoteCommandModeKeys { get; set; } = DefaultNoteCommandModeKeys();
        public double CommandChainingTimeoutSeconds { get; set; } = DefaultCommandChainingTimeoutSeconds;

        // Application chrome theme. Stable display names are kept in JSON for
        // backwards compatibility with the legacy "Dark" setting.
        public string ThemeMode { get; set; } = AppThemeCatalog.Midnight;
        public string NikaBackground { get; set; } = NikaThemeCatalog.DefaultBackground;
        public string NikaTypography { get; set; } = "original-classic";
        public bool NikaControllerPixel { get; set; }
        public string ControllerLargeClockDigits { get; set; } = NikaThemeCatalog.DefaultLargeClockDigits;
        public string NikaSidebarArtwork { get; set; } = "sun-warrior";
        public double UiScalePercent { get; set; } = 90;
        public TypographySettings Typography { get; set; } = new();
        public string CloseAction { get; set; } = CloseActionChoice.Ask;

        // ThemeMode remains the JSON contract so older releases can still read
        // the panel preference. The independent overlay choice is never folded
        // back into it, even when it resolves to the same palette.
        [JsonIgnore]
        public string ApplicationTheme
        {
            get => ThemeMode;
            set => ThemeMode = value;
        }

        public string OverlayTheme { get; set; } = OverlayThemeCatalog.FollowApplicationTheme;

        // Tiled application background. Custom images are copied into the app's
        // managed data folder; settings persist only their safe leaf filenames.
        public string PanelBackgroundId { get; set; } = AppBackgroundCatalog.ThemeDefault;
        public double PanelBackgroundStrength { get; set; } =
            AppBackgroundCatalog.DefaultPatternStrength;
        public List<CustomAppBackground> CustomBackgrounds { get; set; } = new();

        // Floating-overlay appearance (global, shared across timer modes).
        public string TextColor { get; set; } = "White";
        public string BorderColor { get; set; } = "Black";
        public string FontFamily { get; set; } = "Consolas";
        public int TimeFormat { get; set; } = 1;
        public double TextSize { get; set; } = 48;
        public double BorderWidth { get; set; } = 2;
        public double BackgroundOpacity { get; set; } = 50;
        public double InactiveSeparatedOverlayOpacity { get; set; } = 35;
        public NavigatorOpaqueParts OpaqueOverlayParts { get; set; } = NavigatorOpaqueParts.Default;
        public bool HideOverlayFromCapture { get; set; } = false;

        // Layout
        public string Position { get; set; } = "Top Center";
        public int ScreenIndex { get; set; } = -1; // -1 = use default selection
        // Absolute overlay coordinates when Position == "Custom" (set by dragging the overlay).
        public bool HasCustomPosition { get; set; } = false;
        public double CustomLeft { get; set; } = 0;
        public double CustomTop { get; set; } = 0;

        // Floating todo launcher has an independent position and always starts collapsed.
        public bool TodoOverlayShowCompleted { get; set; } = true;
        public TodoAppearanceSettings TodoAppearance { get; set; } = new();
        public StopwatchAppearanceSettings StopwatchAppearance { get; set; } = new();
        public bool TodoOverlayHasPosition { get; set; }
        public int TodoOverlayLeft { get; set; }
        public int TodoOverlayTop { get; set; }

        public const int MinimumDesktopPetSizePercent = 50;
        public const int MaximumDesktopPetSizePercent = 200;
        public const int DefaultDesktopPetSizePercent = 100;
        private int _desktopPetSizePercent = DefaultDesktopPetSizePercent;

        public bool DesktopPetVisible { get; set; }
        public bool DesktopPetUseWasd { get; set; }
        public DesktopPetPosition? DesktopPetPosition { get; set; }
        public int DesktopPetSizePercent
        {
            get => _desktopPetSizePercent;
            set => _desktopPetSizePercent = Math.Clamp(value, MinimumDesktopPetSizePercent, MaximumDesktopPetSizePercent);
        }

        // Options
        public bool AutoStart { get; set; } = false;
        public bool ShowRecIndicator { get; set; } = false;
        public bool ClickThrough { get; set; } = false;
        public bool BlinkColon { get; set; } = false;
        public bool UseSmartCountdownInput { get; set; } = false;
        public bool StartWithWindows { get; set; } = false;
        public int MinimumIntervalSeconds { get; set; } = 5;
        public double MaxContinuousTimerHours { get; set; } = 8.0;
        public bool ExclusiveTimerMode { get; set; } = false;

        // Background Running Timers Reminder & Guard
        public bool BackgroundTimerReminderEnabled { get; set; } = true;
        public double BackgroundTimerReminderIntervalMinutes { get; set; } = 3.0;
        public double BackgroundTimerAcknowledgedIntervalMinutes { get; set; } = 30.0;
        public double BackgroundTimerReminderDurationSeconds { get; set; } = 30.0;
        public int BackgroundTimerMaxRemindersBeforeStop { get; set; } = 3;

        // Obsidian / Markdown Export
        public bool ObsidianAutoSyncEnabled { get; set; } = true;
        public string ObsidianVaultFolder { get; set; } = "";
        public string ObsidianExportFileName { get; set; } = "Stopwatch Log.md";
        public bool ObsidianLogUnnamedTimers { get; set; } = true;
        public string NotesSubfolder { get; set; } = "Notes";

        // Habitica task synchronization
        // The coordinator also checks installation-local ownership before starting sync.
        // API tokens must never be serialized in application settings.
        public bool HabiticaEnabled { get; set; } = false;
        public string HabiticaUserId { get; set; } = "";
        public string HabiticaClientId { get; set; } = "";

        // Telegram Notes Forwarding
        public bool TelegramEnabled { get; set; } = false;
        public string TelegramBotToken { get; set; } = "";
        public string TelegramChatId { get; set; } = "";
        public string TelegramNotesTopicId { get; set; } = "";
        public string TelegramTodosTopicId { get; set; } = "";
        public string TelegramRemindersTopicId { get; set; } = "";

        // ActivityWatch Integration
        public bool ActivityWatchEnabled { get; set; } = false;
        public string ActivityWatchServerUrl { get; set; } = "http://localhost:5600";
        public string ActivityWatchExportFileName { get; set; } = "ActivityWatch Log.md";
        public int ActivityWatchMinDurationSeconds { get; set; } = 15;
        public bool ActivityWatchIncludeWeb { get; set; } = true;
        public bool ActivityWatchIncludeTitles { get; set; } = true;
        public bool ActivityWatchSyncOnStopwatchSync { get; set; } = true;
        public bool ActivityWatchPeriodicSyncEnabled { get; set; } = true;
        public int ActivityWatchPeriodicSyncIntervalMinutes { get; set; } = 60;

        // Internet & Network Monitoring
        public bool InternetMonitorEnabled { get; set; } = true;
        public int InternetMonitorIntervalMinutes { get; set; } = 10;
        public bool InternetMonitorOnlyDuringTimers { get; set; } = false;
        public string InternetLogFileName { get; set; } = "Internet Log.md";
        public int InternetSampleSizeBytes { get; set; } = 1_000_000;
        public int InternetLogRetentionDays { get; set; } = 0; // 0 = Keep all time, >0 = purge older than X days

        // Focus Separation & Distraction Tracking
        public bool FocusTrackingEnabled { get; set; } = false;
        public int FocusDistractionThresholdMinutes { get; set; } = 5;
        public int FocusMinimumPauseSeconds { get; set; } = 10;
        public int FocusPromptTimeoutSeconds { get; set; } = 12;
        public string FocusLogFileName { get; set; } = "Focus Log.md";
        public int MaxTrackedPauseMinutes { get; set; } = 120;
        public int MaxResumePauseMinutes { get; set; } = 30;

        // Periodic Activity & Time Review
        public bool PeriodicReviewEnabled { get; set; } = false;
        public int PeriodicReviewIntervalMinutes { get; set; } = 30;
        public int PeriodicReviewSnoozeMinutes { get; set; } = 30;
        public int PeriodicReviewAutoDismissSeconds { get; set; } = 5;
        public int PeriodicReviewMinDurationSeconds { get; set; } = 15;
        public DateTime? LastPeriodicReviewCompletedUtc { get; set; } = null;
        public bool PeriodicReviewShowIdle { get; set; } = true;
        public bool PeriodicReviewAllowMultiProject { get; set; } = false;
        public double PeriodicReviewMinActivityPercent { get; set; } = 3.0;
        public bool PeriodicReviewFeelingsEnabled { get; set; } = true;
        public string PeriodicReviewFixedCollisionBehavior { get; set; } = "CutAndContinue"; // "CutAndContinue" or "StopAtFixed"
        public string MoodLogFileName { get; set; } = "Mood Log.md";
        public double DefaultMoodScore { get; set; } = 5.0;
        public List<string> MoodPresetKeywords { get; set; } =
        [
            "Anxious", "Depressed", "Sad", "Happy", "Thrilled",
            "Calm", "Focused", "Tired", "Frustrated", "Motivated",
            "Bored", "Overwhelmed", "Energetic", "Peaceful", "Distracted"
        ];

        // Idle Stopwatch Inactivity Stopping
        public bool IdleStopUnnamedTimers { get; set; } = false;
        public int DefaultIdleStopTimeoutMinutes { get; set; } = 5;
        public bool IdleStopSubtractDuration { get; set; } = true;
        public Dictionary<string, ProjectIdleRule> ProjectIdleRules { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public bool IsIdleStopActiveForProject(string? projectName, out int timeoutMinutes, out bool subtractDuration)
        {
            subtractDuration = IdleStopSubtractDuration;
            timeoutMinutes = DefaultIdleStopTimeoutMinutes > 0 ? DefaultIdleStopTimeoutMinutes : 5;

            if (string.IsNullOrWhiteSpace(projectName))
            {
                return IdleStopUnnamedTimers;
            }

            string name = projectName.Trim();
            if (ProjectIdleRules != null && ProjectIdleRules.TryGetValue(name, out var rule))
            {
                if (rule.IdleMinutes > 0)
                {
                    timeoutMinutes = rule.IdleMinutes;
                }
                return rule.Enabled;
            }

            // Default for any project without an explicit rule is deactive (false)
            return false;
        }

        public void SetProjectIdleRule(string projectName, bool enabled, int idleMinutes)
        {
            int clamped = Math.Clamp(idleMinutes, 1, 1440);
            if (string.IsNullOrWhiteSpace(projectName))
            {
                IdleStopUnnamedTimers = enabled;
                DefaultIdleStopTimeoutMinutes = clamped;
                return;
            }

            ProjectIdleRules ??= new Dictionary<string, ProjectIdleRule>(StringComparer.OrdinalIgnoreCase);
            string key = projectName.Trim();
            if (!ProjectIdleRules.TryGetValue(key, out var existing))
            {
                existing = new ProjectIdleRule();
                ProjectIdleRules[key] = existing;
            }

            existing.Enabled = enabled;
            existing.IdleMinutes = clamped;
        }

        // Last-used mode (0=Stopwatch, 1=Clock, 2=Countdown, 3=Timecode)
        public int Mode { get; set; } = 0;

        public static Shortcut DefaultLeaderShortcut() => new(Shortcut.MOD_WIN, VK_F2);
        public static Shortcut DefaultNoteLeaderShortcut() => new(Shortcut.MOD_WIN, VK_F3);
        public static Shortcut DefaultShowActiveOverlayShortcut() => new(Shortcut.MOD_WIN | Shortcut.MOD_SHIFT, VK_F7);
        public static Shortcut DefaultOpenControllerShortcut() => new(Shortcut.MOD_WIN | Shortcut.MOD_SHIFT, VK_F2);

        public static Dictionary<ShortcutAction, Shortcut> DefaultShortcuts() => new()
        {
            [ShortcutAction.CommandLeader] = DefaultLeaderShortcut(),
            [ShortcutAction.NoteCommandLeader] = DefaultNoteLeaderShortcut(),
            [ShortcutAction.ShowActiveOverlay] = DefaultShowActiveOverlayShortcut(),
            [ShortcutAction.OpenController] = DefaultOpenControllerShortcut(),
        };

        public static Dictionary<ShortcutAction, uint> DefaultCommandModeKeys() => new()
        {
            [ShortcutAction.StartStop] = ShortcutCommandMap.VK_SPACE,
            [ShortcutAction.Reset] = ShortcutCommandMap.VK_KEY_R,
            [ShortcutAction.ToggleOverlay] = ShortcutCommandMap.VK_KEY_O,
            [ShortcutAction.Lap] = ShortcutCommandMap.VK_KEY_L,
            [ShortcutAction.ToggleClock] = ShortcutCommandMap.VK_KEY_C,
            [ShortcutAction.NewTimer] = ShortcutCommandMap.VK_KEY_N,
            [ShortcutAction.NextTimer] = ShortcutCommandMap.VK_KEY_T,
            [ShortcutAction.CloseTimer] = ShortcutCommandMap.VK_KEY_X,
            [ShortcutAction.RenameTimer] = ShortcutCommandMap.VK_KEY_P,
            [ShortcutAction.OpenDashboard] = ShortcutCommandMap.VK_KEY_D,
            [ShortcutAction.OpenController] = ShortcutCommandMap.VK_KEY_W,
            [ShortcutAction.EditTimer] = ShortcutCommandMap.VK_KEY_E,
            [ShortcutAction.UndoTimerEdit] = ShortcutCommandMap.VK_KEY_U,
            [ShortcutAction.AddRecord] = ShortcutCommandMap.VK_KEY_A,
            [ShortcutAction.SyncActivityWatch] = ShortcutCommandMap.VK_KEY_S,
            [ShortcutAction.PeriodicReview] = ShortcutCommandMap.VK_KEY_V,
            [ShortcutAction.SeparateOverlay] = ShortcutCommandMap.VK_KEY_B,
            [ShortcutAction.MergeOverlay] = ShortcutCommandMap.VK_KEY_M,
            [ShortcutAction.NextSeparatedOverlay] = ShortcutCommandMap.VK_KEY_J,
            [ShortcutAction.ShowAllClocks] = ShortcutCommandMap.VK_KEY_K,
            [ShortcutAction.ToggleActiveClocks] = ShortcutCommandMap.VK_KEY_H,
            [ShortcutAction.ControlDesktopPet] = ShortcutCommandMap.VK_KEY_4
        };

        public static Dictionary<NoteCommandAction, uint> DefaultNoteCommandModeKeys() => new()
        {
            [NoteCommandAction.AddTodo] = 0x54,     // 'T'
            [NoteCommandAction.AddNote] = 0x4E,     // 'N'
            [NoteCommandAction.AddReminder] = 0x52, // 'R'
            [NoteCommandAction.ViewNotes] = 0x56,   // 'V'
            [NoteCommandAction.ToggleTodoOverlay] = 0x4F // 'O'
        };

        // Ensure shortcuts dictionary, leader shortcut, ShowActiveOverlay, and OpenController are initialized.
        public void EnsureAllActions()
        {
            Shortcuts ??= new Dictionary<ShortcutAction, Shortcut>();
            if (!Shortcuts.ContainsKey(ShortcutAction.CommandLeader))
            {
                Shortcuts[ShortcutAction.CommandLeader] = LeaderShortcut ?? DefaultLeaderShortcut();
            }
            LeaderShortcut ??= Shortcuts[ShortcutAction.CommandLeader];

            if (!Shortcuts.ContainsKey(ShortcutAction.NoteCommandLeader))
            {
                Shortcuts[ShortcutAction.NoteCommandLeader] = NoteLeaderShortcut ?? DefaultNoteLeaderShortcut();
            }
            NoteLeaderShortcut ??= Shortcuts[ShortcutAction.NoteCommandLeader];

            if (!Shortcuts.ContainsKey(ShortcutAction.ShowActiveOverlay))
            {
                var def = DefaultShowActiveOverlayShortcut();
                bool collides = Shortcuts.Values.Any(s => s != null && s.VirtualKey != 0 && s.VirtualKey == def.VirtualKey && s.Modifiers == def.Modifiers);
                Shortcuts[ShortcutAction.ShowActiveOverlay] = collides ? new Shortcut(0, 0) : def;
            }

            if (!Shortcuts.ContainsKey(ShortcutAction.OpenController))
            {
                var def = DefaultOpenControllerShortcut();
                bool collides = Shortcuts.Values.Any(s => s != null && s.VirtualKey != 0 && s.VirtualKey == def.VirtualKey && s.Modifiers == def.Modifiers);
                Shortcuts[ShortcutAction.OpenController] = collides ? new Shortcut(0, 0) : def;
            }

            EnsureCommandModeKeys();
        }

        public void EnsureCommandModeKeys()
        {
            CommandModeKeys ??= DefaultCommandModeKeys();
            if (!CommandModeKeys.ContainsKey(ShortcutAction.ControlDesktopPet) &&
                CommandModeKeys.Values.Any(static key => key is ShortcutCommandMap.VK_KEY_4 or 0x64))
                CommandModeKeys[ShortcutAction.ControlDesktopPet] = 0;
            var defCmd = DefaultCommandModeKeys();
            foreach (var kvp in defCmd)
            {
                if (!CommandModeKeys.ContainsKey(kvp.Key))
                {
                    CommandModeKeys[kvp.Key] = kvp.Value;
                }
            }

            // Guarantee Tab (0x09) is never used for NextSeparatedOverlay; migrate to J (0x4A)
            if (CommandModeKeys.TryGetValue(ShortcutAction.NextSeparatedOverlay, out var switchVk) && switchVk == ShortcutCommandMap.VK_TAB)
            {
                CommandModeKeys[ShortcutAction.NextSeparatedOverlay] = ShortcutCommandMap.VK_KEY_J;
            }

            NoteCommandModeKeys ??= DefaultNoteCommandModeKeys();
            var defNote = DefaultNoteCommandModeKeys();
            foreach (var kvp in defNote)
            {
                if (!NoteCommandModeKeys.ContainsKey(kvp.Key))
                {
                    NoteCommandModeKeys[kvp.Key] = kvp.Value;
                }
            }
        }

        public static bool ValidateCommandModeKeys(IReadOnlyDictionary<ShortcutAction, uint> keys, out string? errorMessage)
        {
            var seen = new Dictionary<uint, ShortcutAction>();
            foreach (var (action, vk) in keys)
            {
                if (vk == 0) continue;
                if (vk == ShortcutCommandMap.VK_ESCAPE)
                {
                    errorMessage = "Key 'Escape' is reserved for canceling command mode.";
                    return false;
                }
                if (seen.TryGetValue(vk, out var otherAction))
                {
                    errorMessage = $"Key '{Shortcut.FormatKeyName(vk)}' is assigned to both '{FormatActionName(otherAction)}' and '{FormatActionName(action)}'. Duplicate keys are not allowed. Each task must have a unique command key.";
                    return false;
                }
                seen[vk] = action;
            }
            errorMessage = null;
            return true;
        }

        public static bool ValidateNoteCommandModeKeys(IReadOnlyDictionary<NoteCommandAction, uint> keys, out string? errorMessage)
        {
            var seen = new Dictionary<uint, NoteCommandAction>();
            foreach (var (action, vk) in keys)
            {
                if (vk == 0) continue;
                if (vk == ShortcutCommandMap.VK_ESCAPE)
                {
                    errorMessage = "Key 'Escape' is reserved for canceling command mode.";
                    return false;
                }
                if (seen.TryGetValue(vk, out var otherAction))
                {
                    errorMessage = $"Key '{Shortcut.FormatKeyName(vk)}' is assigned to both '{FormatNoteActionName(otherAction)}' and '{FormatNoteActionName(action)}'. Duplicate keys are not allowed. Each task must have a unique command key.";
                    return false;
                }
                seen[vk] = action;
            }
            errorMessage = null;
            return true;
        }

        public static string FormatActionName(ShortcutAction action) => action switch
        {
            ShortcutAction.StartStop => "Start / Stop active timer",
            ShortcutAction.Reset => "Reset active timer",
            ShortcutAction.ToggleOverlay => "Show / Hide active timer overlay",
            ShortcutAction.Lap => "Record a lap",
            ShortcutAction.ToggleClock => "Toggle Clock mode",
            ShortcutAction.NewTimer => "Create new timer",
            ShortcutAction.NextTimer => "Select next timer",
            ShortcutAction.CloseTimer => "Close active timer",
            ShortcutAction.RenameTimer => "Select / Change project",
            ShortcutAction.OpenDashboard => "Open project dashboard",
            ShortcutAction.OpenController => "Open stopwatch controller",
            ShortcutAction.EditTimer => "Edit active timer",
            ShortcutAction.UndoTimerEdit => "Undo timer edit",
            ShortcutAction.AddRecord => "Add completed record",
            ShortcutAction.SyncActivityWatch => "Sync ActivityWatch log",
            ShortcutAction.PeriodicReview => "Open periodic review",
            ShortcutAction.SeparateOverlay => "Separate overlay",
            ShortcutAction.MergeOverlay => "Merge overlay",
            ShortcutAction.NextSeparatedOverlay => "Switch focus between overlays",
            ShortcutAction.ControlDesktopPet => "Control Luffy",
            _ => action.ToString()
        };

        public static string FormatNoteActionName(NoteCommandAction action) => action switch
        {
            NoteCommandAction.AddTodo => "Add Todo item",
            NoteCommandAction.AddNote => "Add Quick Note",
            NoteCommandAction.AddReminder => "Add Reminder",
            NoteCommandAction.ViewNotes => "View Notes",
            _ => action.ToString()
        };

        public void NormalizeForRuntime()
        {
            bool isLegacy = ShortcutSchemaVersion < 2 || !Shortcuts.ContainsKey(ShortcutAction.CommandLeader);
            if (isLegacy)
            {
                LeaderShortcut ??= DefaultLeaderShortcut();
                if (LeaderShortcut.VirtualKey == 0 && LeaderShortcut.Modifiers == 0)
                {
                    LeaderShortcut = DefaultLeaderShortcut();
                }

                Shortcuts.Remove(ShortcutAction.NewTimer);
                Shortcuts.Remove(ShortcutAction.NextTimer);
                Shortcuts.Remove(ShortcutAction.CloseTimer);
                Shortcuts.Remove(ShortcutAction.StartStop);
                Shortcuts.Remove(ShortcutAction.Reset);
                Shortcuts.Remove(ShortcutAction.ToggleOverlay);
                Shortcuts.Remove(ShortcutAction.Lap);
                Shortcuts.Remove(ShortcutAction.ToggleClock);
                Shortcuts.Remove(ShortcutAction.RenameTimer);
                Shortcuts.Remove(ShortcutAction.OpenDashboard);
                Shortcuts.Remove(ShortcutAction.ToggleCombinedOverlay);

                Shortcuts[ShortcutAction.CommandLeader] = LeaderShortcut;
                ShortcutSchemaVersion = 2;
            }
            LeaderShortcut ??= Shortcuts.TryGetValue(ShortcutAction.CommandLeader, out var s) ? s : DefaultLeaderShortcut();
            Shortcuts[ShortcutAction.CommandLeader] = LeaderShortcut;

            NoteLeaderShortcut ??= Shortcuts.TryGetValue(ShortcutAction.NoteCommandLeader, out var ns) ? ns : DefaultNoteLeaderShortcut();
            Shortcuts[ShortcutAction.NoteCommandLeader] = NoteLeaderShortcut;

            if (!Shortcuts.ContainsKey(ShortcutAction.ShowActiveOverlay))
            {
                var def = DefaultShowActiveOverlayShortcut();
                bool collides = Shortcuts.Values.Any(s => s != null && s.VirtualKey != 0 && s.VirtualKey == def.VirtualKey && s.Modifiers == def.Modifiers);
                Shortcuts[ShortcutAction.ShowActiveOverlay] = collides ? new Shortcut(0, 0) : def;
            }

            if (!Shortcuts.ContainsKey(ShortcutAction.OpenController))
            {
                var def = DefaultOpenControllerShortcut();
                bool collides = Shortcuts.Values.Any(s => s != null && s.VirtualKey != 0 && s.VirtualKey == def.VirtualKey && s.Modifiers == def.Modifiers);
                Shortcuts[ShortcutAction.OpenController] = collides ? new Shortcut(0, 0) : def;
            }

            EnsureCommandModeKeys();

            NotesSubfolder = string.IsNullOrWhiteSpace(NotesSubfolder) ? "Notes" : NotesSubfolder.Trim();
            HabiticaUserId = HabiticaUserId?.Trim() ?? "";
            HabiticaClientId = HabiticaClientId?.Trim() ?? "";

            ThemeMode = AppThemeCatalog.Normalize(ThemeMode);
            NikaBackground = NikaThemeCatalog.NormalizeBackground(NikaBackground);
            NikaTypography = NikaThemeCatalog.NormalizeTypography(NikaTypography);
            NikaSidebarArtwork = NikaThemeCatalog.NormalizeArtwork(NikaSidebarArtwork);
            ControllerLargeClockDigits = NikaThemeCatalog.NormalizeLargeClockDigits(ControllerLargeClockDigits);
            TodoAppearance ??= new();
            TodoAppearance.Normalize();
            StopwatchAppearance ??= new();
            StopwatchAppearance.Normalize();
            UiScalePercent = AppUiScale.Normalize(UiScalePercent);
            Typography ??= new();
            Typography.Normalize();
            OverlayTheme = OverlayThemeCatalog.Normalize(OverlayTheme);
            TextColor = NormalizeChoice(
                TextColor,
                "White",
                "Theme default", "White", "Charcoal", "Yellow", "Cyan", "Lime", "Orange", "Red", "Magenta");
            BorderColor = NormalizeChoice(
                BorderColor,
                "Black",
                "Black", "White", "Dark Gray", "Red", "Blue");
            FontFamily = NormalizeChoice(
                FontFamily,
                "Consolas",
                "Consolas", "Cascadia Mono", "Segoe UI", "Arial", "Courier New", "Lucida Console");
            Position = NormalizeChoice(
                Position,
                "Top Center",
                "Top Left", "Top Center", "Top Right", "Bottom Left", "Bottom Center", "Bottom Right", "Custom");
            TimeFormat = Math.Clamp(TimeFormat, 0, 4);
            TextSize = NormalizeRange(TextSize, 16, 120, 48);
            BorderWidth = NormalizeRange(BorderWidth, 1, 5, 2);
            BackgroundOpacity = NormalizeRange(BackgroundOpacity, 0, 100, 50);
            OpaqueOverlayParts &= NavigatorOpaqueParts.All;
            ScreenIndex = Math.Clamp(ScreenIndex, -1, 64);
            if (!double.IsFinite(CustomLeft) || !double.IsFinite(CustomTop))
            {
                HasCustomPosition = false;
                CustomLeft = 0;
                CustomTop = 0;
            }
            Mode = Math.Clamp(Mode, 0, 3);
            CommandChainingTimeoutSeconds = NormalizeRange(
                CommandChainingTimeoutSeconds,
                MinimumCommandChainingTimeoutSeconds,
                MaximumCommandChainingTimeoutSeconds,
                DefaultCommandChainingTimeoutSeconds);
            ObsidianExportFileName = string.IsNullOrWhiteSpace(ObsidianExportFileName)
                ? "Stopwatch Log.md"
                : ObsidianExportFileName.Trim();
            ObsidianVaultFolder = (ObsidianVaultFolder ?? "").Trim();
            TelegramBotToken = (TelegramBotToken ?? "").Trim();
            TelegramChatId = (TelegramChatId ?? "").Trim();
            TelegramNotesTopicId = (TelegramNotesTopicId ?? "").Trim();
            TelegramTodosTopicId = (TelegramTodosTopicId ?? "").Trim();
            TelegramRemindersTopicId = (TelegramRemindersTopicId ?? "").Trim();
            ActivityWatchServerUrl = ActivityWatch.ActivityWatchClient.NormalizeBaseUrl(ActivityWatchServerUrl);
            ActivityWatchExportFileName = string.IsNullOrWhiteSpace(ActivityWatchExportFileName)
                ? "ActivityWatch Log.md"
                : ActivityWatchExportFileName.Trim();
            ActivityWatchMinDurationSeconds = (int)NormalizeRange(ActivityWatchMinDurationSeconds, 1, 3600, 15);
            CloseAction = CloseActionChoice.Normalize(CloseAction);

            if (DefaultIdleStopTimeoutMinutes < 1)
                DefaultIdleStopTimeoutMinutes = 5;
            else if (DefaultIdleStopTimeoutMinutes > 1440)
                DefaultIdleStopTimeoutMinutes = 1440;

            ProjectIdleRules ??= new Dictionary<string, ProjectIdleRule>(StringComparer.OrdinalIgnoreCase);
            if (ProjectIdleRules.Comparer != StringComparer.OrdinalIgnoreCase)
            {
                ProjectIdleRules = new Dictionary<string, ProjectIdleRule>(ProjectIdleRules, StringComparer.OrdinalIgnoreCase);
            }
            foreach (var rule in ProjectIdleRules.Values)
            {
                if (rule.IdleMinutes < 1) rule.IdleMinutes = 5;
                else if (rule.IdleMinutes > 1440) rule.IdleMinutes = 1440;
            }

            if (FocusDistractionThresholdMinutes < 1)
                FocusDistractionThresholdMinutes = 5;
            else if (FocusDistractionThresholdMinutes > 1440)
                FocusDistractionThresholdMinutes = 1440;

            if (FocusMinimumPauseSeconds < 1)
                FocusMinimumPauseSeconds = 10;
            else if (FocusMinimumPauseSeconds > 3600)
                FocusMinimumPauseSeconds = 3600;

            if (FocusPromptTimeoutSeconds < 3)
                FocusPromptTimeoutSeconds = 12;
            else if (FocusPromptTimeoutSeconds > 120)
                FocusPromptTimeoutSeconds = 120;

            FocusLogFileName = string.IsNullOrWhiteSpace(FocusLogFileName)
                ? "Focus Log.md"
                : FocusLogFileName.Trim();

            MinimumIntervalSeconds = Math.Clamp(MinimumIntervalSeconds, 0, 3600);
            if (MaxContinuousTimerHours <= 0) MaxContinuousTimerHours = 8.0;
            else if (MaxContinuousTimerHours > 24.0) MaxContinuousTimerHours = 24.0;
            if (MaxTrackedPauseMinutes < 1) MaxTrackedPauseMinutes = 120;
            else if (MaxTrackedPauseMinutes > 1440) MaxTrackedPauseMinutes = 1440;
            if (MaxResumePauseMinutes < 1) MaxResumePauseMinutes = 30;
            else if (MaxResumePauseMinutes > 1440) MaxResumePauseMinutes = 1440;

            if (BackgroundTimerReminderIntervalMinutes < 0.1) BackgroundTimerReminderIntervalMinutes = 3.0;
            else if (BackgroundTimerReminderIntervalMinutes > 1440.0) BackgroundTimerReminderIntervalMinutes = 1440.0;

            if (BackgroundTimerAcknowledgedIntervalMinutes < 1.0) BackgroundTimerAcknowledgedIntervalMinutes = 30.0;
            else if (BackgroundTimerAcknowledgedIntervalMinutes > 1440.0) BackgroundTimerAcknowledgedIntervalMinutes = 1440.0;

            if (BackgroundTimerReminderDurationSeconds < 5.0) BackgroundTimerReminderDurationSeconds = 30.0;
            else if (BackgroundTimerReminderDurationSeconds > 600.0) BackgroundTimerReminderDurationSeconds = 600.0;

            if (BackgroundTimerMaxRemindersBeforeStop < 1) BackgroundTimerMaxRemindersBeforeStop = 3;
            else if (BackgroundTimerMaxRemindersBeforeStop > 20) BackgroundTimerMaxRemindersBeforeStop = 20;

            if (PeriodicReviewIntervalMinutes < 1)
                PeriodicReviewIntervalMinutes = 1;
            else if (PeriodicReviewIntervalMinutes > 1440)
                PeriodicReviewIntervalMinutes = 1440;

            if (PeriodicReviewSnoozeMinutes < 1)
                PeriodicReviewSnoozeMinutes = 1;
            else if (PeriodicReviewSnoozeMinutes > 1440)
                PeriodicReviewSnoozeMinutes = 1440;

            if (PeriodicReviewAutoDismissSeconds < 1)
                PeriodicReviewAutoDismissSeconds = 1;
            else if (PeriodicReviewAutoDismissSeconds > 120)
                PeriodicReviewAutoDismissSeconds = 120;

            if (PeriodicReviewMinDurationSeconds < 0)
                PeriodicReviewMinDurationSeconds = 0;
            else if (PeriodicReviewMinDurationSeconds > 3600)
                PeriodicReviewMinDurationSeconds = 3600;

            PeriodicReviewMinActivityPercent = double.IsFinite(PeriodicReviewMinActivityPercent)
                ? Math.Clamp(PeriodicReviewMinActivityPercent, 0.0, 50.0) : 3.0;
            PeriodicReviewFixedCollisionBehavior = string.Equals(PeriodicReviewFixedCollisionBehavior, "StopAtFixed", StringComparison.OrdinalIgnoreCase)
                ? "StopAtFixed"
                : "CutAndContinue";

            MoodLogFileName = string.IsNullOrWhiteSpace(MoodLogFileName)
                ? "Mood Log.md"
                : MoodLogFileName.Trim();

            DefaultMoodScore = Math.Clamp(Math.Round(DefaultMoodScore, 1), 1.0, 10.0);

            if (MoodPresetKeywords == null || MoodPresetKeywords.Count == 0)
            {
                MoodPresetKeywords =
                [
                    "Anxious", "Depressed", "Sad", "Happy", "Thrilled",
                    "Calm", "Focused", "Tired", "Frustrated", "Motivated",
                    "Bored", "Overwhelmed", "Energetic", "Peaceful", "Distracted"
                ];
            }

            ProjectCategories = GetNormalizedProjectCategories();
        }

        public List<string> GetNormalizedProjectCategories()
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Always ensure all default system presets are included first
            foreach (var preset in DefaultProjectCategories)
            {
                if (!string.IsNullOrWhiteSpace(preset))
                {
                    var trimmed = preset.Trim();
                    if (seen.Add(trimmed))
                        list.Add(trimmed);
                }
            }

            // Include any custom categories configured in settings
            if (ProjectCategories != null)
            {
                foreach (var c in ProjectCategories)
                {
                    if (!string.IsNullOrWhiteSpace(c))
                    {
                        var trimmed = c.Trim();
                        if (seen.Add(trimmed))
                            list.Add(trimmed);
                    }
                }
            }

            return list;
        }

        public static string NormalizeProjectCategory(string? category)
        {
            if (string.IsNullOrWhiteSpace(category))
                return "Work";
            return category.Trim();
        }

        public bool AddProjectCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category))
                return false;
            string trimmed = category.Trim();
            ProjectCategories ??= new(DefaultProjectCategories);
            if (ProjectCategories.Any(c => string.Equals(c?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)))
                return false;
            ProjectCategories.Add(trimmed);
            return true;
        }

        private static string NormalizeChoice(
            string? value,
            string fallback,
            params string[] choices)
            => choices.FirstOrDefault(choice =>
                   choice.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? fallback;

        private static double NormalizeRange(
            double value,
            double minimum,
            double maximum,
            double fallback)
            => double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
    }

    public static class SettingsStore
    {
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
        private static readonly object UnavailablePathsGate = new();
        private static readonly HashSet<string> UnavailablePrimaryPaths =
            new(StringComparer.OrdinalIgnoreCase);

        private enum FileReadResult
        {
            Missing,
            Success,
            Corrupt,
            Unavailable
        }

        public static string SettingsPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "StopwatchOverlay",
            "settings.json");

        public static AppSettings Load() => Load(SettingsPath);

        public static AppSettings Load(string path)
        {
            FileReadResult primaryResult = TryLoadFile(
                path,
                out AppSettings? primary,
                out Exception? primaryError);
            if (primaryResult == FileReadResult.Success)
            {
                ClearUnavailable(path);
                return primary!;
            }

            string backupPath = path + ".bak";
            if (primaryError != null)
                CrashLogger.LogRecoverable(primaryError, "SettingsLoadPrimary");

            // A sharing violation, denied access, or other transient read problem
            // is not evidence of corrupt data. A backup may keep this run usable,
            // but never replace or later overwrite the potentially newer primary.
            if (primaryResult == FileReadResult.Unavailable)
            {
                ProtectUnavailable(path);
                if (TryLoadFile(backupPath, out AppSettings? unavailableBackup, out Exception? backupReadError)
                    == FileReadResult.Success)
                {
                    return unavailableBackup!;
                }

                if (backupReadError != null)
                    CrashLogger.LogRecoverable(backupReadError, "SettingsLoadBackup");
                return CreateDefaults();
            }

            if (primaryResult == FileReadResult.Corrupt)
                PreserveUnreadablePrimary(path);

            FileReadResult backupResult = TryLoadFile(
                backupPath,
                out AppSettings? backup,
                out Exception? backupError);
            if (backupResult == FileReadResult.Success)
            {
                try
                {
                    File.Copy(backupPath, path, overwrite: true);
                }
                catch (Exception exception) when (exception is
                    IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    CrashLogger.LogRecoverable(exception, "SettingsPrimaryRepair");
                }
                ClearUnavailable(path);
                return backup!;
            }

            if (backupError != null)
                CrashLogger.LogRecoverable(backupError, "SettingsLoadBackup");
            if (backupResult == FileReadResult.Unavailable)
                ProtectUnavailable(path);

            return CreateDefaults();
        }

        private static AppSettings CreateDefaults()
        {
            var fresh = new AppSettings
            {
                ShortcutSchemaVersion = 2,
                Shortcuts = AppSettings.DefaultShortcuts()
            };
            fresh.NormalizeForRuntime();
            AppBackgroundCatalog.NormalizeSettings(fresh);
            return fresh;
        }

        private static FileReadResult TryLoadFile(
            string path,
            out AppSettings? settings,
            out Exception? error)
        {
            settings = null;
            error = null;
            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (Exception exception) when (exception is
                FileNotFoundException or DirectoryNotFoundException)
            {
                return FileReadResult.Missing;
            }
            catch (Exception exception) when (exception is
                IOException or UnauthorizedAccessException or NotSupportedException)
            {
                error = exception;
                return FileReadResult.Unavailable;
            }

            try
            {
                settings = JsonSerializer.Deserialize<AppSettings>(json, Options);
                if (settings == null)
                    throw new JsonException("The settings document did not contain an object.");
                using var document = JsonDocument.Parse(json);
                StopwatchAppearanceMigration.Apply(settings, document.RootElement);
                settings.EnsureAllActions();
                settings.NormalizeForRuntime();
                AppBackgroundCatalog.NormalizeSettings(settings);
                return FileReadResult.Success;
            }
            catch (Exception exception) when (exception is
                JsonException or NotSupportedException or ArgumentException)
            {
                error = exception;
                settings = null;
                return FileReadResult.Corrupt;
            }
        }

        private static void PreserveUnreadablePrimary(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return;

                string preservedPath = path + ".corrupt-" +
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff");
                File.Copy(path, preservedPath, overwrite: false);
                RetainPreservedCorruptFiles(path, retainedCount: 3);
            }
            catch (Exception exception) when (exception is
                IOException or UnauthorizedAccessException or NotSupportedException)
            {
                CrashLogger.LogRecoverable(exception, "SettingsCorruptPreservation");
            }
        }

        private static void RetainPreservedCorruptFiles(string path, int retainedCount)
        {
            string? directory = Path.GetDirectoryName(path);
            string leafName = Path.GetFileName(path);
            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(leafName))
                return;

            foreach (FileInfo obsolete in new DirectoryInfo(directory)
                         .GetFiles(leafName + ".corrupt-*", SearchOption.TopDirectoryOnly)
                         .OrderByDescending(file => file.LastWriteTimeUtc)
                         .ThenByDescending(file => file.Name, StringComparer.Ordinal)
                         .Skip(Math.Max(1, retainedCount)))
            {
                try
                {
                    obsolete.Delete();
                }
                catch (Exception exception) when (exception is
                    IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    CrashLogger.LogRecoverable(exception, "SettingsCorruptRetention");
                }
            }
        }

        private static bool TryNormalizeStorePath(string path, out string normalizedPath)
        {
            try
            {
                normalizedPath = Path.GetFullPath(path);
                return true;
            }
            catch (Exception exception) when (exception is
                ArgumentException or NotSupportedException or PathTooLongException)
            {
                normalizedPath = string.Empty;
                return false;
            }
        }

        private static void ProtectUnavailable(string path)
        {
            if (!TryNormalizeStorePath(path, out string normalizedPath))
                return;
            lock (UnavailablePathsGate)
                UnavailablePrimaryPaths.Add(normalizedPath);
        }

        private static void ClearUnavailable(string path)
        {
            if (!TryNormalizeStorePath(path, out string normalizedPath))
                return;
            lock (UnavailablePathsGate)
                UnavailablePrimaryPaths.Remove(normalizedPath);
        }

        internal static bool IsWriteProtected(string path)
        {
            if (!TryNormalizeStorePath(path, out string normalizedPath))
                return false;
            lock (UnavailablePathsGate)
                return UnavailablePrimaryPaths.Contains(normalizedPath);
        }

        public static bool Save(AppSettings settings) => Save(settings, SettingsPath);

        public static bool Save(AppSettings settings, string path)
        {
            if (IsWriteProtected(path))
                return false;

            string? temporaryPath = null;
            bool saved = false;
            try
            {
                settings.EnsureAllActions();
                settings.NormalizeForRuntime();
                AppBackgroundCatalog.NormalizeSettings(settings);

                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                temporaryPath = path + ".tmp." + Guid.NewGuid().ToString("N");
                byte[] json = JsonSerializer.SerializeToUtf8Bytes(settings, Options);
                using (var stream = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    4096,
                    FileOptions.WriteThrough))
                {
                    stream.Write(json);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(
                            temporaryPath,
                            path,
                            path + ".bak",
                            ignoreMetadataErrors: true);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        File.Move(temporaryPath, path, overwrite: true);
                    }
                }
                else
                {
                    File.Move(temporaryPath, path);
                }

                temporaryPath = null;
                saved = true;
                ClearUnavailable(path);
            }
            catch (Exception exception) when (exception is
                IOException or UnauthorizedAccessException or NotSupportedException
                or ArgumentException or JsonException)
            {
                CrashLogger.LogRecoverable(exception, "SettingsSave");
            }
            finally
            {
                if (!string.IsNullOrEmpty(temporaryPath))
                {
                    try { File.Delete(temporaryPath); }
                    catch { }
                }
            }

            return saved;
        }
    }
}
