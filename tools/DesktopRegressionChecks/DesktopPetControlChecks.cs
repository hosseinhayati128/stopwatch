using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using StopwatchOverlay;
using StopwatchOverlay.Desktop.Platform;
using StopwatchOverlay.Desktop.Views;
using StopwatchOverlay.Platform;
using PetKey = Avalonia.Input.Key;

internal static partial class DesktopPetControlChecks
{
    private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Assembly Desktop = typeof(ControllerWindow).Assembly;

    internal static void RunMovement()
    {
        var type = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetMovement", throwOnError: true)!;
        var platforms = PlatformArray((220, 500, 485));
        var pet = Activator.CreateInstance(type, Internal, null,
            [new PixelRect(0, 0, 640, 640), 96, 1d, new PixelPoint(256, 544)], null)!;
        var position = type.GetProperty("Position", Internal)!;
        var surface = type.GetProperty("Surface", Internal)!;
        var step = type.GetMethod("Step", Internal)!;
        PixelPoint At() => (PixelPoint)position.GetValue(pet)!;
        string On() => surface.GetValue(pet)!.ToString()!;
        void Move(int count, int horizontal = 0, bool jump = false, bool drop = false, Array? geometry = null)
        {
            for (int i = 0; i < count; i++)
                step.Invoke(pet, [1d / 60, horizontal, jump && i == 0, true, drop && i == 0, geometry ?? platforms]);
        }

        Move(20, jump: true);
        Require(At().Y < 389, "Jump must clear the platform from below.");
        Move(75);
        Require(On() == "Platform" && At().Y == 389, "Descending feet must land on the platform's top edge.");
        Move(70, drop: true);
        Require(On() == "Floor" && At().Y == 544, "Down must drop through the platform to the floor.");
        Move(100, horizontal: -1);
        Require(On() == "Floor" && At() == new PixelPoint(0, 544), "The left wall must stop horizontal travel.");
        Move(15, horizontal: -1, jump: true);
        Require(On() == "Air" && At().X == 0 && At().Y < 544, "Luffy must be able to jump beside a wall.");
        Move(90, horizontal: -1);
        Require(On() == "Floor" && At().Y == 544, "Holding toward a wall must not suspend Luffy.");
        Move(160, horizontal: 1);
        Require(On() == "Floor" && At() == new PixelPoint(544, 544), "The right wall must stop horizontal travel.");

        pet = Activator.CreateInstance(type, Internal, null,
            [new PixelRect(-480, 20, 480, 245), 96, 1d, new PixelPoint(-96, 169)], null)!;
        Move(60, horizontal: 1);
        bool hitCeiling = false;
        for (int i = 0; i < 80; i++)
        {
            Move(1, horizontal: 1, jump: i == 0);
            Require(At().Y >= 20 && At().X == -96, "Luffy must remain inside a monitor with a negative origin.");
            hitCeiling |= At().Y == 20 && On() == "Air";
        }
        Require(hitCeiling && On() == "Floor" && At().Y == 169, "Hitting the ceiling must interrupt ascent and lead to a fall.");

        pet = Activator.CreateInstance(type, Internal, null,
            [new PixelRect(0, 0, 640, 640), 96, 1d, new PixelPoint(256, 544)], null)!;
        Move(90, jump: true);
        Move(90, horizontal: 1);
        Require(On() == "Floor", "Walking beyond the end of a ledge must lead to a fall.");
        Move(60, horizontal: -1);
        Move(90, jump: true);
        Move(90, geometry: PlatformArray());
        Require(On() == "Floor", "A removed platform cannot keep supporting Luffy.");

        var empty = PlatformArray();
        var pose = type.GetProperty("Pose", Internal)!;
        (string? Clip, int Frame) Pose() => ((string?, int))pose.GetValue(pet)!;
        var jumpPoses = new List<(string?, int)>();
        for (int tick = 0; tick < 90; tick++)
        {
            Move(1, jump: tick == 0, geometry: empty);
            if (tick == 0) Require(At().Y == 544, "The knee bend must happen on the floor.");
            if (jumpPoses.Count == 0 || jumpPoses[^1] != Pose()) jumpPoses.Add(Pose());
        }
        Require(jumpPoses.SequenceEqual(new (string?, int)[] {
            ("control_vertical", 0), ("control_vertical", 1), ("control_vertical", 2),
            ("control_vertical", 3), ("control_vertical", 4), ("control_settle", 0), ("control_settle", 1), (null, 0)
        }), "A standing jump must gather, push, tuck, open, reach for contact and settle.");

        pet = Activator.CreateInstance(type, Internal, null,
            [new PixelRect(0, 0, 640, 640), 96, 1d, new PixelPoint(256, 389)], null)!;
        var dropSurfaces = PlatformArray((220, 500, 485), (220, 500, 488), (220, 500, 600));
        jumpPoses.Clear();
        for (int tick = 0; tick < 60; tick++)
        {
            int previousY = At().Y;
            Move(1, drop: tick == 0, geometry: dropSurfaces);
            if (tick == 0) Require(At().Y == 389, "Look down with a planted foot before dropping.");
            if (previousY == 389) Require(At().Y <= 392, "The first falling frame must leave the ledge continuously.");
            if (jumpPoses.Count == 0 || jumpPoses[^1] != Pose()) jumpPoses.Add(Pose());
        }
        Require(At() == new PixelPoint(256, 504) && On() == "Platform" && jumpPoses.SequenceEqual(new (string?, int)[] {
            ("control_drop", 0), ("control_drop", 1), ("control_drop", 2), ("control_settle", 0), ("control_settle", 1), (null, 0)
        }), "Down must clear the border, visibly brace and settle on the next ledge.");
        Move(90, geometry: empty);
        Move(14, horizontal: 1, jump: true, geometry: empty);
        int airborneY = At().Y;
        Move(1, drop: true, geometry: empty);
        Require(At().Y > airborneY && Pose() == ("control_drop", 1),
            "Down during a running jump must immediately turn the ascent into a visible drop.");
        Move(90, geometry: empty);
        var stride = new HashSet<int>();
        for (int tick = 0; tick < 26; tick++)
        {
            Move(1, horizontal: tick < 13 ? -1 : 1, geometry: empty);
            Require(Pose().Clip == "control_walk_", "Running must retain its gait through a turn.");
            stride.Add(Pose().Frame);
        }
        Require(stride.SetEquals(Enumerable.Range(0, 8)), "Running must use both full half-strides.");
    }

