using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using StopwatchOverlay.Desktop.Platform;
using StopwatchOverlay.Platform;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow
{
    [Flags]
    private enum MovementKey { None = 0, Left = 1, Right = 2, Up = 4, Down = 8, Exit = 16, Punch = 32 }

    private readonly DispatcherTimer _movementTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly TranslateTransform _movementOffset = new();
    private readonly Border _controlIndicator = new()
    {
        IsVisible = false,
        IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        CornerRadius = new CornerRadius(3),
        Margin = new Thickness(2),
        Padding = new Thickness(3, 0),
        Background = new SolidColorBrush(Color.FromRgb(35, 29, 22)),
        Child = new TextBlock { Text = "Esc", Foreground = Brushes.White, FontSize = 10 },
    };

    private volatile bool _useWasd;
    private Screen? _keyboardScreen;
    private SharpHookHotKeyService? _petKeyService;
    private WindowsPetClickObserver? _windowsClicks;
    private SharpHookHotKeyService? _x11ClickService;
    private EventHandler<SharpHook.MouseHookEventArgs>? _x11Pressed;
    private Func<uint, bool, bool>? _petKeyCapture;
    private int _controlVersion;
    private long _lastMove;
    private PixelVector _clientOffset;
    private int _clientSide;
    private MovementKey _heldKeys, _pressedKeys;
    private DesktopPetMovement? _movement;
    private string? _movementClip;
    private WindowsPetPlatforms? _desktopPlatforms;
    private DesktopPetScreenEdges? _screenEdges;
    private WaylandPetPixels? _sharedMonitor;
    private CancellationTokenSource? _monitorRequest;
    private readonly List<DesktopPetPlatform> _movementLedges = [];
    private int _footAnchor;
    private DesktopPetMovement.LedgePose[] _ledgePoses = [];
    private double[] _skidFrameEnds = [];
    private double[] _tumbleFrameEnds = [];
    private readonly Dictionary<PixelRect, int> _soleRows = [];
    private bool _feetAligned, _savedFeetAligned;

    internal bool IsKeyboardControlled => _keyboardScreen != null;
    internal bool IsChoosingLedgeMonitor => _monitorRequest != null;
    internal static bool UsesWayland => OperatingSystem.IsLinux() &&
        (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) ||
         string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase));
    internal event Action? KeyboardControlStarting;

    private void InitializeKeyboardControl(Grid surface, SpritePack pack)
    {
        _footAnchor = pack.Anchor is [_, var y] ? y : (int)Math.Round(pack.FrameSize[1] * .88);
        if (_animations.TryGetValue("control_grab_right", out var grab) &&
            _animations.TryGetValue("control_grab_left", out var leftGrab) &&
            leftGrab.Frames.Length == grab.Frames.Length &&
            grab.Frames.All(frame => frame.LedgeAnchor is [_, _] && frame.DurationMs >= 50))
        {
            _ledgePoses = grab.Frames.Select(frame => new DesktopPetMovement.LedgePose(
                new Point(frame.LedgeAnchor![0] / (double)pack.FrameSize[0], frame.LedgeAnchor[1] / (double)pack.FrameSize[1]),
                frame.DurationMs / 1000d)).ToArray();
        }
        _skidFrameEnds = SharedFrameEnds(2, "control_skid_near_left", "control_skid_far_left", "control_skid_near_right", "control_skid_far_right");
        _tumbleFrameEnds = SharedFrameEnds(4, "control_tumble_left", "control_tumble_right");
        surface.Children.Add(_controlIndicator);
        _movementTimer.Tick += (_, _) => StepKeyboardControl();
        Deactivated += OnPetControlDeactivated;
    }

    private double[] SharedFrameEnds(int minimumFrames, params string[] names)
    {
        if (!_animations.TryGetValue(names[0], out var first)) return [];
        var durations = first.Frames.Select(frame => frame.DurationMs).ToArray();
        if (durations.Length < minimumFrames || durations.Any(ms => ms < 50) ||
            !names.All(name => _animations.TryGetValue(name, out var clip) &&
                clip.Frames.Select(frame => frame.DurationMs).SequenceEqual(durations))) return [];
        double elapsed = 0;
        return durations.Select(ms => elapsed += ms / 1000d).ToArray();
    }

    private void OnPetControlDeactivated(object? sender, EventArgs e)
    {
        // The portal itself takes focus before keyboard control starts.
        if (IsKeyboardControlled && _petKeyService == null) StopKeyboardControl();
    }

    internal void SetKeyboardLayout(bool useWasd)
    {
        if (_useWasd == useWasd) return;
        _useWasd = useWasd;
        _heldKeys = _pressedKeys = MovementKey.None;
    }

    internal async Task ControlWithDesktopLedgesAsync()
    {
        if (!UsesWayland || !IsVisible || IsKeyboardControlled || IsChoosingLedgeMonitor ||
            (Screens.ScreenFromVisual(this) ?? Screens.Primary) is not { } screen) return;

        using var request = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        _monitorRequest = request;
        WaylandPetPixels? monitor = null;
        try
        {
            var handle = TryGetPlatformHandle();
            string parent = handle?.HandleDescriptor == "XID" ? $"x11:{handle.Handle:x}" : "";
            monitor = new WaylandPetPixels(screen.Bounds, screen.Scaling, parent);
            await monitor.WaitForMonitorAsync(request.Token);
            if (request.IsCancellationRequested || !IsVisible || IsKeyboardControlled) return;
            if ((Screens.ScreenFromVisual(this) ?? Screens.Primary)?.Bounds != screen.Bounds)
                throw new IOException("Luffy moved to a different monitor. Try sharing again.");
            _monitorRequest = null;
            ToggleKeyboardControlCore();
            if (!IsKeyboardControlled) return;
            _sharedMonitor = monitor;
            _screenEdges = new DesktopPetScreenEdges(monitor.Read);
            monitor = null;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            monitor?.Dispose();
            monitor = null;
            if (!request.IsCancellationRequested && IsVisible)
                await ConfirmationDialogWindow.ShowAsync(this, "Desktop ledges unavailable",
                    "Could not share the monitor", ex.Message, "OK");
        }
        finally
        {
            monitor?.Dispose();
            if (ReferenceEquals(_monitorRequest, request)) _monitorRequest = null;
        }
    }

    internal void ToggleKeyboardControl()
    {
        if (UsesWayland && !IsKeyboardControlled)
        {
            _ = ControlWithDesktopLedgesAsync();
            return;
        }
        ToggleKeyboardControlCore();
    }

    internal void ToggleKeyboardControlCore()
    {
        _monitorRequest?.Cancel();
        if (IsKeyboardControlled)
        {
            StopKeyboardControl();
            return;
        }

        if (!IsVisible || _nativeDragOrigin.HasValue || _dragPress != null) return;
        _keyboardScreen = Screens.ScreenFromVisual(this) ?? Screens.Primary;
        if (_keyboardScreen == null) return;
        KeyboardControlStarting?.Invoke();
        HideTools();
        WakePet();
        if (IsPunching) Play(RestingLoop);
        UpdateGlance(null);
        _controlIndicator.IsVisible = true;
        AutomationProperties.SetName(this, "Luffy keyboard control, Space to punch, Escape to stop");
        RefreshLookTimer();

        int version = ++_controlVersion;
        if (OperatingSystem.IsWindows())
        {
            _desktopPlatforms = new WindowsPetPlatforms();
            _screenEdges = new DesktopPetScreenEdges(WindowsPetPixels.Read);
            if (TryGetPlatformHandle()?.Handle is { } hwnd)
            {
                try
                {
                    _windowsClicks = new WindowsPetClickObserver(hwnd, () =>
                    {
                        // Release the keys before the target handles the click or starts receiving typing.
                        if (_petKeyCapture is { } capture) _petKeyService?.ReleasePetKeys(capture);
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (_controlVersion == version) StopKeyboardControl();
                        }, DispatcherPriority.Input);
                    });
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    CrashLogger.LogRecoverable(ex, "Luffy outside click");
                }
            }
            if (_windowsClicks != null && PlatformServices.HotKey is SharpHookHotKeyService service)
            {
                Func<uint, bool, bool> capture = (key, down) => QueueMovementKey(version, key, down);
                if (service.TryCapturePetKeys(capture))
                {
                    _petKeyService = service;
                    _petKeyCapture = capture;
                }
            }
        }
        else if (_x11Display != 0 && !UsesWayland)
        {
            _screenEdges = new DesktopPetScreenEdges((region, pixels) => X11PetPixels.Read(_x11Display, _x11Root, region, pixels));
            if (PlatformServices.HotKey is SharpHookHotKeyService x11Service)
            {
                _x11ClickService = x11Service;
                _x11Pressed = (_, e) =>
                {
                    var point = new PixelPoint(e.Data.X, e.Data.Y);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (IsKeyboardControlled && _controlVersion == version &&
                            !new Rect(ClientSize).Contains(this.PointToClient(point))) StopKeyboardControl();
                    }, DispatcherPriority.Input);
                };
                x11Service.DesktopMousePressed += _x11Pressed;
            }
        }

        // The global shortcut portal on Wayland does not deliver held movement keys.
        if (_petKeyService == null)
        {
            Focusable = true;
            Activate();
            Focus();
        }
        _lastMove = Stopwatch.GetTimestamp();
        _movementTimer.Start();
    }

    internal void StopKeyboardControl()
    {
        _monitorRequest?.Cancel();
        if (!IsKeyboardControlled) return;
        _keyboardScreen = null;
        _movementTimer.Stop();
        _windowsClicks?.Dispose();
        _windowsClicks = null;
        if (_x11ClickService != null && _x11Pressed != null) _x11ClickService.DesktopMousePressed -= _x11Pressed;
        _x11ClickService = null;
        _x11Pressed = null;
        if (_petKeyCapture is { } capture) _petKeyService?.ReleasePetKeys(capture);
        _petKeyService = null;
        _petKeyCapture = null;
        _desktopPlatforms = null;
        _screenEdges = null;
        _sharedMonitor?.Dispose();
        _sharedMonitor = null;
        _movementLedges.Clear();
        _heldKeys = _pressedKeys = MovementKey.None;
        _controlIndicator.IsVisible = false;
        Focusable = false;
        AutomationProperties.SetName(this, "Luffy desktop pet");
        RememberPetActivity();
        if (_movement is { } movement)
        {
            _feetAligned = movement.Surface != DesktopPetSurface.Air;
            _movement = null;
            _pendingDrop = movement.Position - _clientOffset;
            RememberDraggedPosition();
            if (!_feetAligned) _sprite.RenderTransform = null;
            _sprite.RenderTransformOrigin = _relativeDragGrip is { } grip
                ? new RelativePoint(grip, RelativeUnit.Relative) : RelativePoint.Center;
            _movementClip = null;
            if (_animationName != Celebration) Play(RestingLoop);
            else if (_feetAligned) AlignVisibleFeet();
        }
        else if (IsPunching) Play(RestingLoop);
        UpdateNativeToolPointer(0);
        RefreshLookTimer();
    }

    private bool QueueMovementKey(int version, uint key, bool down)
    {
        bool wasd = _useWasd;
        var movement = MovementForKey(key, wasd);
        if (movement == MovementKey.None) return false;
        Dispatcher.UIThread.Post(() =>
        {
            if (IsKeyboardControlled && _controlVersion == version && _useWasd == wasd)
                ApplyMovementKey(movement, down);
        }, DispatcherPriority.Input);
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (IsKeyboardControlled && _petKeyService == null && e.KeyModifiers == KeyModifiers.None &&
            ApplyMovementKey(MovementForKey(ShortcutsWindow.KeyToVirtualKey(e.Key), _useWasd), true))
            e.Handled = true;
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (IsKeyboardControlled && _petKeyService == null &&
            ApplyMovementKey(MovementForKey(ShortcutsWindow.KeyToVirtualKey(e.Key), _useWasd), false))
            e.Handled = true;
        base.OnKeyUp(e);
    }

    private static MovementKey MovementForKey(uint key, bool wasd)
    {
        if (key == ShortcutCommandMap.VK_ESCAPE) return MovementKey.Exit;
        return (key, wasd) switch
        {
            (0x20, _) => MovementKey.Punch,
            (0x25, false) or ('A', true) => MovementKey.Left,
            (0x27, false) or ('D', true) => MovementKey.Right,
            (0x26, false) or ('W', true) => MovementKey.Up,
            (0x28, false) or ('S', true) => MovementKey.Down,
            _ => MovementKey.None,
        };
    }

    private bool ApplyMovementKey(MovementKey key, bool down)
    {
        if (key == MovementKey.None) return false;
        if (key == MovementKey.Exit)
        {
            if (down) StopKeyboardControl();
            return true;
        }
        if (down)
        {
            if ((_heldKeys & key) == 0) _pressedKeys |= key;
            _heldKeys |= key;
        }
        else _heldKeys &= ~key;
        return true;
    }

    private void StepKeyboardControl()
    {
        if (_keyboardScreen is not { } screen) return;
        long now = Stopwatch.GetTimestamp();
        double dt = Stopwatch.GetElapsedTime(_lastMove, now).TotalSeconds;
        _lastMove = now;
        var keys = (_heldKeys | _pressedKeys) & ~MovementKey.Punch;
        bool punch = (_pressedKeys & MovementKey.Punch) != 0;
        _pressedKeys &= ~MovementKey.Punch;
        if (punch && !IsPunching && _animationName != Celebration && _movement?.Surface != DesktopPetSurface.Air &&
            !_dragMoved && _dragPress == null)
        {
            var aim = ReadPointer(out bool down, out _);
            if (!down)
            {
                _punchFacing.ScaleX = aim?.X < ClientSize.Width / 2 ? -1 : 1;
                Play("pistol_hit");
            }
        }
        if (IsPunching && _pressedKeys != MovementKey.None) Play(RestingLoop);
        if (IsPunching)
        {
            if (_armWindow != null || _cursorPush != null)
            {
                var point = ReadPointer(out bool down, out var cursor);
                long tick = Environment.TickCount64;
                if (StepCursorPush(point == null ? null : cursor, down, tick) is { } next) MoveCursor(next);
                StepManualPunch(point, down, tick);
            }
            return;
        }
        if (_movement == null)
        {
            if (keys == MovementKey.None) return;
            var origin = this.PointToScreen(default);
            _clientOffset = origin - Position;
            _clientSide = Math.Max(1, this.PointToScreen(new Point(0, ClientSize.Height)).Y - origin.Y);
            _movement = new DesktopPetMovement(screen.WorkingArea, _clientSide, screen.Scaling, origin)
                { LedgePoses = _ledgePoses, SkidFrameEnds = _skidFrameEnds, TumbleFrameEnds = _tumbleFrameEnds };
            AlignVisibleFeet();
            HideTools();
        }

        var position = _movement.Position;
        int side = _clientSide;
        _movementLedges.Clear();
        if (OperatingSystem.IsWindows() && _desktopPlatforms is { } desktop &&
            TryGetPlatformHandle()?.Handle is { } hwnd)
            _movementLedges.AddRange(desktop.Update(screen.WorkingArea, hwnd, position));
        if (_screenEdges != null)
        {
            var painted = _screenEdges.Update(screen.WorkingArea, position, side, screen.Scaling);
            double footX = position.X + side / 2d;
            // Window frames and accessibility bounds can include a few pixels of invisible padding.
            _movementLedges.RemoveAll(native => native.Contains(footX) && painted.Any(edge =>
                edge.Contains(footX) && Math.Abs(edge.Top - native.Top) <= 3 * screen.Scaling));
            _movementLedges.AddRange(painted);
        }
        int horizontal = Axis(keys, MovementKey.Left, MovementKey.Right);
        _movement.Step(dt, horizontal,
            (_pressedKeys & MovementKey.Up) != 0, (_heldKeys & MovementKey.Up) != 0,
            (_pressedKeys & MovementKey.Down) != 0, _movementLedges);
        _pressedKeys = MovementKey.None;
        var target = _movement.Position - _clientOffset;
        if (_movement.Position != position || (!OperatingSystem.IsLinux() && target != Position)) Place(target);
        UpdateMovementPose(_movement);
    }

    private static int Axis(MovementKey keys, MovementKey negative, MovementKey positive) =>
        ((keys & positive) != 0 ? 1 : 0) - ((keys & negative) != 0 ? 1 : 0);

    private void AlignVisibleFeet()
    {
        if (_sprite.Source is not CroppedBitmap frame) return;
        if (_movement?.IsGrabbing == true && _animationName.StartsWith("control_grab_", StringComparison.Ordinal))
        {
            _movementOffset.Y = 0;
            _sprite.RenderTransform = _movementOffset;
            return;
        }
        var cell = frame.SourceRect;
        int sole = _footAnchor;
        // Register planted poses to the actual sole. Airborne and event poses keep their authored lift.
        if (_animationName is Idle or Working or Thinking or "control_land_left" or "control_land_right" or "control_settle" ||
            _animationName.StartsWith("control_skid_", StringComparison.Ordinal) ||
            (_animationName is "control_tumble_left" or "control_tumble_right" && _frameIndex < CurrentClip.Frames.Length - 1) ||
            (_animationName is "control_walk_left" or "control_walk_right" && _frameIndex % 4 != 3) ||
            (_animationName is "control_jump_left" or "control_jump_right" or "control_vertical" or "control_drop" && _frameIndex == 0))
        {
            if (!_soleRows.TryGetValue(cell, out sole))
            {
                sole = MeasureSole(cell);
                _soleRows[cell] = sole;
            }
        }
        _movementOffset.Y = Height * (1 - sole / (double)cell.Height);
        _sprite.RenderTransform = _movementOffset;
    }

    private int MeasureSole(PixelRect cell)
    {
        int top = Math.Clamp(_footAnchor - 6, 0, cell.Height - 1);
        int height = Math.Min(13, cell.Height - top);
        var pixels = GC.AllocateArray<byte>(cell.Width * height * 4, pinned: true);
        _atlas.CopyPixels(new PixelRect(cell.X, cell.Y + top, cell.Width, height),
            Marshal.UnsafeAddrOfPinnedArrayElement(pixels, 0), pixels.Length, cell.Width * 4);
        for (int row = height - 1; row >= 0; row--)
        {
            int solid = 0;
            for (int x = 0; x < cell.Width; x++)
                if (pixels[4 * (row * cell.Width + x) + 3] >= 128 && ++solid == 3)
                    return top + row + 1;
        }
        return _footAnchor;
    }

    private void UpdateMovementPose(DesktopPetMovement movement)
    {
        var (clip, frame) = movement.Pose;
        string? pose = clip?.EndsWith('_') == true ? clip + (movement.FacingRight ? "right" : "left") : clip;
        if (pose != null && !_animations.ContainsKey(pose)) pose = null;
        if (_movementClip != pose)
        {
            _movementClip = pose;
            if (_animationName != Celebration) Play(RestingLoop);
        }
        if (pose == null || _animationName != pose) return;
        int next = Math.Min(frame, CurrentClip.Frames.Length - 1);
        if (next == _frameIndex) return;
        _frameIndex = next;
        PresentFrame();
    }
}
