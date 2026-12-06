using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

internal static partial class DesktopPetControlChecks
{
    internal static void RunTumble()
    {
        var type = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetMovement", true)!;
        var view = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetWindow", true)!;
        var window = (Window)Activator.CreateInstance(view, Internal, null, [null, 100], null)!;
        try
        {
            double[] ends = (double[])view.GetField("_tumbleFrameEnds", Internal)!.GetValue(window)!;
            Require(ends.Length >= 8, "Both directions must load the full tumble sequence from the pack.");
            var step = type.GetMethod("Step", Internal)!;
            var pose = type.GetProperty("Pose", Internal)!;
            var position = type.GetProperty("Position", Internal)!;
            var visibleClip = view.GetField("_animationName", Internal)!;
            var visibleFrame = view.GetField("_frameIndex", Internal)!;
            var offset = (TranslateTransform)view.GetField("_movementOffset", Internal)!.GetValue(window)!;
            const int side = 96, width = 560, floor = 350;
            object NewBody(int x, int feet)
            {
                var body = Activator.CreateInstance(type, Internal, null, [new PixelRect(0, 0, width, floor),
                    side, 1d, new PixelPoint(x, feet - side)], null)!;
                type.GetProperty("TumbleFrameEnds", Internal)!.SetValue(body, ends);
                view.GetField("_movement", Internal)!.SetValue(window, body);
                return body;
            }
            foreach (int dir in new[] { -1, 1 })
            foreach (int fps in new[] { 30, 60, 120 })
            {
                const int top = 118, edge = 140;
                var ledges = dir > 0 ? PlatformArray((0, edge, top)) : PlatformArray((width - edge, width, top));
                object body = NewBody(dir > 0 ? 8 : width - side - 8, top);
                var samples = new List<object>();
                string? output = dir == 1 && fps == 60 ? Environment.GetEnvironmentVariable("STOPWATCH_TUMBLE_REPLAY") : null;
                var observed = new HashSet<int>();
                int strideTicks = 0, tick = 0;
                for (; tick < 3 * fps; tick++)
                {
                    step.Invoke(body, [1d / fps, dir, false, false, false, ledges]);
                    var (clip, index) = ((string?, int))pose.GetValue(body)!;
                    var at = (PixelPoint)position.GetValue(body)!;
                    Call(window, "UpdateMovementPose", body);
                    string displayed = (string)visibleClip.GetValue(window)!;
                    if (output != null)
                        samples.Add(new { time_ms = (int)Math.Round(tick * 1000d / fps), clip = displayed,
                            frame = (int)visibleFrame.GetValue(window)!,
                            position = new[] { at.X, at.Y + (int)Math.Round(offset.Y * side / window.Height) } });
                    if (clip == "control_tumble_")
                    {
                        Require(at.Y + side == floor && displayed == clip + (dir == 1 ? "right" : "left") &&
                            (int)visibleFrame.GetValue(window)! == index, "Tumble must play on contact, facing the travel direction.");
                        observed.Add(index);
                    }
                    else if (observed.Count > 0 && clip == "control_walk_" && ++strideTicks >= fps / 4) break;
                }
                Require(observed.SetEquals(Enumerable.Range(0, ends.Length)) && strideTicks >= fps / 4,
                    "The full shoulder roll must recover into the next running stride.");
                if (output != null)
                {
                    using var file = new FileStream(output, FileMode.CreateNew);
                    JsonSerializer.Serialize(file, new { canvas_size = new[] { width, floor + 12 }, sprite_size = side,
                        guides = new[] { new { from = new[] { 0, top }, to = new[] { edge, top } },
                                         new { from = new[] { 0, floor }, to = new[] { width - 1, floor } } },
                        samples, end_ms = (int)Math.Round((tick + 1) * 1000d / fps) });
                }
            }
            foreach (string scenario in new[] { "short", "vertical", "jump in place", "drop through",
                "jump out", "reverse", "stop", "ledge disappears", "wall" })
            {
                const int lower = 310;
                var ledges = PlatformArray((0, width, lower));
                int feet = scenario switch { "short" => lower - 80, "jump in place" => lower, _ => 108 };
                object body = NewBody(scenario == "wall" ? width - side : 110, feet);
                bool sawRoll = false;
                for (int tick = 0; tick < 110; tick++)
                {
                    bool jump = scenario == "jump in place" && tick == 0 || sawRoll && scenario == "jump out";
                    bool drop = sawRoll && scenario == "drop through";
                    int dir = scenario == "vertical" || sawRoll && scenario == "stop" ? 0 :
                        sawRoll && scenario == "reverse" ? -1 : 1;
                    step.Invoke(body, [1d / 60, dir, jump, true, drop, sawRoll && scenario == "ledge disappears" ? PlatformArray() : ledges]);
                    string? clip = (((string?, int))pose.GetValue(body)!).Item1;
                    if (sawRoll)
                    {
                        string? expected = scenario switch { "drop through" => "control_drop", "jump out" => "control_jump_",
                            "reverse" => "control_walk_", "stop" => null, "ledge disappears" => "control_fall_", _ => "unexpected roll" };
                        Require(clip == expected, $"Unexpected response to {scenario} during a roll.");
                        break;
                    }
                    sawRoll = clip == "control_tumble_";
                }
                bool shouldRoll = scenario is "drop through" or "jump out" or "reverse" or "stop" or "ledge disappears";
                Require(sawRoll == shouldRoll, $"Unexpected tumble trigger for {scenario}.");
            }
        }
        finally { window.Close(); }
    }
}
