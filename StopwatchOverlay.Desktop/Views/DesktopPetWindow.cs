using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    private const string Greet = "greet";
    private const string Celebration = "celebrate";
    private static readonly Size DisplaySize = new(96, 96);
    private static readonly Uri AssetRoot = new("avares://StopwatchOverlay.Desktop/Assets/DesktopPet/Luffy/");
    private static readonly JsonSerializerOptions ManifestOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record SpritePack(string SpriteSheet, int[] FrameSize,
        Dictionary<string, SpriteAnimation> Animations, LookFrame[]? LookDirections = null,
        Dictionary<string, string>? EventReactions = null);
    private sealed record SpriteAnimation(bool Loop, SpriteFrame[] Frames);
    private sealed record SpriteFrame(int X, int Y, int DurationMs);
    private sealed record LookFrame(int X, int Y);

    private readonly Image _sprite = new() { IsHitTestVisible = false };
    private readonly Bitmap _atlas;
    private readonly Dictionary<string, SpriteAnimation> _animations;
    private readonly Dictionary<string, string> _eventReactions;
    private readonly Dictionary<SpriteFrame, CroppedBitmap> _frameImages = new();
    private readonly DispatcherTimer _frameTimer = new();
    private readonly DispatcherTimer _positionTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private string _restingAnimation = Idle;
    private string _animationName = Idle;
    private int _frameIndex;
    private int _queuedCelebrations;
    private PixelPoint? _savedPosition;
    private PixelPoint? _pendingDrop;
    private Point _pressPoint;
    private PointerPressedEventArgs? _dragPress;
    private bool _dragMoved;
    private bool _placing;

    internal event Action<DesktopPetPosition>? PositionDropped;

    internal DesktopPetWindow(DesktopPetPosition? savedPosition)
    {
        using var manifest = AssetLoader.Open(new Uri(AssetRoot, "pet.json"));
        var pack = JsonSerializer.Deserialize<SpritePack>(manifest, ManifestOptions)
            ?? throw new InvalidDataException("Luffy's animation manifest is empty.");
        using var sprites = AssetLoader.Open(new Uri(AssetRoot, pack.SpriteSheet));
        _atlas = new Bitmap(sprites);
        _animations = pack.Animations;
        _eventReactions = pack.EventReactions ?? [];
        foreach (var animation in _animations.Values)
        {
            foreach (var frame in animation.Frames)
            {
                _frameImages[frame] = CropFrame(frame.X, frame.Y, pack.FrameSize);
            }
        }
        _lookFrames = pack.LookDirections?.Select(frame => CropFrame(frame.X, frame.Y, pack.FrameSize)).ToArray() ?? [];

        Title = "Luffy";
        Width = DisplaySize.Width;
        Height = DisplaySize.Height;
        CanResize = false;
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        Focusable = false;
        ShowActivated = false;
        ShowInTaskbar = false;
        Content = new Border { Background = Brushes.Transparent, Child = _sprite };
        AutomationProperties.SetName(this, "Luffy desktop pet");
        WindowsTopmostGuard.Attach(this);

        if (savedPosition != null) _savedPosition = new PixelPoint(savedPosition.X, savedPosition.Y);
        _frameTimer.Tick += (_, _) => AdvanceFrame();
        _lookTimer.Tick += (_, _) => SampleCursor();
        _positionTimer.Tick += (_, _) => RememberDraggedPosition();
        PositionChanged += (_, _) =>
        {
            if (!_dragMoved || _placing) return;
            _pendingDrop = Position;
            _positionTimer.Stop();
            _positionTimer.Start();
        };
        Opened += (_, _) =>
        {
            Screens.Changed += OnScreensChanged;
            RestorePosition();
            if (TryGetPlatformHandle()?.Handle is { } handle)
                PlatformServices.WindowOverlay.SetNoActivateToolWindow(handle);
            _frameTimer.Start();
            RefreshLookTimer();
        };
        Closing += (_, _) =>
        {
            if (_positionTimer.IsEnabled) RememberDraggedPosition();
        };
        Closed += (_, _) =>
        {
            Screens.Changed -= OnScreensChanged;
            _frameTimer.Stop();
            _lookTimer.Stop();
            _positionTimer.Stop();
            _sprite.Source = null;
            _atlas.Dispose();
        };
        PresentFrame();
        RestorePosition();
    }

    private CroppedBitmap CropFrame(int x, int y, int[] size) => new()
    {
        Source = _atlas,
        SourceRect = new PixelRect(x, y, size[0], size[1])
    };

    internal void SetCaptureAffinity(bool hideFromCapture)
    {
        if (TryGetPlatformHandle()?.Handle is { } handle)
            PlatformServices.WindowOverlay.SetCaptureAffinity(handle, hideFromCapture);
    }

    internal void SetWorking(bool working)
    {
        string next = working ? Working : Idle;
        if (_restingAnimation == next) return;
        _restingAnimation = next;
        if (_animations[_animationName].Loop) Play(next);
    }

    internal void Celebrate()
    {
        if (_animationName == Celebration) _queuedCelebrations++;
        else Play(Celebration);
    }

    internal void PlayEventReaction(string eventName)
    {
        if (!_animations[_animationName].Loop || _dragPress != null || _dragMoved || ContextMenu?.IsOpen == true) return;
        if (_eventReactions.TryGetValue(eventName, out var animation) && !string.IsNullOrEmpty(animation)
            && _animations.TryGetValue(animation, out var clip) && !clip.Loop)
        {
            Play(animation);
        }
    }

    private void AdvanceFrame()
    {
        var animation = _animations[_animationName];
        if (++_frameIndex < animation.Frames.Length)
        {
            PresentFrame();
            return;
        }
        if (_queuedCelebrations > 0)
        {
            _queuedCelebrations--;
            Play(Celebration);
        }
        else Play(_restingAnimation);
    }

    private void Play(string animation)
    {
        _animationName = animation;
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
        var frame = _animations[_animationName].Frames[_frameIndex];
        _sprite.Source = _lookIndex >= 0 ? _lookFrames[_lookIndex] : _frameImages[frame];
        _frameTimer.Interval = TimeSpan.FromMilliseconds(frame.DurationMs);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
        UpdateGlance(null);
        if (_positionTimer.IsEnabled) RememberDraggedPosition();
        _dragMoved = false;
        _dragPress = e;
        _pressPoint = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragPress is not { } press || press.Pointer != e.Pointer) return;
        var delta = e.GetPosition(this) - _pressPoint;
        if (delta.X * delta.X + delta.Y * delta.Y < 36) return;
        _dragPress = null;
        _dragMoved = true;
        e.Pointer.Capture(null);
        BeginMoveDrag(press);
        // Win32 returns when the native move ends. X11 reports moves asynchronously.
        if (OperatingSystem.IsWindows())
        {
            _dragMoved = false;
            RememberDraggedPosition();
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragPress?.Pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        _dragPress = null;
        e.Pointer.Capture(null);
        if (_animationName != Celebration) Play(Greet);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragPress = null;
    }

    private void OnScreensChanged(object? sender, EventArgs e)
    {
        _dragMoved = false;
        RememberDraggedPosition(preserveRequestedPosition: true);
        RestorePosition();
    }

    private void RestorePosition()
    {
        if (_savedPosition is { } saved)
            Place(OverlayScreenConstraint.ClampToScreens(saved, DisplaySize, Screens.All));
        else if (Screens.Primary is { } primary)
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
        if (_savedPosition == position) return;
        _savedPosition = position;
        PositionDropped?.Invoke(new DesktopPetPosition(position.X, position.Y));
    }

    private void Place(PixelPoint position)
    {
        if (Position == position) return;
        _placing = true;
        try { Position = position; }
        finally { _placing = false; }
    }
}
