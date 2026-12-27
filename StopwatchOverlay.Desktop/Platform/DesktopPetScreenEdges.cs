using System.Diagnostics;
using Avalonia;

namespace StopwatchOverlay.Desktop.Platform;

internal sealed class DesktopPetScreenEdges(Func<PixelRect, int[], bool> readPixels)
{
    private long _lastSample;
    private int[] _pixels = [];
    private int[] _lastPixels = [];
    private PixelRect _lastRegion;
    private List<DesktopPetPlatform> _edges = [], _previous = [];

    internal IReadOnlyList<DesktopPetPlatform> Update(PixelRect area, PixelPoint position, int side, double scale)
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastSample != 0 && Stopwatch.GetElapsedTime(_lastSample, now).TotalMilliseconds < 80) return _edges;
        _lastSample = now;
        (_previous, _edges) = (_edges, _previous);
        _edges.Clear();
        int reach = (int)Math.Ceiling(96 * scale);
        int feet = position.Y + side;
        // Include the area by the hands so a missed jump can catch a ledge above the feet.
        var region = area.Intersect(new PixelRect(position.X + side / 2 - reach, feet - side,
            2 * reach, side + (int)Math.Ceiling(150 * scale)));
        int minRun = Math.Max(12, (int)Math.Ceiling(18 * scale));
        if (region.Height < 2 || region.Width < minRun) return _edges;
        if (_pixels.Length < region.Width * region.Height) _pixels = new int[region.Width * region.Height];
        if (readPixels(region, _pixels))
        {
            var confirmed = ConfirmContactRow(region, feet, position.X, position.X + side);
            if (_lastPixels.Length < region.Width * region.Height) _lastPixels = new int[region.Width * region.Height];
            Array.Copy(_pixels, _lastPixels, region.Width * region.Height);
            _lastRegion = region;
            FindEdges(_pixels, region, minRun, _edges);
            // A new segment entirely under the pet can be the bottom of his own sprite.
            _edges.RemoveAll(e => e.Top == feet && e.Left >= position.X && e.Right <= position.X + side &&
                !confirmed.Any(p => p.Left < e.Right && e.Left < p.Right));
            // Rejoin a verified contact with the parts found in this scan. Carrying only
            // the overlap of successive scans makes the ledge shrink as the pet runs.
            double footX = position.X + side / 2d;
            foreach (var contact in confirmed)
            {
                if (!contact.Contains(footX)) continue;
                int left = contact.Left, right = contact.Right;
                _edges.RemoveAll(edge =>
                {
                    if (edge.Top != feet || edge.Left > right || edge.Right < left) return false;
                    left = Math.Min(left, edge.Left);
                    right = Math.Max(right, edge.Right);
                    return true;
                });
                _edges.Add(new DesktopPetPlatform(left, right, feet));
            }
            for (int i = 0; i < _edges.Count; i++)
            {
                var edge = _edges[i];
                _edges[i] = edge with { LeftCorner = edge.Left > region.X, RightCorner = edge.Right < region.Right };
            }
        }
        return _edges;
    }

    private List<DesktopPetPlatform> ConfirmContactRow(PixelRect region, int feet, int petLeft, int petRight)
    {
        var confirmed = new List<DesktopPetPlatform>();
        if (feet <= region.Y || feet >= region.Bottom || feet <= _lastRegion.Y || feet >= _lastRegion.Bottom)
            return confirmed;
        // The last unobstructed sample tells us what was behind the sandals. Near a corner,
        // the border may still be visible on just one side of the pet.
        foreach (var edge in _previous)
        {
            if (edge.Top != feet) continue;
            int left = Math.Max(edge.Left, Math.Max(region.X, _lastRegion.X));
            int right = Math.Min(edge.Right, Math.Min(region.Right, _lastRegion.Right));
            int first = right, last = left - 1, visibleMatches = 0, borderMatches = 0;
            int origin = (feet - 1 - _lastRegion.Y) * _lastRegion.Width - _lastRegion.X;
            int row = (feet - 1 - region.Y) * region.Width - region.X;
            for (int x = left; x < right; x++)
            {
                int i = x + row, old = x + origin;
                if (Math.Abs(ColorStep(_pixels[i], _lastPixels[old])) > 4 ||
                    Math.Abs(ColorStep(_pixels[i + region.Width], _lastPixels[old + _lastRegion.Width])) > 4) continue;
                first = Math.Min(first, x);
                last = x;
                if (x < petLeft || x >= petRight) visibleMatches++;
                if (Math.Abs(ColorStep(_pixels[i], _pixels[i + region.Width])) >= 5) borderMatches++;
            }
            if (last < first) continue;
            int confirmedLeft = first, confirmedRight = last + 1;
            int restoreLeft = visibleMatches >= 8 ? left : first + 1;
            int restoreRight = visibleMatches >= 8 ? right : last;
            for (int x = Math.Max(restoreLeft, petLeft); x < Math.Min(restoreRight, petRight); x++)
            {
                if (SameBelow(x)) _pixels[x + row] = _lastPixels[x + origin];
            }
            if (borderMatches < 8) continue;

            // At a rounded end all visible evidence can be on one side. Extend toward the
            // covered part only while the original underside of the border is still there.
            while (confirmedLeft > Math.Max(left, petLeft) && confirmedLeft <= petRight &&
                SameBelow(confirmedLeft - 1)) confirmedLeft--;
            while (confirmedRight < Math.Min(right, petRight) && confirmedRight >= petLeft &&
                SameBelow(confirmedRight)) confirmedRight++;
            confirmed.Add(new DesktopPetPlatform(confirmedLeft, confirmedRight, feet));

            bool SameBelow(int x) =>
                Math.Abs(ColorStep(_pixels[x + row + region.Width], _lastPixels[x + origin + _lastRegion.Width])) <= 4;
        }
        return confirmed;
    }

    internal static void FindEdges(int[] pixels, PixelRect region, int minRun, List<DesktopPetPlatform> edges)
    {
        // A shadow and an antialiased stroke can produce several adjacent transitions.
        // Pick the strongest one in each uninterrupted band, keeping its upper boundary on ties.
        for (int x = 0; x < region.Width; x++)
        {
            int best = -1;
            for (int pos = x; pos + region.Width < region.Width * region.Height; pos += region.Width)
            {
                int delta = ColorStep(pixels[pos], pixels[pos + region.Width]);
                pixels[pos] = 0;
                if (Math.Abs(delta) < 5) { best = -1; continue; }
                if (best >= 0 && Math.Abs(pixels[best]) >= Math.Abs(delta)) continue;
                if (best >= 0) pixels[best] = 0;
                best = pos;
                pixels[pos] = delta;
            }
        }
        for (int y = 0; y + 1 < region.Height; y++)
        {
            int row = y * region.Width, start = 0, previous = 0, peak = 0, onRow = 0;
            for (int x = 0; x <= region.Width; x++)
            {
                int delta = x < region.Width ? pixels[row + x] : 0;
                int ridge = delta;
                if (ridge == 0 && x < region.Width)
                {
                    // Soft or compressed slide borders can alternate between adjacent pixel rows.
                    int above = y > 0 ? pixels[row + x - region.Width] : 0;
                    int below = y + 2 < region.Height ? pixels[row + x + region.Width] : 0;
                    ridge = Math.Abs(above) >= Math.Abs(below) ? above : below;
                }
                int direction = Math.Sign(ridge);
                if (direction != previous)
                {
                    // A long, faint divider is common in dark themes. Short ledges need a clearer outline.
                    if (previous != 0 && onRow * 2 > x - start && x - start >= (peak >= 12 ? minRun : minRun * 2))
                        edges.Add(new DesktopPetPlatform(region.X + start, region.X + x, region.Y + y + 1));
                    start = x;
                    previous = direction;
                    peak = 0;
                    onRow = 0;
                }
                if (delta != 0) onRow++;
                peak = Math.Max(peak, Math.Abs(delta));
            }
        }
    }

    private static int ColorStep(int above, int below)
    {
        int r = ((below >> 16) & 255) - ((above >> 16) & 255);
        int g = ((below >> 8) & 255) - ((above >> 8) & 255);
        int b = (below & 255) - (above & 255);
        int delta = Math.Abs(r) >= Math.Abs(g) ? r : g;
        if (Math.Abs(b) > Math.Abs(delta)) delta = b;
        return delta;
    }
}
