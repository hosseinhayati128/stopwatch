using System.Runtime.InteropServices;
using Avalonia;

namespace StopwatchOverlay.Desktop.Platform;

internal static class X11PetPixels
{
    internal static bool Read(nint display, nuint root, PixelRect region, int[] pixels)
    {
        if (display == 0 || root == 0 || region.X < 0 || region.Y < 0 ||
            XGetGeometry(display, root, out _, out _, out _, out uint width, out uint height, out _, out _) == 0 ||
            region.Right > width || region.Bottom > height) return false;

        const int zPixmap = 2;
        nint image = XGetImage(display, root, region.X, region.Y, (uint)region.Width, (uint)region.Height,
            nuint.MaxValue, zPixmap);
        if (image == 0) return false;
        try
        {
            var info = Marshal.PtrToStructure<XImageHeader>(image);
            if (info.BitsPerPixel == 32 && info.Depth == 24 && info.BytesPerLine == region.Width * 4 &&
                info.ByteOrder == 0 && BitConverter.IsLittleEndian)
            {
                Marshal.Copy(info.Data, pixels, 0, region.Width * region.Height);
                return true;
            }
            if (info.RedMask == 0 || info.GreenMask == 0 || info.BlueMask == 0) return false;
            for (int y = 0; y < region.Height; y++)
                for (int x = 0; x < region.Width; x++)
                {
                    nuint pixel = XGetPixel(image, x, y);
                    pixels[y * region.Width + x] = Channel(pixel, info.RedMask) << 16 |
                        Channel(pixel, info.GreenMask) << 8 | Channel(pixel, info.BlueMask);
                }
            return true;
        }
        finally { XDestroyImage(image); }
    }

    private static int Channel(nuint pixel, nuint mask)
    {
        int shift = System.Numerics.BitOperations.TrailingZeroCount((ulong)mask);
        return (int)((((pixel & mask) >> shift) * 255) / (mask >> shift));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XImageHeader
    {
        public int Width, Height, XOffset, Format;
        public nint Data;
        public int ByteOrder, BitmapUnit, BitmapBitOrder, BitmapPad, Depth, BytesPerLine, BitsPerPixel;
        public nuint RedMask, GreenMask, BlueMask;
    }

    [DllImport("libX11.so.6")] private static extern int XGetGeometry(nint display, nuint drawable,
        out nuint root, out int x, out int y, out uint width, out uint height, out uint border, out uint depth);
    [DllImport("libX11.so.6")] private static extern nint XGetImage(nint display, nuint drawable,
        int x, int y, uint width, uint height, nuint planeMask, int format);
    [DllImport("libX11.so.6")] private static extern nuint XGetPixel(nint image, int x, int y);
    [DllImport("libX11.so.6")] private static extern int XDestroyImage(nint image);
}
