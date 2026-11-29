using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace StopwatchOverlay.Desktop.Controls;

public partial class SidebarArtworkPicker : UserControl, IDisposable
{
    // Mural bounds within the 360 × 888 left rail of the native controller preview.
    private static readonly Rect MuralArea = new(4, 435, 352, 341);
    private readonly List<Viewbox> _thumbnails = new();
    private IDisposable? _selection;
    internal event Action? BackRequested;

    public SidebarArtworkPicker()
    {
        InitializeComponent();
        Back.FontFamily = FontFamily = ClockPickerPresentation.Body;
        foreach (var choice in NikaThemeCatalog.Artworks)
        {
            var thumbnail = CreateThumbnail(choice.Id);
            _thumbnails.Add(thumbnail);
            var tile = new ListBoxItem { Content = thumbnail, Tag = choice.Name };
            AutomationProperties.SetName(tile, choice.Name);
            Artworks.Items.Add(tile);
        }

        SizeChanged += (_, e) => SizeThumbnails(e.NewSize.Height);
        SizeThumbnails(0);
        Back.Click += (_, _) => BackRequested?.Invoke();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            BackRequested?.Invoke();
        };
    }

    private static Viewbox CreateThumbnail(string choice)
    {
        var navy = new NikaArtwork { Part = "Navy", Width = 360, Height = 888 };
        Canvas.SetLeft(navy, -MuralArea.X);
        Canvas.SetTop(navy, -MuralArea.Y);
        var mural = new NikaArtwork
        {
            Part = "Mural", Choice = choice, Opacity = NikaArtwork.MuralOpacity(choice),
            Width = MuralArea.Width, Height = MuralArea.Height
        };
        RenderOptions.SetBitmapInterpolationMode(navy, BitmapInterpolationMode.HighQuality);
        RenderOptions.SetBitmapInterpolationMode(mural, BitmapInterpolationMode.HighQuality);
        var crop = new Canvas
        {
            Width = MuralArea.Width, Height = MuralArea.Height, ClipToBounds = true,
            Background = Brush.Parse("#032437"), Children = { navy, mural }
        };
        return new Viewbox { Stretch = Stretch.Uniform, Child = crop };
    }

    private void SizeThumbnails(double availableHeight)
    {
        // Reserve space for the heading, tile borders and gaps between rows.
        double height = Math.Clamp(Math.Floor((availableHeight - 132) / 6), 40, 92);
        foreach (var thumbnail in _thumbnails)
        {
            thumbnail.Height = height;
            thumbnail.Width = Math.Ceiling(height * MuralArea.Width / MuralArea.Height);
        }
    }

    internal void BindSelection(ComboBox currentArtwork)
    {
        _selection?.Dispose();
        _selection = Artworks.Bind(SelectingItemsControl.SelectedIndexProperty,
            new Binding(nameof(ComboBox.SelectedIndex)) { Source = currentArtwork, Mode = BindingMode.TwoWay });
    }

    public void Dispose() => _selection?.Dispose();
}
