using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StopwatchOverlay.Desktop.Platform;
using StopwatchOverlay.Platform;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow
{
    internal PetToolsPanel Tools { get; } = new();
    internal event Action? ToolsOpened;
    internal event Action? RefreshTools;
    private readonly Popup _toolsPopup = new();
    private readonly DispatcherTimer _hoverDelay = new();
    private readonly DispatcherTimer _toolRefresh = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _hideToolsFromCapture;
    private bool _nativePointerOverPet;
    private bool _nativePointerOverTools;
    private bool _toolsOpenedFromShortcut;
    private WindowsPetClickObserver? _toolsOutsideClicks;

    private void InitializeTools(Grid surface)
    {
        _toolsPopup.Child = Tools;
        _toolsPopup.PlacementTarget = surface;
        _toolsPopup.Placement = PlacementMode.AnchorAndGravity;
        _toolsPopup.PlacementAnchor = PopupAnchor.Bottom;
        _toolsPopup.PlacementGravity = PopupGravity.Bottom;
        _toolsPopup.PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.FlipY |
            PopupPositionerConstraintAdjustment.SlideX | PopupPositionerConstraintAdjustment.SlideY;
        _toolsPopup.Topmost = true;
        _toolsPopup.OverlayDismissEventPassThrough = true;
        surface.Children.Add(_toolsPopup);
        surface.PointerEntered += (_, _) => DelayTools(180);
        surface.PointerExited += (_, _) => DelayTools(450);
        Tools.PointerEntered += (_, _) => _hoverDelay.Stop();
        Tools.PointerExited += (_, _) => DelayTools(450);
        Tools.TodoMenuClosed += () =>
        {
            if (_toolsPopup.IsOpen && !Tools.IsPointerOver && !_nativePointerOverTools) DelayTools(450);
        };
        _hoverDelay.Tick += (_, _) =>
        {
            _hoverDelay.Stop();
            bool overPet = surface.IsPointerOver || _nativePointerOverPet;
            bool overTools = Tools.IsPointerOver || _nativePointerOverTools;
            if (overPet && !_toolsPopup.IsOpen) ShowTools();
            else if (!overPet && !overTools && !Tools.HasOpenTodoMenu) HideTools();
        };
        _toolsPopup.Opened += (_, _) =>
        {
            ApplyToolCaptureAffinity();
            ObserveShortcutOutsideClicks();
            _toolRefresh.Start();
        };
        Tools.LayoutUpdated += (_, _) =>
        {
            if (!_toolsPopup.IsOpen || TopLevel.GetTopLevel(Tools) == null) return;
            // Keep the icon row next to Luffy if the popup flips above him.
            var dock = Tools.PointToScreen(default).Y < surface.PointToScreen(default).Y ? Dock.Bottom : Dock.Top;
            if (DockPanel.GetDock(Tools.ToolRow) != dock) DockPanel.SetDock(Tools.ToolRow, dock);
        };
        _toolsPopup.Closed += (_, _) =>
        {
            _toolRefresh.Stop();
            ClearShortcutTools();
            Tools.Collapse();
        };
        _toolRefresh.Tick += (_, _) => RefreshTools?.Invoke();
        KeyDown += OnToolsKeyDown;
        Tools.KeyDown += OnToolsKeyDown;
        Closed += (_, _) => HideTools();
    }

    private bool IsToolInput(object? source) => source is Visual visual &&
        (visual == Tools || Tools.IsVisualAncestorOf(visual));

    private void DelayTools(int ms)
    {
        if (_toolsOpenedFromShortcut) return;
        _hoverDelay.Stop();
        _hoverDelay.Interval = TimeSpan.FromMilliseconds(ms);
        _hoverDelay.Start();
    }

    private void UpdateNativeToolPointer(nint window)
    {
        // The non-activating Windows pet can be under the cursor before a rendered frame receives an Avalonia enter event.
        bool overPet = window != 0 && window == TryGetPlatformHandle()?.Handle;
        bool overTools = !overPet && window != 0 && _toolsPopup.IsOpen && window == TopLevel.GetTopLevel(Tools)?.TryGetPlatformHandle()?.Handle;
        if (overPet == _nativePointerOverPet && overTools == _nativePointerOverTools) return;
        _nativePointerOverPet = overPet;
        _nativePointerOverTools = overTools;
        if (_toolsOpenedFromShortcut) return;
        if (overPet && !_toolsPopup.IsOpen) DelayTools(180);
        else if (overPet || overTools) _hoverDelay.Stop();
        else DelayTools(450);
    }

    private void ShowTools()
    {
        if (!CanShowTools) return;
        ToolsOpened?.Invoke();
        RefreshTools?.Invoke();
        _toolsPopup.IsOpen = true;
    }

    private bool CanShowTools => IsVisible && _movement == null && _dragPress == null && !_dragMoved && ContextMenu?.IsOpen != true;

    internal void ToggleToolPanelFromShortcut(PetToolPanel panel)
    {
        if (_toolsPopup.IsOpen && _toolsOpenedFromShortcut && Tools.IsShowing(panel))
        {
            HideTools();
            return;
        }

        StopKeyboardControl();
        ContextMenu?.Close();
        if (!CanShowTools) return;
        if (!_toolsOpenedFromShortcut && !OperatingSystem.IsWindows())
        {
            // Light dismissal must be set before opening the popup.
            HideTools();
            _toolsPopup.IsLightDismissEnabled = true;
        }
        _hoverDelay.Stop();
        _toolsOpenedFromShortcut = true;
        Tools.ShowPanel(panel);
        if (!_toolsPopup.IsOpen) ShowTools();
        else ObserveShortcutOutsideClicks();
    }

    private void OnToolsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !_toolsPopup.IsOpen || Tools.HasOpenTodoMenu) return;
        HideTools();
        e.Handled = true;
    }

    internal void HideTools()
    {
        _hoverDelay.Stop();
        _toolsPopup.IsOpen = false;
        _toolRefresh.Stop();
        ClearShortcutTools();
    }

    private void ObserveShortcutOutsideClicks()
    {
        // An Avalonia light-dismiss popup also closes when its owner loses activation.
        // The Windows pet does not take focus, so dismiss a shortcut panel on an actual outside press.
        if (!OperatingSystem.IsWindows() || !_toolsOpenedFromShortcut || _toolsOutsideClicks != null ||
            TryGetPlatformHandle()?.Handle is not { } pet ||
            TopLevel.GetTopLevel(Tools)?.TryGetPlatformHandle()?.Handle is not { } popup) return;
        try
        {
            WindowsPetClickObserver? observer = null;
            observer = new WindowsPetClickObserver(pet, () => Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(_toolsOutsideClicks, observer)) HideTools();
            }, DispatcherPriority.Input), popup);
            _toolsOutsideClicks = observer;
        }
        catch (Win32Exception ex)
        {
            CrashLogger.LogRecoverable(ex, "Luffy tool panel outside click");
        }
    }

    private void ClearShortcutTools()
    {
        if (!_toolsOpenedFromShortcut) return;
        _toolsOpenedFromShortcut = false;
        _hoverDelay.Stop();
        _toolsPopup.IsLightDismissEnabled = false;
        _toolsOutsideClicks?.Dispose();
        _toolsOutsideClicks = null;
    }

    private void ApplyToolCaptureAffinity()
    {
        if (_toolsPopup.IsOpen && TopLevel.GetTopLevel(Tools)?.TryGetPlatformHandle()?.Handle is { } handle)
            PlatformServices.WindowOverlay.SetCaptureAffinity(handle, _hideToolsFromCapture);
    }
}
