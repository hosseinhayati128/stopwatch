using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;

namespace StopwatchOverlay.Desktop.Platform;

[SupportedOSPlatform("windows")]
internal static class WindowsPetPixels
{
    internal static bool Read(PixelRect region, int[] pixels)
    {
        nint screen = GetDC(0);
        if (screen == 0) return false;
        try { return ReadFromDC(screen, region, pixels); }
        finally { ReleaseDC(0, screen); }
    }

    internal static bool ReadFromDC(nint source, PixelRect region, int[] pixels)
    {
        nint dc = CreateCompatibleDC(source);
        if (dc == 0) return false;
        nint bitmap = 0, previous = 0;
        try
        {
            var header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(), Width = region.Width, Height = -region.Height,
                Planes = 1, BitCount = 32
            };
            bitmap = CreateDIBSection(dc, ref header, 0, out var bits, 0, 0);
            if (bitmap == 0) return false;
            previous = SelectObject(dc, bitmap);
            if (previous == 0 || !BitBlt(dc, 0, 0, region.Width, region.Height, source,
                    region.X, region.Y, 0x40CC0020) || !GdiFlush()) return false; // SRCCOPY | CAPTUREBLT
            Marshal.Copy(bits, pixels, 0, region.Width * region.Height);
            return true;
        }
        finally
        {
            if (previous != 0) SelectObject(dc, previous);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint source);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfoHeader info,
        uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint dest, int x, int y, int width, int height,
        nint source, int srcX, int srcY, uint operation);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
}