    internal static void RunLedgeGrab()
    {
        var type = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetMovement", true)!;
        var petType = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetWindow", true)!;
        var pet = (Window)Activator.CreateInstance(petType, Internal, null, [null, 100], null)!;
        try
        {
            var poses = (Array)petType.GetField("_ledgePoses", Internal)!.GetValue(pet)!;
            Require(poses.Length == 6, "The live pack must load all six ledge poses.");
            var anchor = poses.GetType().GetElementType()!.GetProperty("Anchor")!;
            var step = type.GetMethod("Step", Internal)!;
            var position = type.GetProperty("Position", Internal)!;
            var surface = type.GetProperty("Surface", Internal)!;
            var grabbing = type.GetProperty("IsGrabbing", Internal)!;
            var pose = type.GetProperty("Pose", Internal)!;
            var area = new PixelRect(0, 0, 640, 640);

            foreach (int direction in new[] { -1, 1 })
            foreach (string outcome in new[] { "climb", "drop", "disappear" })
            {
                int corner = direction > 0 ? 330 : 310;
                const int top = 410, side = 96;
                var ledges = direction > 0 ? PlatformArray((corner, 530, top)) : PlatformArray((110, corner, top));
                object body = Activator.CreateInstance(type, Internal, null,
                    [area, side, 1d, new PixelPoint(direction > 0 ? 250 : 294, 544)], null)!;
                type.GetProperty("LedgePoses", Internal)!.SetValue(body, poses);
                PixelPoint At() => (PixelPoint)position.GetValue(body)!;
                bool Holding() => (bool)grabbing.GetValue(body)!;
                void Tick(int toward = 0, bool jump = false, bool drop = false, Array? geometry = null) =>
                    step.Invoke(body, [1d / 60, toward, jump, true, drop, geometry ?? ledges]);

                int approachY = top - (int)Math.Round(((Point)anchor.GetValue(poses.GetValue(0))!).Y * side);
                for (int tick = 0; tick < 110 && !Holding(); tick++)
                {
                    var y = At().Y;
                    Tick(toward: tick > 35 && y >= approachY - 5 && y <= approachY + 6 ? direction : 0, jump: tick == 0);
                }
                Require(Holding(), $"A descending near miss toward the {(direction > 0 ? "right" : "left")} corner must catch.");
                var frames = new HashSet<int>();
                for (int tick = 0; tick < 120 && Holding(); tick++)
                {
                    var (clip, frame) = ((string?, int))pose.GetValue(body)!;
                    var point = (Point)anchor.GetValue(poses.GetValue(frame))!;
                    var origin = At();
                    double x = direction > 0 ? point.X : 1 - point.X;
                    Require(clip == "control_grab_" && Math.Abs(origin.X + x * side - corner) <= .51 &&
                        Math.Abs(origin.Y + point.Y * side - top) <= .51,
                        "The exported pose must stay registered to the corner in screen coordinates.");
                    frames.Add(frame);
                    Tick(drop: outcome == "drop", geometry: outcome == "disappear" ? PlatformArray() : ledges);
                }
                Require(!Holding(), "The grip must end within the authored animation time.");
                if (outcome == "climb")
                    Require(frames.Count == poses.Length && surface.GetValue(body)!.ToString() == "Platform" && At().Y == top - side,
                        "Climbing must finish with feet at the actual ledge height.");
                else
                    Require(frames.Count == 1 && surface.GetValue(body)!.ToString() == "Air",
                        "Dropping or removing the ledge must release the grip.");
            }
        }
        finally { pet.Close(); }
    }

    private static Array PlatformArray(params (int Left, int Right, int Top)[] ledges)
    {
        var type = Desktop.GetType("StopwatchOverlay.Desktop.Platform.DesktopPetPlatform", throwOnError: true)!;
        var array = Array.CreateInstance(type, ledges.Length);
        for (int i = 0; i < ledges.Length; i++)
            array.SetValue(Activator.CreateInstance(type, ledges[i].Left, ledges[i].Right, ledges[i].Top), i);
        return array;
    }

    internal static void RunSkidTurn()
    {
        var type = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetMovement", true)!;
        var windowType = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetWindow", true)!;
        var window = (Window)Activator.CreateInstance(windowType, Internal, null, [null, 100], null)!;
        try
        {
            double[] ends = (double[])windowType.GetField("_skidFrameEnds", Internal)!.GetValue(window)!;
            Require(ends.Length == 5, "All four skid variants must supply five matching exposures.");
            var step = type.GetMethod("Step", Internal)!;
            var pose = type.GetProperty("Pose", Internal)!;
            var position = type.GetProperty("Position", Internal)!;
            var empty = PlatformArray();
            var platform = PlatformArray((0, 1200, 400));
            object NewBody(int y)
            {
                var body = Activator.CreateInstance(type, Internal, null,
                    [new PixelRect(0, 0, 1200, 640), 96, 1d, new PixelPoint(550, y)], null)!;
                type.GetProperty("SkidFrameEnds", Internal)!.SetValue(body, ends);
                return body;
            }
            foreach (int dir in new[] { -1, 1 })
            foreach (int fps in new[] { 30, 60, 120 })
            foreach (bool secondFoot in new[] { false, true })
            {
                object body = NewBody(544);
                void Tick(int axis) => step.Invoke(body, [1d / fps, axis, false, false, false, empty]);
                (string? Clip, int Frame) Pose() => ((string?, int))pose.GetValue(body)!;
                PixelPoint At() => (PixelPoint)position.GetValue(body)!;
                for (int i = 0; i < fps; i++) Tick(dir);
                for (int i = 0; i < fps && Pose().Frame != (secondFoot ? 4 : 0); i++) Tick(dir);
                Require(Pose() == ("control_walk_", secondFoot ? 4 : 0), "Approach must reach the requested foot.");
                int start = At().X;
                Tick(0);
                var observed = new HashSet<int>();
                string turn = secondFoot ? "control_skid_far_" : "control_skid_near_";
                int? plantX = null;
                for (int i = 0; i < fps; i++)
                {
                    Tick(-dir);
                    var (clip, index) = Pose();
                    if (clip != turn) break;
                    if (index == 0) Require((At().X - start) * dir > 0, "Brake must carry the incoming momentum.");
                    if (index is 1 or 2 or 3)
                    {
                        plantX ??= At().X;
                        Require(At().X == plantX, "The pivot must stay planted until push-off.");
                    }
                    Require(At().Y == 544, "A skid must hold the floor height.");
                    Call(window, "UpdateMovementPose", body);
                    string expected = turn + (dir == 1 ? "left" : "right");
                    Require(Equals(windowType.GetField("_animationName", Internal)!.GetValue(window), expected) &&
                        Equals(windowType.GetField("_frameIndex", Internal)!.GetValue(window), index),
                        "The live renderer must resolve both phase-specific clips.");
                    observed.Add(index);
                }
                Require(observed.SetEquals(Enumerable.Range(0, ends.Length)) && Pose().Clip == "control_walk_",
                    "The reversal must play every exposure and return to the outgoing gait.");
                int end = At().X;
                Tick(-dir);
                Require((At().X - end) * dir < 0, "The outgoing stride must follow the held direction.");
            }
            foreach (string action in new[] { "jump", "drop", "disappear", "release", "turn back", "tap", "pause" })
            {
                object body = NewBody(304);
                void Tick(int axis, bool jump = false, bool drop = false, Array? geometry = null) =>
                    step.Invoke(body, [1d / 60, axis, jump, jump, drop, geometry ?? platform]);
                string? Clip() => (((string?, int))pose.GetValue(body)!).Item1;
                for (int i = 0; i < (action == "tap" ? 4 : 42); i++) Tick(1);
                if (action == "pause") for (int i = 0; i < 10; i++) Tick(0);
                Tick(-1);
                if (action is "tap" or "pause")
                {
                    Require(Clip() == "control_walk_", "A quick tap or a turn from rest must respond immediately.");
                    continue;
                }
                Require(Clip()!.StartsWith("control_skid_"), "A grounded reversal should start the skid.");
                Tick(action switch { "turn back" => 1, "release" => 0, _ => -1 },
                    jump: action == "jump", drop: action == "drop", geometry: action == "disappear" ? empty : platform);
                Require(Clip() == (action switch { "jump" => "control_jump_", "drop" => "control_drop",
                    "disappear" => "control_fall_", "turn back" => "control_walk_", _ => null }),
                    $"The skid must immediately yield to {action}.");
            }
        }
        finally { window.Close(); }
    }

