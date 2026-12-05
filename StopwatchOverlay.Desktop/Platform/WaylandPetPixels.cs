using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using Avalonia;

namespace StopwatchOverlay.Desktop.Platform;

internal sealed class WaylandPetPixels : IDisposable
{
    private sealed record Sample(PixelRect Region, byte[] Pixels, long CapturedAt);

    private readonly PixelRect _bounds;
    private readonly int _padding;
    private readonly Process _helper;
    private readonly Stream _requests, _pixels;
    private readonly Task<string> _errors;
    private Task<Sample?>? _pending;
    private Sample? _sample;

    internal WaylandPetPixels(PixelRect bounds, double scaling, string parent)
    {
        _bounds = bounds;
        // Cover the distance a falling pet can travel between two screen-edge scans.
        _padding = (int)Math.Ceiling(100 * scaling);
        using var resource = typeof(WaylandPetPixels).Assembly.GetManifestResourceStream(
            "StopwatchOverlay.Desktop.Platform.portal_pet_pixels.py")
            ?? throw new IOException("The Wayland screen sharing helper is missing.");
        using var script = new StreamReader(resource);
        var start = new ProcessStartInfo("/usr/bin/python3")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { "-u", "-c", script.ReadToEnd(),
            bounds.Width.ToString(CultureInfo.InvariantCulture), bounds.Height.ToString(CultureInfo.InvariantCulture), parent })
            start.ArgumentList.Add(argument);
        _helper = Process.Start(start) ?? throw new IOException("Could not start Wayland screen sharing.");
        _requests = _helper.StandardInput.BaseStream;
        _pixels = _helper.StandardOutput.BaseStream;
        _errors = _helper.StandardError.ReadToEndAsync();
    }

    internal async Task WaitForMonitorAsync(CancellationToken cancellation)
    {
        byte[] ready = new byte[1];
        if (await _pixels.ReadAsync(ready.AsMemory(), cancellation) == 1 && ready[0] == 'R') return;
        string errors = (await _errors.WaitAsync(cancellation)).Trim();
        throw new IOException(errors.Length == 0 ? "Monitor sharing ended." : errors);
    }

    internal bool Read(PixelRect region, int[] pixels)
    {
        if (_helper.HasExited) return false;
        if (_pending?.IsCompletedSuccessfully == true)
        {
            _sample = _pending.Result;
            _pending = null;
        }
        if (_pending == null)
        {
            var padded = new PixelRect(region.X - _padding, region.Y - _padding,
                region.Width + 2 * _padding, region.Height + 2 * _padding);
            _pending = ReadRegionAsync(_bounds.Intersect(padded));
        }
        if (_sample is not { } sample || Stopwatch.GetElapsedTime(sample.CapturedAt) > TimeSpan.FromMilliseconds(350))
            return false;
        return CopyPixels(sample.Region, sample.Pixels, region, pixels);
    }

    internal static bool CopyPixels(PixelRect from, byte[] bytes, PixelRect to, int[] pixels)
    {
        if (to.X < from.X || to.Y < from.Y || to.Right > from.Right || to.Bottom > from.Bottom) return false;
        for (int y = 0; y < to.Height; y++)
        {
            int offset = ((to.Y - from.Y + y) * from.Width + to.X - from.X) * 4;
            Buffer.BlockCopy(bytes, offset, pixels, y * to.Width * 4, to.Width * 4);
        }
        return true;
    }

    private async Task<Sample?> ReadRegionAsync(PixelRect region)
    {
        try
        {
            byte[] request = new byte[16];
            BinaryPrimitives.WriteInt32LittleEndian(request, region.X - _bounds.X);
            BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(4), region.Y - _bounds.Y);
            BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(8), region.Width);
            BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(12), region.Height);
            await _requests.WriteAsync(request.AsMemory()).ConfigureAwait(false);
            await _requests.FlushAsync().ConfigureAwait(false);
            byte[] frame = new byte[checked(region.Width * region.Height * 4)];
            await _pixels.ReadExactlyAsync(frame.AsMemory()).ConfigureAwait(false);
            return new Sample(region, frame, Stopwatch.GetTimestamp());
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        try { if (!_helper.HasExited) _helper.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally
        {
            _requests.Dispose();
            _pixels.Dispose();
            _helper.Dispose();
        }
    }
}
