using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
            if (_toolsPopup.IsOpen && !Tools.IsPointerOver) DelayTools(450);
        };
        _hoverDelay.Tick += (_, _) =>
        {
            _hoverDelay.Stop();
            if (surface.IsPointerOver && !_toolsPopup.IsOpen) ShowTools();
            else if (!surface.IsPointerOver && !Tools.IsPointerOver && !Tools.HasOpenTodoMenu) HideTools();
        };
        _toolsPopup.Opened += (_, _) => ApplyToolCaptureAffinity();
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
            if (_toolsPopup.IsLightDismissEnabled)
            {
                _hoverDelay.Stop();
                _toolsPopup.IsLightDismissEnabled = false;
            }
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
        if (_toolsPopup.IsLightDismissEnabled) return;
        _hoverDelay.Stop();
        _hoverDelay.Interval = TimeSpan.FromMilliseconds(ms);
        _hoverDelay.Start();
    }

    private void ShowTools()
    {
        if (!CanShowTools) return;
        ToolsOpened?.Invoke();
        RefreshTools?.Invoke();
        _toolsPopup.IsOpen = true;
        _toolRefresh.Start();
    }

    private bool CanShowTools => IsVisible && _movement == null && _dragPress == null && !_dragMoved && ContextMenu?.IsOpen != true;

    internal void ToggleToolPanelFromShortcut(PetToolPanel panel)
    {
        if (_toolsPopup.IsOpen && _toolsPopup.IsLightDismissEnabled && Tools.IsShowing(panel))
        {
            HideTools();
            return;
        }

        StopKeyboardControl();
        ContextMenu?.Close();
        if (!CanShowTools) return;
        if (!_toolsPopup.IsLightDismissEnabled)
        {
            // Light dismissal must be set before opening the popup.
            HideTools();
            _toolsPopup.IsLightDismissEnabled = true;
        }
        Tools.ShowPanel(panel);
        if (!_toolsPopup.IsOpen) ShowTools();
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
    }

    private void ApplyToolCaptureAffinity()
    {
        if (_toolsPopup.IsOpen && TopLevel.GetTopLevel(Tools)?.TryGetPlatformHandle()?.Handle is { } handle)
            PlatformServices.WindowOverlay.SetCaptureAffinity(handle, _hideToolsFromCapture);
    }
}
