using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using StopwatchOverlay.Desktop.Platform;
using StopwatchOverlay.Platform;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow : Window
{
    private const string Idle = "idle";
    private const string Working = "working";
    private const string Thinking = "thinking";
    private const string Greet = "greet";
    private const string Celebration = "celebrate";
    private const uint Moving = 0x0216;
    private const uint EnterSizeMove = 0x0231;
    private const uint ExitSizeMove = 0x0232;
    private const uint DpiChanged = 0x02E0;
    private const double DefaultDisplaySide = 96;
    private static readonly Uri AssetRoot = new("avares://StopwatchOverlay.Desktop/Assets/DesktopPet/Luffy/");
    private static readonly JsonSerializerOptions ManifestOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record SpritePack(string SpriteSheet, int[] FrameSize,
        Dictionary<string, SpriteAnimation> Animations, LookFrame[]? LookDirections = null,
        Dictionary<string, string>? EventReactions = null, string? DragAnimation = null,
        int[]? DragAnchor = null, IdleSleep? IdleSleep = null, double DragSwayDegrees = 0,
        int PlaceAfterStillMs = 0, string[]? Greetings = null, Dictionary<string, ActivityRotation>? ActivityRotations = null,
        int[]? Anchor = null, PunchPose[]? PunchPoses = null);
    private sealed record SpriteAnimation(bool Loop, SpriteFrame[] Frames);
    private sealed record SpriteFrame(int X, int Y, int DurationMs, int[]? LedgeAnchor = null, bool Impact = false);
    private sealed record LookFrame(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct MovingRectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private readonly Image _sprite = new() { IsHitTestVisible = false };
    private readonly Bitmap _atlas;
    private readonly Dictionary<string, SpriteAnimation> _animations;
    private readonly Dictionary<string, string> _eventReactions;
    private readonly string[] _greetings;
    private int _nextGreeting;
    private readonly string? _dragAnimation;
    private readonly Point? _relativeDragGrip;
    private readonly Dictionary<SpriteFrame, CroppedBitmap> _frameImages = new();
    private readonly DispatcherTimer _frameTimer = new();
    private readonly DispatcherTimer _positionTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _activityReviewOpen;
    private string _restingAnimation = Idle;
    private string _animationName = Idle;
    private int _frameIndex;
    private int _queuedCelebrations;
    private PixelPoint? _savedPosition;
    private PixelPoint? _pendingDrop;
    private PixelPoint? _nativeDragOrigin;
    private readonly int _placeAfterStillMs;
    private PixelPoint _lastDragPosition;
    private long _lastDragMotion;
    private Point _pressPoint;
    private PointerPressedEventArgs? _dragPress;
    private bool _dragMoved;
    private bool _pinNativeDrag;
    private bool _placing;

    private string RestingLoop
    {
        get
        {
            if (_nativeDragOrigin.HasValue && _dragAnimation is { } held) return held;
            if (_movementClip is { } moving) return moving;
            if (_activityReviewOpen) return Thinking;
            return _restingAnimation == Idle && IsSleeping ? _animationName : _restingAnimation;
        }
    }

    internal event Action<DesktopPetPosition>? PositionDropped;

    private Size DisplaySize => new(Width, Height);

    internal DesktopPetWindow(DesktopPetPosition? savedPosition, int sizePercent)
    {
        using var manifest = AssetLoader.Open(new Uri(AssetRoot, "pet.json"));
        var pack = JsonSerializer.Deserialize<SpritePack>(manifest, ManifestOptions)
            ?? throw new InvalidDataException("Luffy's animation manifest is empty.");
        using var sprites = AssetLoader.Open(new Uri(AssetRoot, pack.SpriteSheet));
        _atlas = new Bitmap(sprites);
        _animations = pack.Animations;
        ConfigureRotation(pack.ActivityRotations?.GetValueOrDefault(Working));
        _greetings = pack.Greetings is { Length: > 0 } greetings && greetings.All(name =>
            !string.IsNullOrWhiteSpace(name) && _animations.TryGetValue(name, out var clip)
            && !clip.Loop && clip.Frames.Length > 0) ? greetings : [Greet];
        _eventReactions = pack.EventReactions ?? [];
        if (pack.PlaceAfterStillMs > 0 && _eventReactions.TryGetValue("pet.placed", out var placed)
            && placed != null && _animations.TryGetValue(placed, out var placeClip) && !placeClip.Loop)
            _placeAfterStillMs = pack.PlaceAfterStillMs;
        if (!string.IsNullOrEmpty(pack.DragAnimation)
            && _animations.TryGetValue(pack.DragAnimation, out var dragClip) && dragClip.Loop)
        {
            _dragAnimation = pack.DragAnimation;
            if (pack.DragAnchor is [var gripX, var gripY] && pack.FrameSize is [var frameWidth, var frameHeight]
                && gripX >= 0 && gripX < frameWidth && gripY >= 0 && gripY < frameHeight)
            {
                var scale = 1d / Math.Max(frameWidth, frameHeight);
                _relativeDragGrip = new Point(
                    (1 - frameWidth * scale) / 2 + gripX * scale,
                    (1 - frameHeight * scale) / 2 + gripY * scale);
                if (pack.DragSwayDegrees is > 0 and <= 45)
                {
                    _dragSwayDegrees = pack.DragSwayDegrees;
                    _sprite.RenderTransformOrigin = new RelativePoint(_relativeDragGrip.Value, RelativeUnit.Relative);
                }
            }
        }
        if (pack.IdleSleep is { AfterMs: > 0 } sleep && !string.IsNullOrEmpty(sleep.Animation)
            && sleep.Animation != Idle && sleep.Animation != Working && sleep.Animation != _dragAnimation
            && _animations.TryGetValue(sleep.Animation, out var sleepClip) && sleepClip.Loop)
        {
            if (sleep.WakeAnimation is { } wake && (wake.Length == 0
                || !_animations.TryGetValue(wake, out var wakeClip) || wakeClip.Loop || wakeClip.Frames.Length == 0))
            {
                sleep = sleep with { WakeAnimation = null };
            }
            if (sleep.Fidget is { } fidget)
            {
                long endMs = !string.IsNullOrEmpty(fidget.Animation) && fidget.AfterMs > 0
                    && _animations.TryGetValue(fidget.Animation, out var clip) && !clip.Loop && clip.Frames.Length > 0
                    ? fidget.AfterMs + clip.Frames.Sum(frame => (long)frame.DurationMs)
                    : long.MaxValue;
                if (endMs > sleep.AfterMs) sleep = sleep with { Fidget = null };
                _fidgetEndsAtSleep = endMs == sleep.AfterMs;
            }
            _idleSleep = sleep;
        }
        foreach (var animation in _animations.Values)
        {
            foreach (var frame in animation.Frames)
            {
                _frameImages[frame] = CropFrame(frame.X, frame.Y, pack.FrameSize);
            }
        }
        _lookFrames = pack.LookDirections?.Select(frame => CropFrame(frame.X, frame.Y, pack.FrameSize)).ToArray() ?? [];
        _punchPoses = pack.PunchPoses?.Select(p => (new Point(p.FistX, p.FistY),
            CropFrame(p.X, p.Y, pack.FrameSize))).ToArray() ?? [];

        Title = "Luffy";
        SetDisplaySize(sizePercent);
        CanResize = false;
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        Focusable = false;
        ShowActivated = false;
        ShowInTaskbar = false;
        var surface = new Grid { Background = Brushes.Transparent };
        surface.Children.Add(new Grid { RenderTransform = _punchFacing, Children = { _sprite } });
        Content = surface;
        InitializeTools(surface);
        InitializeKeyboardControl(surface, pack);
        _sprite.SizeChanged += (_, _) => UpdateSpriteSampling();
        ScalingChanged += (_, _) => UpdateSpriteSampling();
        AutomationProperties.SetName(this, "Luffy desktop pet");
        WindowsTopmostGuard.Attach(this);

        if (savedPosition != null)
        {
            _savedPosition = new PixelPoint(savedPosition.X, savedPosition.Y);
            _feetAligned = _savedFeetAligned = savedPosition.FeetAligned;
        }
        _frameTimer.Tick += (_, _) => AdvanceFrame();
        _dragSwayTimer.Tick += (_, _) => SampleDragSway();
        _lookTimer.Tick += (_, _) => SampleCursor();
        _positionTimer.Tick += (_, _) => RememberDraggedPosition();
        PositionChanged += (_, _) =>
        {
            if (!_dragMoved || _placing) return;
            if (_nativeDragOrigin.HasValue && _dragPress != null) return;
            _pendingDrop = Position;
            if (_nativeDragOrigin.HasValue)
            {
                TrackDragMotion(Position);
                return;
            }
            _positionTimer.Stop();
            _positionTimer.Start();
        };
        Opened += (_, _) =>
        {
            RememberPetActivity();
            Screens.Changed += OnScreensChanged;
            RestorePosition();
            if (TryGetPlatformHandle()?.Handle is { } handle)
                PlatformServices.WindowOverlay.SetNoActivateToolWindow(handle);
            OpenCursorDisplay();
            _frameTimer.Start();
            RefreshLookTimer();
        };
        Closing += (_, _) =>
        {
            StopKeyboardControl();
            if (OperatingSystem.IsWindows()) Win32Properties.RemoveWndProcHookCallback(this, OnNativeDragMessage);
            if (_pendingDrop.HasValue) RememberDraggedPosition();
        };
        Closed += (_, _) =>
        {
            Screens.Changed -= OnScreensChanged;
            _frameTimer.Stop();
            _dragSwayTimer.Stop();
            _lookTimer.Stop();
            if (_x11Display != 0) XCloseDisplay(_x11Display);
            _positionTimer.Stop();
            _sprite.Source = null;
            _atlas.Dispose();
        };
        if (OperatingSystem.IsWindows()) Win32Properties.AddWndProcHookCallback(this, OnNativeDragMessage);
        PresentFrame();
        RestorePosition();
    }

    private CroppedBitmap CropFrame(int x, int y, int[] size) => new()
    {
        Source = _atlas,
        SourceRect = new PixelRect(x, y, size[0], size[1])
    };

    private void UpdateSpriteSampling()
    {
        if (_sprite.Source is not CroppedBitmap frame) return;

        var size = _sprite.Bounds.Size;
        double pixelScale = RenderScaling * Math.Min(
            size.Width / frame.SourceRect.Width, size.Height / frame.SourceRect.Height);
        RenderOptions.SetBitmapInterpolationMode(_sprite,
            pixelScale > 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
    }

    internal void SetCaptureAffinity(bool hideFromCapture)
    {
        _hideToolsFromCapture = hideFromCapture;
        ApplyToolCaptureAffinity();
        if (TryGetPlatformHandle()?.Handle is { } handle)
            PlatformServices.WindowOverlay.SetCaptureAffinity(handle, hideFromCapture);
    }

    internal void SetDisplaySize(int sizePercent)
    {
        StopKeyboardControl();
        double side = DefaultDisplaySide * sizePercent / AppSettings.DefaultDesktopPetSizePercent;
        if (Width == side && Height == side) return;

        bool restorePosition = IsVisible && !_nativeDragOrigin.HasValue;
        if (restorePosition) RememberDraggedPosition();
        Width = side;
        Height = side;
        if (_feetAligned) AlignVisibleFeet();
        if (restorePosition) RestorePosition();
    }

    internal void SetActivityReviewOpen(bool open)
    {
        if (_activityReviewOpen == open) return;
        _activityReviewOpen = open;
        if (_nativeDragOrigin.HasValue || _dragMoved) return;
        if (open || _animationName == Thinking) Play(RestingLoop);
    }

    internal void SetWorking(bool working)
    {
        string next = working ? Working : Idle;
        if (_restingAnimation == next) return;
        _restingAnimation = next;
        if (working) _workingTime.Start(); else _workingTime.Stop();
        bool resuming = working && (_isWaking || _animationName == _eventReactions.GetValueOrDefault("timer.paused"));
        if ((_animations[_animationName].Loop || _isFidgeting || _playingDiversion || IsPunching || resuming) && _animationName != RestingLoop)
            Play(RestingLoop);
    }

    internal void OnLastTimerPaused()
    {
        if (_animationName == Celebration || _dragPress != null || _dragMoved) return;
        if (_eventReactions.TryGetValue("timer.paused", out var name) && !string.IsNullOrEmpty(name)
            && _animations.TryGetValue(name, out var clip) && !clip.Loop && clip.Frames.Length > 0)
            Play(name);
    }

    internal void Celebrate()
    {
        if (_animationName == Celebration) _queuedCelebrations++;
        else Play(Celebration);
    }

    internal void PlayEventReaction(string eventName)
    {
        bool acknowledgingSave = _animationName == _eventReactions.GetValueOrDefault("todo.created")
            || _animationName == _eventReactions.GetValueOrDefault("note.saved");
        bool startingTimer = _animationName == _eventReactions.GetValueOrDefault("timer.started")
            || _animationName == _eventReactions.GetValueOrDefault("timer.resumed");
        bool switchingTimer = _animationName == _eventReactions.GetValueOrDefault("timer.switched");
        bool timerCommand = eventName is "timer.created" or "timer.reset" or "timer.closed" or "overlay.separated" or "overlay.merged";
        bool showingTimerCommand = _animationName == _eventReactions.GetValueOrDefault("timer.created")
            || _animationName == _eventReactions.GetValueOrDefault("timer.reset")
            || _animationName == _eventReactions.GetValueOrDefault("timer.closed")
            || _animationName == _eventReactions.GetValueOrDefault("overlay.separated")
            || _animationName == _eventReactions.GetValueOrDefault("overlay.merged");
        bool leavingBreak = eventName is ("todo.created" or "note.saved" or "timer.switched") && _animationName == _eventReactions.GetValueOrDefault("timer.paused");
        if ((!_animations[_animationName].Loop && _animationName != _movementClip && !IsPunching && !_isFidgeting && !_playingDiversion && !acknowledgingSave && !leavingBreak && !startingTimer && !switchingTimer && !(timerCommand && _animationName != Celebration) && !showingTimerCommand)
            || _dragPress != null || _dragMoved || (ContextMenu?.IsOpen == true && !timerCommand && eventName is not ("timer.started" or "timer.resumed"))) return;
        if (_eventReactions.TryGetValue(eventName, out var animation) && !string.IsNullOrEmpty(animation)
            && _animations.TryGetValue(animation, out var clip) && !clip.Loop)
        {
            Play(animation);
        }
    }

    private void AdvanceFrame()
    {
        if (_armWindow != null) return;
        // Locomotion cels are driven by distance and jump physics, including held poses.
        if (_movement != null && _movementClip == _animationName) return;
        var frames = CurrentClip.Frames;
        bool onLookout = _animationName == Working && _rotation?.RestPoses is { Length: > 0 };
        bool atEnd = _frameIndex == frames.Length - 1;
        if (_animationName == Working && RestingLoop == Working && (!onLookout || atEnd) && TryPlayDiversion()) return;
        if (onLookout && atEnd)
        {
            // Let the lookout settle until the next diversion or a user interaction.
            _frameTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(250, _nextDiversion - _workingTime.ElapsedMilliseconds));
            return;
        }
        if (++_frameIndex < frames.Length)
        {
            if (_punchArmed && frames[_frameIndex].Impact) StrikeCursor();
            PresentFrame();
            if (IsKeyboardControlled && frames[_frameIndex].Impact && ReadPointer(out _, out _) is { } target)
                LaunchManualPunch(target, Environment.TickCount64);
            return;
        }
        if (_queuedCelebrations > 0)
        {
            _queuedCelebrations--;
            Play(Celebration);
        }
        else if (_isFidgeting) StartAnimation(_fidgetEndsAtSleep ? _idleSleep!.Animation : RestingLoop);
        else Play(RestingLoop);
    }

    private void Play(string animation)
    {
        if (_animationName != animation || _isFidgeting) RememberPetActivity();
        StartAnimation(animation);
    }

    private void StartAnimation(string animation, bool fidgeting = false)
    {
        if (_playingDiversion && _rotation is { } rotation)
            _nextDiversion = _workingTime.ElapsedMilliseconds + Delay(rotation.IntervalMs);
        _playingDiversion = false;
        _isWaking = false;
        _isFidgeting = fidgeting;
        if (IsPunching)
        {
            ClosePunchArm();
            StopCursorPush();
            _punchArmed = false;
            _punchFacing.ScaleX = 1;
            _contactPose = null;
        }
        _animationName = animation;
        RefreshDragSway();
        if (animation != Idle) _lookIndex = -1;
        _frameIndex = 0;
        PresentFrame();
        RefreshLookTimer();
        if (_frameTimer.IsEnabled)
        {
            _frameTimer.Stop();
            _frameTimer.Start();
        }
    }

    private void PresentFrame()
    {
        var frame = CurrentClip.Frames[_frameIndex];
        bool manual = IsKeyboardControlled && IsPunching;
        if (manual && frame.Impact) frame = _animations["pistol_practice"].Frames[_frameIndex + 1];
        _sprite.Source = _lookIndex >= 0 ? _lookFrames[_lookIndex] :
            frame.Impact && _contactPose != null ? _contactPose : _frameImages[frame];
        if (_movement != null || _feetAligned) AlignVisibleFeet();
        _frameTimer.Interval = TimeSpan.FromMilliseconds(manual ? frame.DurationMs * .6 : frame.DurationMs);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (IsToolInput(e.Source)) return;
        HideTools();
        WakePet();
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
        UpdateGlance(null);
        if (_positionTimer.IsEnabled) RememberDraggedPosition();
        _dragMoved = false;
        _pinNativeDrag = false;
        _dragPress = e;
        _pressPoint = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragPress is not { } press || press.Pointer != e.Pointer) return;
        var point = e.GetPosition(this);
        var delta = point - _pressPoint;
        if (!_nativeDragOrigin.HasValue && delta.X * delta.X + delta.Y * delta.Y < 36) return;
        if (OperatingSystem.IsLinux())
        {
            // Keep capture on X11 so release still reaches the pet, even without a window manager.
            if (!_nativeDragOrigin.HasValue) BeginDrag();
            var cursor = this.PointToScreen(point);
            var grab = this.PointToScreen(_pressPoint);
            var target = PositionAtDragGrip(cursor) ??
                new PixelPoint(Position.X + cursor.X - grab.X, Position.Y + cursor.Y - grab.Y);
            _pendingDrop = target;
            TrackDragMotion(target);
            Place(target);
            e.Handled = true;
            return;
        }
        _dragPress = null;
        // Win32 reports its move lifetime through the window hook.
        bool nativeWindowsDrag = OperatingSystem.IsWindows();
        _dragMoved = !nativeWindowsDrag;
        _pinNativeDrag = nativeWindowsDrag && e.Pointer.Type == PointerType.Mouse && _relativeDragGrip.HasValue;
        e.Pointer.Capture(null);
        BeginMoveDrag(press);
        e.Handled = true;
    }

    private nint OnNativeDragMessage(nint window, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == EnterSizeMove && !_nativeDragOrigin.HasValue)
        {
            BeginDrag();
        }
        else if (message == Moving && lParam != 0 && ReadDragTarget() is { } target)
        {
            var rectangle = Marshal.PtrToStructure<MovingRectangle>(lParam);
            rectangle.Right += target.X - rectangle.Left;
            rectangle.Bottom += target.Y - rectangle.Top;
            rectangle.Left = target.X;
            rectangle.Top = target.Y;
            TrackDragMotion(target);
            Marshal.StructureToPtr(rectangle, lParam, false);
            handled = true;
            return 1;
        }
        else if (message == DpiChanged && _pinNativeDrag && _nativeDragOrigin.HasValue && !_placing)
        {
            Dispatcher.UIThread.Post(AlignDragWindow, DispatcherPriority.Input);
        }
        else if (message == ExitSizeMove) FinishDrag(Position);
        return 0;
    }

    private void BeginDrag()
    {
        StopKeyboardControl();
        _feetAligned = false;
        if (_sprite.RenderTransform == _movementOffset) _sprite.RenderTransform = null;
        _nativeDragOrigin = Position;
        _dragMoved = true;
        AlignDragWindow();
        _lastDragPosition = Position;
        _lastDragMotion = Stopwatch.GetTimestamp();
        if (_dragAnimation is { } held && _animationName != Celebration) Play(held);
    }

    private void FinishDrag(PixelPoint drop)
    {
        if (_nativeDragOrigin is not { } origin) return;
        _nativeDragOrigin = null;
        _dragMoved = false;
        _pinNativeDrag = false;
        _pendingDrop = drop == origin ? null : drop;
        RememberDraggedPosition();
        if (drop != origin && _savedPosition != origin)
        {
            bool gentlyPlaced = _placeAfterStillMs > 0
                && Stopwatch.GetElapsedTime(_lastDragMotion).TotalMilliseconds >= _placeAfterStillMs;
            PlayEventReaction(gentlyPlaced ? "pet.placed" : "pet.dropped");
        }
        if (_animationName == _dragAnimation) Play(RestingLoop);
    }

    private void TrackDragMotion(PixelPoint position)
    {
        if (position == _lastDragPosition) return;
        _lastDragPosition = position;
        _lastDragMotion = Stopwatch.GetTimestamp();
    }

    private void AlignDragWindow()
    {
        if (ReadDragTarget() is { } target) Place(target);
    }

    private PixelPoint? ReadDragTarget() =>
        IsVisible && _pinNativeDrag && _nativeDragOrigin.HasValue && GetCursorPos(out var cursor)
            ? PositionAtDragGrip(new PixelPoint(cursor.X, cursor.Y))
            : null;

    private PixelPoint? PositionAtDragGrip(PixelPoint cursor)
    {
        if (_relativeDragGrip is not { } grip) return null;
        var onScreen = this.PointToScreen(new Point(grip.X * ClientSize.Width, grip.Y * ClientSize.Height));
        var position = Position;
        return new PixelPoint(position.X + cursor.X - onScreen.X, position.Y + cursor.Y - onScreen.Y);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragPress?.Pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        _dragPress = null;
        if (_nativeDragOrigin.HasValue)
        {
            FinishDrag(_pendingDrop ?? Position);
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        e.Pointer.Capture(null);
        if (_animationName != Celebration)
        {
            Play(_greetings[_nextGreeting]);
            _nextGreeting = (_nextGreeting + 1) % _greetings.Length;
        }
        ToggleKeyboardControl();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragPress?.Pointer == e.Pointer && _nativeDragOrigin.HasValue)
        {
            _dragPress = null;
            FinishDrag(_pendingDrop ?? Position);
        }
        _dragPress = null;
    }

    private void OnScreensChanged(object? sender, EventArgs e)
    {
        StopKeyboardControl();
        _nativeDragOrigin = null;
        _pinNativeDrag = false;
        _dragMoved = false;
        RememberDraggedPosition(preserveRequestedPosition: true);
        RestorePosition();
        if (_animationName == _dragAnimation) Play(RestingLoop);
    }

    private void RestorePosition()
    {
        if (_savedPosition is { } saved)
            Place(OverlayScreenConstraint.ClampToScreens(saved, DisplaySize, Screens.All));
        else if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is { } primary)
            Place(OverlayScreenConstraint.PlaceOnScreen("BottomRight", default, DisplaySize, primary));
    }

    private void RememberDraggedPosition(bool preserveRequestedPosition = false)
    {
        _positionTimer.Stop();
        if (_pendingDrop is not { } position) return;
        _pendingDrop = null;
        if (!preserveRequestedPosition)
        {
            position = OverlayScreenConstraint.ClampToScreens(position, DisplaySize, Screens.All);
            Place(position);
        }
        if (_savedPosition == position && _savedFeetAligned == _feetAligned) return;
        _savedPosition = position;
        _savedFeetAligned = _feetAligned;
        PositionDropped?.Invoke(new DesktopPetPosition(position.X, position.Y) { FeetAligned = _feetAligned });
    }

    private void Place(PixelPoint position)
    {
        // X11 can still report the previous position while a configure request is pending.
        if (!OperatingSystem.IsLinux() && Position == position) return;
        _placing = true;
        try { Position = position; }
        finally { _placing = false; }
    }
}
