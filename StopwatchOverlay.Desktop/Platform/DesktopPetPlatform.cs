namespace StopwatchOverlay.Desktop.Platform;

internal readonly record struct DesktopPetPlatform(int Left, int Right, int Top)
{
    internal bool LeftCorner { get; init; } = true;
    internal bool RightCorner { get; init; } = true;
    internal bool Contains(double x) => x >= Left && x < Right;
}
