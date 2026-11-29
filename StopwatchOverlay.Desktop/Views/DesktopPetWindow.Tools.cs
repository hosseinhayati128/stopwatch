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
    private bool _isToolGlance;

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
        surface.Children.Add(_toolsPopup);
        surface.PointerEntered += (_, _) => DelayTools(180);
        surface.PointerExited += (_, _) => DelayTools(450);
        Tools.PointerEntered += (_, _) => _hoverDelay.Stop();
        Tools.PointerExited += (_, _) => DelayTools(450);
        _hoverDelay.Tick += (_, _) =>
        {
            _hoverDelay.Stop();
            if (surface.IsPointerOver && !_toolsPopup.IsOpen) ShowTools();
            else if (!surface.IsPointerOver && !Tools.IsPointerOver) HideTools();
        };
        _toolsPopup.Opened += (_, _) =>
        {
            ApplyToolCaptureAffinity();
            Dispatcher.UIThread.Post(() =>
            {
                if (!_toolsPopup.IsOpen || _animationName != Idle || TopLevel.GetTopLevel(Tools) == null) return;
                bool above = Tools.PointToScreen(default).Y < surface.PointToScreen(default).Y;
                PlayEventReaction(above ? "tools.opened_above" : "tools.opened_below");
                _isToolGlance = _animationName != Idle;
            }, DispatcherPriority.Loaded);
        };
        Tools.LayoutUpdated += (_, _) =>
        {
            if (!_toolsPopup.IsOpen || TopLevel.GetTopLevel(Tools) == null) return;
            // Keep the icon row next to Luffy if the popup flips above him.
            var dock = Tools.PointToScreen(default).Y < surface.PointToScreen(default).Y ? Dock.Bottom : Dock.Top;
            if (DockPanel.GetDock(Tools.ToolRow) != dock) DockPanel.SetDock(Tools.ToolRow, dock);
        };
        _toolsPopup.Closed += (_, _) => { _toolRefresh.Stop(); Tools.Collapse(); };
        _toolRefresh.Tick += (_, _) => RefreshTools?.Invoke();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) HideTools(); };
        Closed += (_, _) => HideTools();
    }

    private bool IsToolInput(object? source) => source is Visual visual &&
        (visual == Tools || Tools.IsVisualAncestorOf(visual));

    private void DelayTools(int ms)
    {
        _hoverDelay.Stop();
        _hoverDelay.Interval = TimeSpan.FromMilliseconds(ms);
        _hoverDelay.Start();
    }

    private void ShowTools()
    {
        if (!IsVisible || _dragPress != null || _dragMoved || ContextMenu?.IsOpen == true) return;
        ToolsOpened?.Invoke();
        RefreshTools?.Invoke();
        _toolsPopup.IsOpen = true;
        _toolRefresh.Start();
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