    internal static void RunJumpHeights()
    {
        var type = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetMovement", true)!;
        var step = type.GetMethod("Step", Internal)!;
        var position = type.GetProperty("Position", Internal)!;
        foreach (int fps in new[] { 30, 60, 120 })
        foreach (bool onLedge in new[] { false, true })
        {
            int startY = onLedge ? 390 : 544;
            var platforms = onLedge ? PlatformArray((220, 500, startY + 96)) : PlatformArray();
            int Height(double releaseAt, bool pressAgain = false)
            {
                var pet = Activator.CreateInstance(type, Internal, null,
                    [new PixelRect(0, 0, 640, 640), 96, 1d, new PixelPoint(256, startY)], null)!;
                int releaseTick = (int)Math.Round(fps * releaseAt);
                int highest = startY;
                int y = startY;
                for (int tick = 0; tick < 2 * fps; tick++)
                {
                    bool down = tick == 0 || (pressAgain && tick == releaseTick);
                    step.Invoke(pet, [1d / fps, 0, down, pressAgain || tick < releaseTick, false, platforms]);
                    y = ((PixelPoint)position.GetValue(pet)!).Y;
                    highest = Math.Min(highest, y);
                }
                Require(y == startY, "Luffy must land back on the surface he jumped from.");
                return startY - highest;
            }
            int[] heights = new[] { 0d, .12, .22, .32, .42, .65 }.Select(t => Height(t)).ToArray();
            Require(heights[0] is > 20 and < 65 && heights[^1] is > 195 and < 220 &&
                heights.Zip(heights.Skip(1), (a, b) => b > a).All(increasing => increasing),
                $"Jump heights must increase smoothly from tap to full hold at {fps} Hz: {string.Join(", ", heights)}.");
            Require(Height(.22, pressAgain: true) == heights[2],
                "Re-pressing in the air must not extend or restart a released jump.");
            Require(Height(2) == heights[^1], "Holding through landing must not start another jump.");
            if (fps == 60 && !onLedge) Console.WriteLine($"Jump heights at 60 Hz (DIPs): {string.Join(", ", heights)}");
        }
    }

    internal static void RunWaylandControlEntry()
    {
        if (!OperatingSystem.IsLinux()) return;
        string? previous = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        var type = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetWindow", true)!;
        var pet = (Window)Activator.CreateInstance(type, Internal, null, [null, 100], null)!;
        using var request = new CancellationTokenSource();
        try
        {
            pet.Show(); ClockOverlayChecks.Pump(180);
            Environment.SetEnvironmentVariable("XDG_SESSION_TYPE", "wayland");
            type.GetField("_monitorRequest", Internal)!.SetValue(pet, request);
            bool Controlling() => (bool)type.GetProperty("IsKeyboardControlled", Internal)!.GetValue(pet)!;
            Call(pet, "ToggleKeyboardControl");
            Require(!Controlling() && !request.IsCancellationRequested,
                "Normal Wayland control must wait for sharing and must not cancel an existing monitor choice.");
            Call(pet, "OnPetControlDeactivated", null, EventArgs.Empty);
            Require(!request.IsCancellationRequested, "The portal taking focus cancelled monitor sharing.");
            Call(pet, "StopKeyboardControl");
            Require(request.IsCancellationRequested && !Controlling(), "Cancelling sharing must not start floor-only control.");
            type.GetField("_monitorRequest", Internal)!.SetValue(pet, null);
            Call(pet, "ToggleKeyboardControlCore");
            Require(Controlling() && type.GetField("_sharedMonitor", Internal)!.GetValue(pet) == null,
                "Explicit floor-only control must remain available without sharing.");
            Call(pet, "ToggleKeyboardControl");
            Require(!Controlling(), "Toggling active Wayland control must stop rather than open a portal.");
        }
        finally { pet.Close(); Environment.SetEnvironmentVariable("XDG_SESSION_TYPE", previous); }
    }

