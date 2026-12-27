using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using StopwatchOverlay.Platform;

namespace StopwatchOverlay.Desktop.Views;

internal sealed partial class DesktopPetWindow
{
    private Window? _armWindow;
    private int _manualThrows;

    private void LaunchManualPunch(Point aim, long now)
    {
        if (_sprite.Source == null) return;
        double side = ClientSize.Width, scale = side / 256;
        double facing = _punchFacing.ScaleX = aim.X < side / 2 ? -1 : 1;
        // The clip lives inside the scaled page. The moving arm lives in a separate, unscaled window.
        double spriteScale = Math.Min(_sprite.Bounds.Width, _sprite.Bounds.Height) / 256;
        if (_sprite.TranslatePoint(new Point(102 * spriteScale, 151 * spriteScale), this) is not { } shoulder) return;
        var reach = (Vector)(aim - shoulder);
        double limit = 1600;
        if (++_manualThrows % 4 == 0) limit = Math.Min(limit, reach.Length * .72);
        if (reach.Length > limit)
        {
            reach *= limit / reach.Length;
            _animationName = "pistol_practice";
        }

        var tip = shoulder + reach;
        double pad = 40 * scale;
        var corner = new Point(Math.Min(0, tip.X) - pad, Math.Min(0, tip.Y) - pad);
        var arm = new PunchArm(_sprite.Source, shoulder - corner, reach, scale, facing, now);
        _armWindow = new Window
        {
            Position = this.PointToScreen(corner),
            Width = Math.Max(side, tip.X) + pad - corner.X,
            Height = Math.Max(side, tip.Y) + pad - corner.Y,
            Background = Brushes.Transparent, TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            SystemDecorations = SystemDecorations.None, CanResize = false, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, Focusable = false, Content = arm
        };
        if (_x11Display != 0 && _armWindow.TryGetPlatformHandle() is { HandleDescriptor: "XID" } xid)
        {
            // Mutter can focus a managed transient even with ShowActivated=false, ending game mode.
            // Configure the visual-only overlay before Avalonia maps it on its own X connection.
            const nuint CWOverrideRedirect = 1 << 9;
            var attributes = new XSetWindowAttributes { OverrideRedirect = 1 };
            XChangeWindowAttributes(_x11Display, (nuint)xid.Handle, CWOverrideRedirect, ref attributes);
            XShapeCombineRectangles(_x11Display, (nuint)xid.Handle, 2, 0, 0, 0, 0, 0, 0);
            XSync(_x11Display, 0);
        }
        _armWindow.Show(this);
        if (_armWindow.TryGetPlatformHandle()?.Handle is { } handle)
        {
            PlatformServices.WindowOverlay.SetNoActivateToolWindow(handle);
            PlatformServices.WindowOverlay.SetClickThrough(handle, true);
            PlatformServices.WindowOverlay.SetCaptureAffinity(handle, _hideToolsFromCapture);
        }
        // Remove just the outgoing arm from the open-mouth cel, keeping the hat and sandals.
        _sprite.Clip = Geometry.Parse("M0,0 H256 V118 H163 L156,130 L144,139 L132,141.5 L115,143 H106 V158 H116 V166 H256 V256 H0 Z");
        _sprite.Clip.Transform = new ScaleTransform(spriteScale, spriteScale);
    }

    private void StepManualPunch(Point? point, bool down, long now)
    {
        if (_armWindow?.Content is not PunchArm arm) return;
        if (arm.Step(now))
        {
            var tip = _armWindow.PointToScreen(arm.Tip);
            if (_animationName == "pistol_practice" || point == null || down ||
                ((Vector)(this.PointToClient(tip) - point.Value)).Length > Math.Max(8, ClientSize.Width * .07))
            {
                _animationName = "pistol_practice";
                arm.Missed = true;
                _frameIndex = 24; // Wide eyes, with the original arm still masked.
                PresentFrame();
            }
            else if (!UsesWayland &&
                PunchDestination(point.Value) is { } to && to != this.PointToScreen(point.Value))
                StartCursorPush(this.PointToScreen(point.Value), to, now);
        }
        if (arm.Elapsed >= 460)
        {
            ClosePunchArm();
            if (arm.Missed)
            {
                _frameIndex = 31; // First cheek contact. Skip the drawn horizontal return.
                PresentFrame();
            }
            else AdvanceFrame();
        }
    }

    private void ClosePunchArm()
    {
        _armWindow?.Close();
        _armWindow = null;
        _sprite.Clip = null;
    }

    private sealed class PunchArm(IImage image, Point shoulder, Vector reach, double scale, double facing, long start) : Control
    {
        private static readonly Pen Outline = new(Brush.Parse("#23130F"), 2);
        private static readonly IBrush Skin = Brush.Parse("#FBC48F");
        private static readonly Pen ArmOutline = new(Outline.Brush, 19, lineCap: PenLineCap.Round);
        private static readonly Pen ArmFill = new(Skin, 15, lineCap: PenLineCap.Round);
        public Point Tip => shoulder + reach;
        public long Elapsed { get; private set; }
        public bool Missed { get; set; }

