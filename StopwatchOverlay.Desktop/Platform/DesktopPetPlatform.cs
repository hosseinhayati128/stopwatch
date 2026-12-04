namespace StopwatchOverlay.Desktop.Platform;

internal readonly record struct DesktopPetPlatform(int Left, int Right, int Top)
{
    internal bool Contains(double x) => x >= Left && x < Right;
}