    internal static void RunSharedMonitorPixels()
    {
        var source = new PixelRect(-1200, 100, 80, 18);
        var crop = new PixelRect(-1190, 103, 56, 12);
        var frame = new int[source.Width * source.Height];
        Array.Fill(frame, 0x112233);
        Array.Fill(frame, 0x405060, source.Width * 8, source.Width * (source.Height - 8));
        var bytes = new byte[frame.Length * 4];
        Buffer.BlockCopy(frame, 0, bytes, 0, bytes.Length);

        var pixels = new int[crop.Width * crop.Height];
        var reader = Desktop.GetType("StopwatchOverlay.Desktop.Platform.WaylandPetPixels", true)!
            .GetMethod("CopyPixels", BindingFlags.Static | BindingFlags.NonPublic)!;
        bool Copy(PixelRect region) => (bool)reader.Invoke(null, [source, bytes, region, pixels])!;
        Require(Copy(crop) && pixels[0] == 0x112233 && pixels[5 * crop.Width] == 0x405060,
            "The crop must preserve BGRx colors and start at the requested desktop coordinates.");
        Require(!Copy(new PixelRect(source.X - 1, source.Y, crop.Width, crop.Height)),
            "A stale sample cannot be used for a region outside its bounds.");

        var scanner = Desktop.GetType("StopwatchOverlay.Desktop.Platform.DesktopPetScreenEdges", true)!;
        var edges = PlatformArray();
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(edges.GetType().GetElementType()!))!;
        scanner.GetMethod("FindEdges", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [pixels, crop, 18, list]);
        var ledge = PlatformArray((crop.X, crop.Right, source.Y + 8)).GetValue(0);
        Require(list.Count == 1 && Equals(list[0], ledge), "A shared-monitor crop must produce a usable ledge at the painted boundary.");
    }

    internal static void RunPaintedEdges()
    {
        var scannerType = Desktop.GetType("StopwatchOverlay.Desktop.Platform.DesktopPetScreenEdges", true)!;
        var movement = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetMovement", true)!;
        var area = new PixelRect(0, 0, 320, 220);
        var start = new PixelPoint(128, 16);
        nint dc = 0, bitmap = 0, previous = 0;
        bool dividerVisible = true;
        try
        {
            Func<PixelRect, int[], bool> read;
            if (OperatingSystem.IsWindows())
            {
                // A private memory DC exercises the actual BitBlt path without copying the user's screen.
                dc = CreateCompatibleDC(0);
                bitmap = CreateBitmap(area.Width, area.Height, 1, 1, 0);
                previous = SelectObject(dc, bitmap);
                Require(dc != 0 && bitmap != 0 && previous != 0, "Could not create the painted fixture.");
                var reader = Desktop.GetType("StopwatchOverlay.Desktop.Platform.WindowsPetPixels", true)!
                    .GetMethod("ReadFromDC", BindingFlags.Static | BindingFlags.NonPublic)!;
                read = (region, pixels) =>
                {
                    if (!PatBlt(dc, 0, 0, 320, 220, 0x00000042)) return false;
                    if (dividerVisible && !PatBlt(dc, 95, 98, 115, 1, 0x00FF0062)) return false;
                    if (!PatBlt(dc, 70, 145, 180, 34, 0x00FF0062) ||
                        !PatBlt(dc, 144, 62, 2, 28, 0x00FF0062)) return false;
                    return (bool)reader.Invoke(null, [dc, region, pixels])!;
                };
            }
            else
            {
                read = (region, pixels) =>
                {
                    for (int y = 0; y < region.Height; y++)
                        for (int x = 0; x < region.Width; x++)
                        {
                            int sx = region.X + x, sy = region.Y + y;
                            bool lit = (dividerVisible && sy == 98 && sx is >= 95 and < 210) ||
                                (sy is >= 145 and < 179 && sx is >= 70 and < 250) ||
                                (sy is >= 62 and < 90 && sx is >= 144 and < 146);
                            pixels[y * region.Width + x] = lit ? 0xFFFFFF : 0;
                        }
                    return true;
                };
            }

            var scanner = Activator.CreateInstance(scannerType, BindingFlags.Public | Internal, null, [read], null)!;
            var scan = scannerType.GetMethod("Update", Internal)!;
            var sampleTime = scannerType.GetField("_lastSample", Internal)!;
            int side = 32;
            var pet = Activator.CreateInstance(movement, Internal, null, [area, 32, 1d, start], null)!;
            var step = movement.GetMethod("Step", Internal)!;
            PixelPoint At() => (PixelPoint)movement.GetProperty("Position", Internal)!.GetValue(pet)!;
            void Fall(bool drop = false)
            {
                for (int i = 0; i < 80; i++)
                {
                    var edges = scan.Invoke(scanner, [area, At(), side, 1d]);
                    step.Invoke(pet, [1d / 60, 0, false, false, i == 0 && drop, edges]);
                }
            }
            Fall();
            Require(At().Y + 32 == 98, $"Luffy's feet missed the single-pixel divider (feet at {At().Y + 32}).");
            ClockOverlayChecks.Pump(100);
            Fall();
            Require(At().Y + 32 == 98, "A fresh sample taken at foot level lost the divider.");
            for (int i = 0; i < 8; i++)
                step.Invoke(pet, [1d / 60, 1, false, false, false, scan.Invoke(scanner, [area, At(), 32, 1d])]);
            Require(At().X > start.X + 25 && At().Y + 32 == 98, "Luffy must walk along the painted line.");
            Fall(drop: true);
            Require(At().Y + 32 == 145, "Dropping must clear both sides of the divider and land on the panel.");
            dividerVisible = false;
            pet = Activator.CreateInstance(movement, Internal, null, [area, 32, 1d, start], null)!;
            ClockOverlayChecks.Pump(100);
            Fall();
            Require(At().Y + 32 == 145, "An erased divider or short vertical stroke must not catch Luffy.");
            // A long dark-theme separator can be only a few RGB levels above its background.
            Func<PixelRect, int[], bool> faintLine = (region, pixels) =>
            {
                Array.Fill(pixels, 0x202020);
                int row = 111 - region.Y;
                if (row >= 0 && row < region.Height) Array.Fill(pixels, 0x272727, row * region.Width, region.Width);
                return true;
            };
            scanner = Activator.CreateInstance(scannerType, BindingFlags.Public | Internal, null, [faintLine], null)!;
            pet = Activator.CreateInstance(movement, Internal, null, [area, 32, 1d, start], null)!;
            Fall();
            Require(At().Y + 32 == 111, "A long, low-contrast divider should support Luffy.");

            bool trackVisible = true;
            Func<PixelRect, int[], bool> videoTrack = (region, pixels) =>
            {
                for (int y = 0; y < region.Height; y++)
                {
                    int row = region.Y + y;
                    int color = trackVisible && row is >= 112 and < 118 ? 0xBCBCBC : 0xFCFCFC;
                    Array.Fill(pixels, color, y * region.Width, region.Width);
                    if (At().Y + side == 112 && row is 110 or 111)
                        Array.Fill(pixels, 0x5F3120, y * region.Width + At().X + 6 - region.X, 20);
                }
                return true;
            };
            scanner = Activator.CreateInstance(scannerType, BindingFlags.Public | Internal, null, [videoTrack], null)!;
            pet = Activator.CreateInstance(movement, Internal, null, [area, side, 1d, start], null)!;
            Fall();
            Require(At().Y + side == 112, "Luffy must land on the top of the video progress bar.");
            for (int sample = 0; sample < 3; sample++)
            {
                ClockOverlayChecks.Pump(90);
                Fall();
                Require(At().Y + side == 112, "Covered feet must stay on the top of the progress bar after a fresh scan.");
            }
            trackVisible = false;
            ClockOverlayChecks.Pump(90);
            Fall();
            Require(At().Y + side == area.Bottom, "A progress bar that fades away must release Luffy.");

            bool panelVisible = true;
            Func<PixelRect, int[], bool> shadowedPanel = (region, pixels) =>
            {
                for (int y = 0; y < region.Height; y++)
                {
                    int row = region.Y + y;
                    int color = panelVisible ? row switch
                    {
                        95 => 0x686868, 96 => 0x606060, 97 => 0x585858, >= 98 => 0xCCCCCC, _ => 0x707070
                    } : 0xCCCCCC;
                    Array.Fill(pixels, color, y * region.Width, region.Width);
                }
                // Simulate the sandal covering the reference row while Luffy stands on the line.
                if (region.Y == 97) Array.Fill(pixels, 0x151515, At().X + 6 - region.X, 22);
                return true;
            };
            scanner = Activator.CreateInstance(scannerType, BindingFlags.Public | Internal, null, [shadowedPanel], null)!;
            pet = Activator.CreateInstance(movement, Internal, null, [area, 32, 1d, start], null)!;
            Fall();
            Require(At().Y + 32 == 98, "The solid panel border must win over the shadow above it.");
            ClockOverlayChecks.Pump(100);
            Fall();
            Require(At().Y + 32 == 98, "A sandal covering the edge must retain its support.");
            panelVisible = false;
            ClockOverlayChecks.Pump(100);
            Fall();
            Require(At().Y + 32 == area.Bottom, "An erased edge must not survive as a phantom sandal-shaped ledge.");

            var slideStart = new PixelPoint(128, 12);
            panelVisible = true;
            bool sandalsVisible = false;
            Func<PixelRect, int[], bool> slide = (region, pixels) =>
            {
                var location = At();
                bool obscured = sandalsVisible && location.Y + side == 98;
                for (int y = 0; y < region.Height; y++)
                    for (int x = 0; x < region.Width; x++)
                    {
                        int sx = region.X + x, sy = region.Y + y;
                        int top = sx % 4 == 0 ? 99 : 98;
                        bool inCard = panelVisible && sx is >= 156 and < 280 && sy >= top && sy < 145;
                        if (obscured && sy is 96 or 97 && sx >= location.X + 16 && sx < location.X + 48)
                            pixels[y * region.Width + x] = 0x333333;
                        else
                            pixels[y * region.Width + x] = inCard ? 0xE2E4E7 : 0xFFFFFF;
                    }
                return true;
            };
            scanner = Activator.CreateInstance(scannerType, BindingFlags.Public | Internal, null, [slide], null)!;
            side = 64;
            pet = Activator.CreateInstance(movement, Internal, null, [area, side, 1d, slideStart], null)!;
            Fall();
            Require(At().Y + 64 == 98, "A slide border with one-pixel variation must support a landing.");
            sandalsVisible = true;
            for (int sample = 0; sample < 3; sample++)
            {
                sampleTime.SetValue(scanner, 0L);
                Fall();
                Require(At().Y + 64 == 98, "A border visible on only one side must still hold Luffy after a fresh scan.");
            }
            for (int frame = 0; frame < 25; frame++)
            {
                if (frame % 5 == 0) sampleTime.SetValue(scanner, 0L);
                step.Invoke(pet, [1d / 60, 1, false, false, false, scan.Invoke(scanner, [area, At(), side, 1d])]);
                Require(At().Y + 64 == 98, "A painted ledge must keep supporting Luffy as the scan follows his run.");
            }
            Require(At().X > slideStart.X + 90, "Luffy must run beyond the originally confirmed border.");
            panelVisible = false;
            sampleTime.SetValue(scanner, 0L);
            Fall();
            Require(At().Y + 64 == area.Bottom, "Luffy must fall when the slide border is erased.");
        }
        finally
        {
            if (previous != 0) SelectObject(dc, previous);
            if (bitmap != 0) DeleteObject(bitmap);
            if (dc != 0) DeleteDC(dc);
        }
    }

    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, nint bits);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool PatBlt(nint dc, int x, int y, int width, int height, uint operation);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);

    internal static void RunKeys()
    {
        Require(!ShortcutCommandMap.TryGetAction('4', out _), "The timer leader must leave 4 unassigned by default.");
        var settings = new AppSettings();
        settings.CommandModeKeys[ShortcutAction.ControlDesktopPet] = '4';
        settings.CommandModeKeys[ShortcutAction.Lap] = '4';
        settings.EnsureCommandModeKeys();
        Require(!settings.CommandModeKeys.ContainsKey(ShortcutAction.ControlDesktopPet) &&
            settings.CommandModeKeys[ShortcutAction.Lap] == '4',
            "Removing the old Luffy chord must preserve a custom timer binding using 4.");

        if (!OperatingSystem.IsWindows()) return;
        using var service = (SharpHookHotKeyService)Activator.CreateInstance(typeof(SharpHookHotKeyService),
            Internal, null, [false], null)!;
        var handlerField = typeof(SharpHookHotKeyService).GetField("_petKeyHandler", Internal)!;
        var onKey = typeof(SharpHookHotKeyService).GetMethod("OnWindowsKey", Internal)!;
        var received = new List<bool>();
        handlerField.SetValue(service, (Func<uint, bool, bool>)((key, down) =>
        {
            if (key != 0x25) return false;
            received.Add(down);
            return true;
        }));
        bool Key(uint key, bool pressed, uint modifiers = 0) => (bool)onKey.Invoke(service, [key, pressed, modifiers])!;
        Require(!Key(0x25, true, Shortcut.MOD_CONTROL) && !Key(0x25, false), "Modified keys must reach the foreground app.");
        Require(!Key('X', true) && !Key('X', false), "Unrelated typing must reach the foreground app.");
        Require(Key(0x25, true) && Key(0x25, true) && Key(0x25, false) && received.SequenceEqual([true, false]),
            "A held movement key must have one press and release, both consumed.");
        Require(Key(0x25, true), "Supported control key should be captured.");
        handlerField.SetValue(service, null);
        Require(Key(0x25, true) && Key(0x25, false) && !Key(0x25, true) && !Key(0x25, false),
            "Finishing play must consume the remainder of an active press and let the next press through.");
    }

    internal static void RunSoleAlignment()
    {
        var oldPosition = System.Text.Json.JsonSerializer.Deserialize<DesktopPetPosition>("""{"X":80,"Y":80}""");
        Require(oldPosition is { X: 80, Y: 80, FeetAligned: false }, "Existing dragged positions must retain their original placement.");
        var grounded = oldPosition! with { FeetAligned = true };
        var saved = System.Text.Json.JsonSerializer.Serialize(grounded);
        var type = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetWindow", true)!;
        var pet = (Window)Activator.CreateInstance(type, Internal, null, [System.Text.Json.JsonSerializer.Deserialize<DesktopPetPosition>(saved), 100], null)!;
        try
        {
            pet.Show();
            foreach (int percent in new[] { 50, 100, 200 })
            {
                Call(pet, "SetDisplaySize", percent);
                ClockOverlayChecks.Pump(60);
                foreach (string pose in new[] { "idle", "control_walk_left", "control_walk_right", "control_land_left",
                    "control_land_right", "control_vertical", "control_drop", "control_settle",
                    "control_skid_near_left", "control_skid_near_right", "control_skid_far_left", "control_skid_far_right",
                    "control_tumble_left", "control_tumble_right" })
                {
                    Call(pet, "Play", pose);
                    bool tumble = pose.StartsWith("control_tumble_");
                    int count = tumble ? ((double[])type.GetField("_tumbleFrameEnds", Internal)!.GetValue(pet)!).Length :
                        pose.StartsWith("control_skid_") ? 5 : pose.StartsWith("control_walk") ? 8 : pose == "idle" ? 4 :
                        pose is "control_vertical" or "control_drop" ? 1 : 2;
                    for (int i = 0; i < count; i++)
                    {
                        type.GetField("_frameIndex", Internal)!.SetValue(pet, i);
                        Call(pet, "PresentFrame");
                        foreach (double scale in new[] { 1d, 1.25, 1.5 })
                        {
                            int side = (int)Math.Round(pet.Height * scale);
                            using var image = new RenderTargetBitmap(new PixelSize(side, side), new Vector(96 * scale, 96 * scale));
                            image.Render((Control)pet.Content!);
                            // Count visible sandal pixels in the final physical row of the overlay.
                            var row = GC.AllocateArray<byte>(side * 8, pinned: true);
                            image.CopyPixels(new PixelRect(0, side - 2, side, 2), Marshal.UnsafeAddrOfPinnedArrayElement(row, 0), row.Length, side * 4);
                            bool planted = Enumerable.Range(0, side).Any(x => row[(side + x) * 4 + 3] >= 48);
                            bool flight = tumble ? i == count - 1 : pose.StartsWith("control_walk") && i % 4 == 3;
                            Require(planted != flight,
                                $"Unexpected sandal contact in {pose} frame {i}, size {percent}%, scale {scale}.");
                        }
                    }
                }
            }
        }
        finally { pet.Close(); }
    }

    internal static void RunInstalledLayout()
    {
        var settings = new AppSettings
        {
            ThemeMode = AppThemeCatalog.Nika,
            DesktopPetSizePercent = 137,
            DesktopPetUseWasd = true,
            UiScalePercent = 90
        };
        settings.TodoAppearance.Profile = "pixel";
        Desktop.GetType("StopwatchOverlay.Desktop.ThemeResources")!
            .GetMethod("ApplyApplication", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [settings.ThemeMode]);
        DeleteTodoNativeChecks.Desktop("DesktopPageAppearance", "Initialize", settings);
        var controller = (ControllerWindow)Activator.CreateInstance(typeof(ControllerWindow), Internal, null, [settings], null)!;
        try
        {
            controller.Show();
            Call(controller, "SetDesktopPetVisible", true);
            controller.Hide();
            var pet = (Window)controller.GetType().GetField("_desktopPet", Internal)!.GetValue(controller)!;
            var area = pet.Screens.Primary!.WorkingArea;
            var size = PixelSize.FromSize(pet.ClientSize, pet.RenderScaling);
            pet.Position = new PixelPoint(area.X, area.Bottom - size.Height);
            ClockOverlayChecks.Pump(100);
            var popup = (Popup)pet.GetType().GetField("_toolsPopup", Internal)!.GetValue(pet)!;
            var panel = (Control)popup.Child!;
            bool IsPanelOnScreen()
            {
                return popup.IsOpen && TopLevel.GetTopLevel(panel)?.TryGetPlatformHandle()?.Handle != null
                    && area.Contains(panel.PointToScreen(default))
                    && area.Contains(panel.PointToScreen(new Point(panel.Bounds.Width - 1, panel.Bounds.Height - 1)));
            }
            void OpenTodos()
            {
                Call(controller, "OnHotKeyPressed", null, ShortcutAction.PetCommandLeader);
                ClockOverlayChecks.Pump(90);
                Call(controller, "OnCommandKeyPressed", null, ShortcutCommandMap.VK_KEY_T);
                ClockOverlayChecks.Pump(300);
            }

            // Windows can see the cursor over the pet while Avalonia has no hit for the current frame.
            ((Avalonia.Threading.DispatcherTimer)pet.GetType().GetField("_lookTimer", Internal)!.GetValue(pet)!).Stop();
            Call(pet, "UpdateNativeToolPointer", pet.TryGetPlatformHandle()!.Handle);
            ClockOverlayChecks.Pump(450);
            bool nativeHoverOpened = IsPanelOnScreen();

            OpenTodos();
            Require(IsPanelOnScreen() && panel.FindControl<Control>("TodoPane")!.IsVisible, "The shortcut must open Todos on screen.");
            // A focus change on the pet must not close a panel opened with a global shortcut.
            var deactivated = typeof(WindowBase).GetField(nameof(WindowBase.Deactivated), Internal)!;
            ((EventHandler)deactivated.GetValue(pet)!).Invoke(pet, EventArgs.Empty);
            ClockOverlayChecks.Pump(100);
            bool todoKeptOpen = IsPanelOnScreen() && panel.FindControl<Control>("TodoPane")!.IsVisible;

            Require(nativeHoverOpened && todoKeptOpen,
                $"Native hover must open the toolbar and the shortcut must survive deactivation (hover={nativeHoverOpened}, shortcut={todoKeptOpen}).");
            var observer = pet.GetType().GetField("_toolsOutsideClicks", Internal)!.GetValue(pet)!;
            var hook = (Delegate)observer.GetType().GetField("_callback", Internal)!.GetValue(observer)!;
            var data = GC.AllocateArray<int>(8, pinned: true);
            void PressAt(PixelPoint position)
            {
                data[0] = position.X;
                data[1] = position.Y;
                hook.DynamicInvoke(0, (nint)0x0201, Marshal.UnsafeAddrOfPinnedArrayElement(data, 0));
                ClockOverlayChecks.Pump(50);
            }
            PressAt(panel.PointToScreen(new Point(panel.Bounds.Width / 2, panel.Bounds.Height / 2)));
            Require(IsPanelOnScreen(), "A click inside the pinned panel must keep it open.");
            PressAt(new PixelPoint(area.Right - 1, area.Bottom - 1));
            Require(!popup.IsOpen, "An outside click must dismiss the pinned panel.");
            foreach (int scale in new[] { 70, 100, 125, 90 })
            {
                settings.UiScalePercent = scale;
                DeleteTodoNativeChecks.Desktop("DesktopPageAppearance", "Apply", settings, true);
                ClockOverlayChecks.Pump(60);
                VerifyPunchBody(pet);
            }
        }
        finally
        {
            controller.Close();
            DeleteTodoNativeChecks.Desktop("DesktopPageAppearance", "Shutdown");
        }
    }

    private static void VerifyPunchBody(Window pet)
    {
        var type = pet.GetType();
        type.GetField("_feetAligned", Internal)!.SetValue(pet, true);
        Call(pet, "ToggleKeyboardControlCore");
        foreach (bool left in new[] { false, true })
        {
            Call(pet, "Play", "pistol_hit");
            type.GetField("_frameIndex", Internal)!.SetValue(pet, 22);
            Call(pet, "PresentFrame");
            Call(pet, "LaunchManualPunch", left ? new Point(-250, 50) : new Point(400, -250), Environment.TickCount64);
            var sprite = (Image)type.GetField("_sprite", Internal)!.GetValue(pet)!;
            using var body = new RenderTargetBitmap(PixelSize.FromSize(pet.ClientSize, pet.RenderScaling),
                new Vector(96 * pet.RenderScaling, 96 * pet.RenderScaling));
            body.Render((Control)pet.Content!);
            var pixels = GC.AllocateArray<byte>(body.PixelSize.Width * body.PixelSize.Height * 4, pinned: true);
            body.CopyPixels(new PixelRect(body.PixelSize), Marshal.UnsafeAddrOfPinnedArrayElement(pixels, 0),
                pixels.Length, body.PixelSize.Width * 4);
            byte Alpha(int x, int y)
            {
                var location = sprite.PointToScreen(new Point(x * sprite.Bounds.Width / 256, y * sprite.Bounds.Height / 256))
                    - pet.PointToScreen(default);
                return pixels[(location.Y * body.PixelSize.Width + location.X) * 4 + 3];
            }
            Require(Alpha(127, 131) > 200 && Alpha(65, 169) > 200, "The punch must preserve the mouth and rear hand.");
            for (int y = 130; y < 162; y++)
                for (int x = 170; x < 249; x++)
                    Require(Alpha(x, y) < 10, $"A second horizontal arm remains at {x},{y}.");
        }
        Call(pet, "StopKeyboardControl");
    }

    internal static void RunPetControls()
    {
        var settings = new AppSettings();
        var controller = (ControllerWindow)Activator.CreateInstance(typeof(ControllerWindow), Internal, null, [settings], null)!;
        var previousHook = PlatformServices.HotKey;
        using var nativeHook = OperatingSystem.IsWindows() ? new SharpHookHotKeyService() : null;
        if (nativeHook != null) PlatformServices.HotKey = nativeHook;
        try
        {
            controller.Show();
            if (nativeHook != null) Call(controller, "InitializePlatformServices");
            void PetChord(uint key)
            {
                if (nativeHook != null)
                {
                    var leader = AppSettings.PetLeaderShortcut;
                    Call(nativeHook, "OnWindowsKey", leader.VirtualKey, true, leader.Modifiers);
                    Call(nativeHook, "OnWindowsKey", leader.VirtualKey, false, 0u);
                    Require((bool)Call(nativeHook, "OnWindowsKey", key, true, 0u)!,
                        "Win+F4 must capture the follow-up key immediately.");
                    Call(nativeHook, "OnWindowsKey", key, false, 0u);
                }
                else
                {
                    Call(controller, "OnHotKeyPressed", null, ShortcutAction.PetCommandLeader);
                    Call(controller, "OnCommandKeyPressed", null, key);
                }
                ClockOverlayChecks.Pump(80);
            }
            PetChord(ShortcutCommandMap.VK_ESCAPE);
            Require(!settings.DesktopPetVisible, "Escape must cancel the Luffy shortcut.");
            PetChord(ShortcutCommandMap.VK_KEY_O);
            Require(settings.DesktopPetVisible, "Win+F4, O must show Luffy.");
            PetChord(ShortcutCommandMap.VK_KEY_O);
            Require(!settings.DesktopPetVisible, "Win+F4, O must hide Luffy.");
            Call(controller, "OnCommandKeyPressed", null, ShortcutCommandMap.VK_KEY_O);
            ClockOverlayChecks.Pump(40);
            Require(!settings.DesktopPetVisible, "An O outside the shortcut sequence must leave Luffy hidden.");

            Call(controller, "OnHotKeyPressed", null, ShortcutAction.CommandLeader);
            ClockOverlayChecks.Pump(40);
            Call(controller, "OnCommandKeyPressed", null, (uint)'4');
            ClockOverlayChecks.Pump(80);
            Require(!settings.DesktopPetVisible, "Win+F2, 4 must leave Luffy hidden.");

            var petField = controller.GetType().GetField("_desktopPet", Internal)!;
            PetChord(ShortcutCommandMap.VK_KEY_S);
            var stopwatchPet = (Window)petField.GetValue(controller)!;
            var popup = (Popup)stopwatchPet.GetType().GetField("_toolsPopup", Internal)!.GetValue(stopwatchPet)!;
            var panel = (Control)popup.Child!;
            var timerPane = panel.FindControl<StackPanel>("TimerPane")!;
            var todoPane = panel.FindControl<Control>("TodoPane")!;
            Require(settings.DesktopPetVisible && popup.IsOpen &&
                timerPane.IsVisible && !todoPane.IsVisible && !string.IsNullOrEmpty(panel.FindControl<TextBlock>("Clock")!.Text),
                "Win+F4, S must reveal Luffy and open the live stopwatch.");
            var popupRoot = TopLevel.GetTopLevel(panel)!;
            RunningClocksChecks.Pointer(popupRoot, panel.FindControl<Button>("Time")!, RawPointerEventType.Move);
            RunningClocksChecks.Pointer(popupRoot, panel, RawPointerEventType.LeaveWindow);
            ClockOverlayChecks.Pump(520);
            Require(popup.IsOpen, "Leaving the keyboard-opened panel with the mouse must keep it open.");

            PetChord(ShortcutCommandMap.VK_KEY_T);
            Require(popup.IsOpen && todoPane.IsVisible && !timerPane.IsVisible &&
                panel.FindControl<TextBlock>("TodoEmpty") is { IsVisible: true, Text: "Choose a notes folder in Settings." },
                "Win+F4, T must replace the stopwatch with the pet todo list.");
            PetChord(ShortcutCommandMap.VK_KEY_T);
            Require(!popup.IsOpen && stopwatchPet.IsVisible, "Repeating the todo chord must close the panel.");
            PetChord(ShortcutCommandMap.VK_KEY_S);
            panel.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = PetKey.Escape });
            Require(!popup.IsOpen, "Escape within the panel must close it.");
            PetChord(ShortcutCommandMap.VK_KEY_O);

            PetChord(ShortcutCommandMap.VK_KEY_G);
            var pet = (Window)petField.GetValue(controller)!;
            bool Controlling() => (bool)pet.GetType().GetProperty("IsKeyboardControlled", Internal)!.GetValue(pet)!;
            Require(Controlling() && pet.IsVisible, "Win+F4, G must reveal Luffy and enable play.");
            PetChord(ShortcutCommandMap.VK_KEY_G);
            Require(!Controlling() && pet.IsVisible, "Win+F4, G must also end play.");
            PetChord(ShortcutCommandMap.VK_KEY_G);
            bool KeyEvent(PetKey key, uint virtualKey, bool pressed)
            {
                if (nativeHook != null)
                    return (bool)Call(nativeHook, "OnWindowsKey", virtualKey, pressed, 0u)!;
                var args = new KeyEventArgs { RoutedEvent = pressed ? InputElement.KeyDownEvent : InputElement.KeyUpEvent, Key = key };
                pet.RaiseEvent(args);
                return args.Handled;
            }
            Require(Controlling(), "Win+F4, G must re-enter play.");
            var before = pet.Position;
            Require(KeyEvent(PetKey.Space, 0x20, true), "Game mode must capture Space.");
            KeyEvent(PetKey.Space, 0x20, false);
            WaitUntil(() => (bool)pet.GetType().GetProperty("IsPunching", Internal)!.GetValue(pet)!);
            if (OperatingSystem.IsLinux())
            {
                // Let the window manager process the arm overlay before testing the next movement key.
                pet.GetType().GetField("_frameIndex", Internal)!.SetValue(pet, 21);
                bool active = pet.IsActive;
                Call(pet, "AdvanceFrame");
                var arm = (Window)pet.GetType().GetField("_armWindow", Internal)!.GetValue(pet)!;
                var origin = arm.Position;
                ClockOverlayChecks.Pump(100);
                Require(Controlling() && arm.IsVisible && !arm.IsActive && (!active || pet.IsActive),
                    $"The arm must not take keyboard focus (control={Controlling()}, pet={pet.IsActive}, arm={arm.IsActive}).");
                Require(arm.Position == origin, $"The window manager moved the punch arm from {origin} to {arm.Position}.");
            }
            Require(KeyEvent(PetKey.Left, 0x25, true), $"Luffy did not handle the left arrow (active={Controlling()}).");
            WaitUntil(() => pet.Position.X < before.X);
            KeyEvent(PetKey.Left, 0x25, false);
            Require(pet.Position.X < before.X, $"The left arrow must move Luffy left (before={before}, after={pet.Position}, active={Controlling()}).");
            KeyEvent(PetKey.Escape, 0x1B, true);
            WaitUntil(() => !Controlling() && settings.DesktopPetPosition?.X == pet.Position.X);
            KeyEvent(PetKey.Escape, 0x1B, false);
            Require(!Controlling() && settings.DesktopPetPosition?.X == pet.Position.X, "Esc must end play and save Luffy's location.");

            var menu = pet.ContextMenu!;
            Call(controller, "PopulateDesktopPetMenu", menu);
            var keys = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Movement keys"));
            keys.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "WASD"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(settings.DesktopPetUseWasd, "The context menu did not save WASD.");
            var mouse = new Avalonia.Input.Pointer(9, PointerType.Mouse, true);
            TodoReorderChecks.Press(pet, mouse, pet);
            TodoReorderChecks.Release(pet, mouse, pet, new Point(48, 48));
            Require(Controlling(), "Clicking without dragging must enable keyboard play.");
            var screen = pet.Screens.ScreenFromVisual(pet) ?? pet.Screens.Primary!;
            int clientBottom = pet.PointToScreen(new Point(0, pet.ClientSize.Height)).Y;
            pet.Position = new PixelPoint(screen.WorkingArea.X + screen.WorkingArea.Width / 2,
                screen.WorkingArea.Bottom - (clientBottom - pet.Position.Y));
            ClockOverlayChecks.Pump(40);
            before = pet.Position;
            KeyEvent(PetKey.Left, 0x25, true);
            ClockOverlayChecks.Pump(70);
            KeyEvent(PetKey.Left, 0x25, false);
            Require(pet.Position == before, "The arrow keys must yield to the selected WASD layout.");
            Require(KeyEvent(PetKey.A, 'A', true), "Luffy did not handle A in WASD mode.");
            WaitUntil(() => pet.Position.X < before.X);
            KeyEvent(PetKey.A, 'A', false);
            Require(pet.Position.X < before.X, "The chosen A key must move Luffy left.");
            if (nativeHook != null)
            {
                Require(KeyEvent(PetKey.D, 'D', true), "D must be held before the outside click.");
                Call(controller, "PopulateDesktopPetMenu", menu);
                var stopItem = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Stop controlling Luffy (Esc)"));
                var observer = pet.GetType().GetField("_windowsClicks", Internal)!.GetValue(pet)!;
                var hook = (Delegate)observer.GetType().GetField("_callback", Internal)!.GetValue(observer)!;
                // Run the installed observer against an outside point, without injecting system input.
                var point = GC.AllocateArray<int>(8, pinned: true);
                point[0] = before.X - 300;
                point[1] = before.Y - 200;
                var data = Marshal.UnsafeAddrOfPinnedArrayElement(point, 0);
                hook.DynamicInvoke(0, (nint)0x0200, data);
                Require(Controlling(), "Moving the mouse outside must not leave play.");
                hook.DynamicInvoke(0, (nint)0x0201, data);
                Require(!KeyEvent(PetKey.A, 'A', true), "The clicked app must immediately receive new movement-key presses.");
                KeyEvent(PetKey.A, 'A', false);
                WaitUntil(() => !Controlling());
                Require(!Controlling() && settings.DesktopPetPosition == new DesktopPetPosition(pet.Position.X, pet.Position.Y) { FeetAligned = true },
                    "Outside press must exit and save the grounded position with the sandals still aligned.");
                stopItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Require(!Controlling(), "Clicking the open Stop menu item must not re-enter play after dismissal.");
                Require(KeyEvent(PetKey.D, 'D', false), "A key already owned by the pet must finish cleanly.");
                Require(!KeyEvent(PetKey.D, 'D', true) && !KeyEvent(PetKey.D, 'D', false), "The next D must reach the clicked app.");
                Call(pet, "ToggleKeyboardControl");
            }
            KeyEvent(PetKey.Escape, 0x1B, true);
            WaitUntil(() => !Controlling());
            KeyEvent(PetKey.Escape, 0x1B, false);
            Require(!Controlling(), "Escape must end WASD play too.");
        }
        finally
        {
            controller.Close();
            PlatformServices.HotKey = previousHook;
        }
    }

    internal static void RunLocomotionPlayback()
    {
        var type = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetWindow", true)!;
        var pet = (Window)Activator.CreateInstance(type, Internal, null, [null, 100], null)!;
        var motion = Desktop.GetType("StopwatchOverlay.Desktop.Views.DesktopPetMovement", true)!;
        var runner = Activator.CreateInstance(motion, Internal, null,
            [new PixelRect(0, 0, 1200, 700), 96, 1d, new PixelPoint(550, 604)], null)!;
        var step = motion.GetMethod("Step", Internal)!;
        var pose = motion.GetProperty("Pose", Internal)!;
        var empty = PlatformArray();
        var cel = type.GetField("_frameIndex", Internal)!;
        var clip = type.GetField("_animationName", Internal)!;
        var art = (Image)type.GetField("_sprite", Internal)!.GetValue(pet)!;
        var drawings = new HashSet<PixelRect>();
        try
        {
            pet.Show();
            type.GetField("_movement", Internal)!.SetValue(pet, runner);
            for (int tick = 0; tick < 240; tick++)
            {
                int direction = tick < 120 ? 1 : -1;
                step.Invoke(runner, [1d / 60, direction, tick is 35 or 155, true, false, empty]);
                Call(pet, "UpdateMovementPose", runner);
                var (name, index) = ((string?, int))pose.GetValue(runner)!;
                string expected = name + (direction == 1 ? "right" : "left");
                Require(Equals(clip.GetValue(pet), expected) && Equals(cel.GetValue(pet), index),
                    $"Movement selected {expected} cel {index}, but the pet displayed {clip.GetValue(pet)} cel {cel.GetValue(pet)}.");
                var displayed = ((CroppedBitmap)art.Source!).SourceRect;
                drawings.Add(displayed);
                Call(pet, "AdvanceFrame");
                Require(((CroppedBitmap)art.Source!).SourceRect == displayed,
                    "The idle animation timer must not advance a physics-driven pose.");
            }
            Require(drawings.Count == 32, $"Expected all 32 distinct locomotion drawings, saw {drawings.Count}.");
        }
        finally { pet.Close(); }
    }

    private static object? Call(object target, string name, params object?[] args) =>
        target.GetType().GetMethod(name, Internal)!.Invoke(target, args);

    private static void WaitUntil(Func<bool> condition)
    {
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && wait.Elapsed < TimeSpan.FromSeconds(2)) ClockOverlayChecks.Pump(35);
    }

    internal static void RunWindowsPlatforms()
    {
        if (!OperatingSystem.IsWindows()) return;
        var type = Desktop.GetType("StopwatchOverlay.Desktop.Platform.WindowsPetPlatforms", throwOnError: true)!;
        var capture = type.GetMethod("CaptureWindows", BindingFlags.Static | BindingFlags.NonPublic)!;
        var edits = type.GetMethod("CaptureControls", BindingFlags.Static | BindingFlags.NonPublic)!;
        var box = new TextBox { Width = 260, Height = 44, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        var window = new Window { Width = 460, Height = 315, Content = box, ShowInTaskbar = false };
        try
        {
            window.Show();
            ClockOverlayChecks.Pump(180);
            nint hwnd = window.TryGetPlatformHandle()!.Handle;
            var area = (window.Screens.ScreenFromVisual(window) ?? window.Screens.Primary)!.WorkingArea;
            var native = (Array)capture.Invoke(null, [area, (nint)0])!;
            Require(native.Cast<object>().Any(entry => (nint)entry.GetType().GetProperty("Handle")!.GetValue(entry)! == hwnd),
                "The Windows geometry source missed a visible top-level window.");
            var top = box.PointToScreen(default);
            bool seen = false;
            for (int attempt = 0; attempt < 3 && !seen; attempt++)
            {
                var task = Task.Run(() => (PixelRect[]?)edits.Invoke(null, [hwnd]));
                WaitUntil(() => task.IsCompleted);
                Require(task.IsCompleted, "UI Automation did not respond for the fixture within two seconds.");
                var bounds = task.GetAwaiter().GetResult();
                seen = bounds?.Any(rect => Math.Abs(rect.Y - top.Y) <= 6 && rect.Width >= box.Width - 6) == true;
            }
            Require(seen, $"UI Automation did not expose the TextBox at {top} as a platform.");

            var menu = new ContextMenu { Items = { new MenuItem { Header = "Desktop platform check" } } };
            menu.Open(box);
            ClockOverlayChecks.Pump(160);
            try
            {
                var menuTop = menu.PointToScreen(default);
                var popups = (Array)capture.Invoke(null, [area, (nint)0])!;
                Require(popups.Cast<object>().Any(entry =>
                {
                    var rect = (PixelRect)entry.GetType().GetProperty("Bounds")!.GetValue(entry)!;
                    return Math.Abs(rect.Y - menuTop.Y) <= 12 && rect.Height >= menu.Bounds.Height - 6;
                }), "The Windows geometry source missed the open context menu.");
            }
            finally { menu.Close(); }
        }
        finally { window.Close(); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