        public Vector Fist
        {
            get
            {
                var delta = new Vector(reach.X * facing, reach.Y) / scale;
                if (Missed)
                {
                    // Shift from the shoulder to the cheek early, then travel parallel to the throw.
                    double t = Math.Clamp((Elapsed - 140) / 320d, 0, 1);
                    double remaining = (1 - t) * ((1 - t) * (1 + 2 * t) + .35 * t * t);
                    var cheek = new Vector(35, -19);
                    // Inside the reach of a curled arm, take the direct path to avoid extending again.
                    if (delta.Length < 90) return cheek + (delta - cheek) * remaining;
                    double shift = Math.Min(1, (1 - remaining) * Math.Min(delta.Length / 90, 2.5));
                    return delta * remaining + cheek * (shift * (2 - shift));
                }
                double launch = Math.Min(1, Elapsed / 140d);
                double back = Math.Clamp((Elapsed - 210) / 250d, 0, 1);
                double amount = launch * launch * (1 - back * back * (3 - 2 * back));
                return new Vector(130, -5) * (1 - amount) * (.35 + .65 * back) + delta * amount;
            }
        }

        public bool Step(long now)
        {
            bool launching = Elapsed < 140;
            Elapsed = now - start;
            InvalidateVisual();
            return launching && Elapsed >= 140;
        }

        public override void Render(DrawingContext dc)
        {
            var fist = Fist;
            double angle = Math.Atan2(fist.Y, fist.X);
            using var local = dc.PushTransform(new Matrix(scale * facing, 0, 0, scale, shoulder.X, shoulder.Y));
            dc.DrawRectangle(Skin, Outline, new Rect(-4, -10, 16, 19), 3, 3);
            if (Missed)
            {
                // Curl the wrist under the fist into the cheek pose without moving the knuckles off course.
                double t = Math.Clamp((Elapsed - 300) / 160d, 0, 1);
                double curl = t * t * (3 - 2 * t);
                angle += (-2.65 - angle) * curl;
                var axis = new Vector(Math.Cos(angle), Math.Sin(angle));
                var elbow = fist * .33 * (1 - curl) + new Vector(29, 42) * curl;
                var wrist = fist - axis * 10;
                var curve = new StreamGeometry();
                using (var path = curve.Open())
                {
                    path.BeginFigure(default, false);
                    path.CubicBezierTo((Point)elbow, (Point)(wrist - axis * (fist.Length * .33 * (1 - curl) + 32 * curl)),
                        (Point)wrist);
                    path.EndFigure(false);
                }
                dc.DrawGeometry(null, ArmOutline, curve);
                dc.DrawGeometry(null, ArmFill, curve);
                DrawFist(dc, fist, angle);
                return;
            }
            using var rotate = dc.PushTransform(Matrix.CreateRotation(angle));
            double back = Math.Clamp((Elapsed - 210) / 250d, 0, 1);
            double length = fist.Length - 10;
            double bend = Math.Min(85, length * .28) * Math.Sin(back * Math.PI);
            var arm = new StreamGeometry();
            using (var path = arm.Open())
            {
                path.BeginFigure(new Point(0, -9), true);
                path.CubicBezierTo(new Point(length * .33, bend - 6), new Point(length * .66, -bend - 5), new Point(length, -7));
                path.LineTo(new Point(length, 7));
                path.CubicBezierTo(new Point(length * .66, -bend + 5), new Point(length * .33, bend + 6), new Point(0, 9));
                path.CubicBezierTo(new Point(-14, 11), new Point(-14, -10), new Point(0, -9));
                path.EndFigure(true);
            }
            dc.DrawGeometry(Skin, Outline, arm);
            // Keep the original clenched hand at its drawn size, including the knuckle lines.
            DrawFist(dc, new Vector(fist.Length, 0), 0);
        }

        private void DrawFist(DrawingContext dc, Vector fist, double angle)
        {
            using var hand = dc.PushTransform(Matrix.CreateTranslation(-232, -146) *
                Matrix.CreateRotation(angle) * Matrix.CreateTranslation(fist.X, fist.Y));
            using var clip = dc.PushClip(new Rect(214, 125, 42, 40));
            dc.DrawImage(image, new Rect(0, 0, 256, 256));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XSetWindowAttributes
    {
        public nuint BackgroundPixmap, BackgroundPixel, BorderPixmap, BorderPixel;
        public int BitGravity, WindowGravity, BackingStore;
        public nuint BackingPlanes, BackingPixel;
        public int SaveUnder;
        public nint EventMask, DoNotPropagateMask;
        public int OverrideRedirect;
        public nuint Colormap, Cursor;
    }

    [DllImport("libX11.so.6")]
    private static extern int XChangeWindowAttributes(nint display, nuint window, nuint mask, ref XSetWindowAttributes attributes);

    [DllImport("libX11.so.6")]
    private static extern int XSync(nint display, int discard);

    [DllImport("libXext.so.6")]
    private static extern void XShapeCombineRectangles(nint display, nuint window, int kind, int x, int y,
        nint rectangles, int count, int operation, int ordering);
}
