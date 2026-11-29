using System;
using System.Collections.Generic;
using System.Linq;
using StopwatchOverlay.Desktop.Views;

namespace StopwatchOverlay.Desktop.Controls;

internal sealed record FloatingClockTimeFormat(string Label, string Example)
{
    private static readonly TimeSpan Sample = new(0, 1, 24, 18, 600);

    internal static IReadOnlyList<FloatingClockTimeFormat> Choices { get; } =
        new[] { "HH:MM:SS.t", "HH:MM:SS", "MM:SS.t", "MM:SS", "HH:MM" }
            .Select((label, index) => new FloatingClockTimeFormat(label, ControllerWindow.FormatTime(Sample, false, index)))
            .ToArray();

    public override string ToString() => Label;
}
