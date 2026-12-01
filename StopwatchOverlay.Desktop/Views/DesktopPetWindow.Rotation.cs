using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow
{
    private sealed record ActivityRotation(string[] Clips, string[] Rare, int[] FirstMs, int[] IntervalMs,
        int RareIntervalMs, string[]? RestPoses = null);
    private readonly Stopwatch _workingTime = new();
    private readonly List<string> _remainingDiversions = [];
    private readonly Queue<string> _recentDiversions = new();
    private ActivityRotation? _rotation;
    private long _nextDiversion;
    private long _nextRare;
    private int _rareIndex;
    private int _restPoseIndex;
    private bool _playingDiversion;

    private SpriteAnimation CurrentClip => _animationName == Working && _rotation?.RestPoses is { Length: > 0 } poses
        ? _animations[poses[_restPoseIndex]] : _animations[_animationName];

    private void ConfigureRotation(ActivityRotation? rotation)
    {
        if (rotation is null || rotation.Clips is not { Length: > 0 } || rotation.Rare is null
            || !ValidDelay(rotation.FirstMs) || !ValidDelay(rotation.IntervalMs) || rotation.RareIntervalMs <= 0
            || rotation.Clips.Concat(rotation.Rare).Any(name => string.IsNullOrEmpty(name)
                || !_animations.TryGetValue(name, out var clip) || clip.Loop || clip.Frames.Length == 0))
            return;

        if (rotation.RestPoses is { } poses && poses.Any(name => string.IsNullOrEmpty(name)
            || !_animations.TryGetValue(name, out var clip) || !clip.Loop || clip.Frames.Length == 0))
            rotation = rotation with { RestPoses = null };
        _rotation = rotation;
        _nextDiversion = Delay(rotation.FirstMs);
        _nextRare = rotation.RareIntervalMs;
    }

    private static bool ValidDelay(int[] range) => range is [> 0, > 0] && range[1] >= range[0];
    private static long Delay(int[] range) => Random.Shared.NextInt64(range[0], (long)range[1] + 1);

    private bool TryPlayDiversion()
    {
        long now = _workingTime.ElapsedMilliseconds;
        if (_rotation is null || now < _nextDiversion || _dragPress != null || ContextMenu?.IsOpen == true)
            return false;

        string name;
        if (_rotation.Rare.Length > 0 && now >= _nextRare)
        {
            name = _rotation.Rare[_rareIndex];
            _rareIndex = (_rareIndex + 1) % _rotation.Rare.Length;
            _nextRare = now + _rotation.RareIntervalMs;
        }
        else
        {
            if (_remainingDiversions.Count == 0) _remainingDiversions.AddRange(_rotation.Clips);
            var choices = _remainingDiversions.Where(clip => !_recentDiversions.Contains(clip)).ToArray();
            name = choices[Random.Shared.Next(choices.Length)];
            _remainingDiversions.Remove(name);
            _recentDiversions.Enqueue(name);
            if (_recentDiversions.Count > Math.Min(3, _rotation.Clips.Length - 1)) _recentDiversions.Dequeue();
        }

        if (_rotation.RestPoses is { Length: > 0 } poses)
            _restPoseIndex = (_restPoseIndex + 1) % poses.Length;
        Play(name);
        _playingDiversion = true;
        return true;
    }
}
