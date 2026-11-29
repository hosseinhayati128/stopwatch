using Avalonia.Media;

namespace StopwatchOverlay.Desktop.Controls;

internal sealed record ControllerTypeface(FontFamily Heading, FontFamily Display, FontFamily Digits, FontWeight DigitWeight)
{
    private static FontFamily Font(string folder, string name) =>
        new($"avares://StopwatchOverlay.Desktop/Assets/Fonts/{folder}/#{name}");

    private static readonly FontFamily Playfair = Font("Nika", "Playfair Display ExtraBold");
    private static readonly FontFamily Cascadia = Font("Acanthus", "Cascadia Mono");
    private static readonly FontFamily Almendra = Font("Pirate", "Almendra");
    private static readonly ControllerTypeface Classic = new(Playfair, Playfair, Font("Nika", "Roboto Condensed Black"), FontWeight.Black);
    private static readonly ControllerTypeface Typewriter = new(Cascadia, Cascadia, Cascadia, FontWeight.Black);
    private static readonly ControllerTypeface Chartmaker = new(Almendra, Almendra, Almendra, FontWeight.Black);
    private static readonly ControllerTypeface Navigator = new(Playfair, Font("Nika", "Inter ExtraBold"), Font("Nika", "Rajdhani SemiBold"), FontWeight.SemiBold);

    internal static ControllerTypeface Resolve(string? id) => NikaThemeCatalog.NormalizeTypography(id) switch
    {
        "typewriter-log" => Typewriter,
        "chartmakers-script" => Chartmaker,
        "navigator-precision" => Navigator,
        _ => Classic
    };
}
