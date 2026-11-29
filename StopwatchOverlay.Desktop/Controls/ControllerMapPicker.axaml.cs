using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace StopwatchOverlay.Desktop.Controls;

public partial class ControllerMapPicker : UserControl, IDisposable
{
    private readonly Bitmap _sheet;
    private readonly List<CroppedBitmap> _thumbnails = new();
    private IDisposable? _selection;
    internal event Action? BackRequested;

    public ControllerMapPicker()
    {
        InitializeComponent();
        Back.FontFamily = FontFamily = ClockPickerPresentation.Body;

        // The sheet follows the catalog order. Each cell is the same (678,111,620,122)
        // crop from the native 1498 x 984 controller preview, including its compass.
        using var stream = AssetLoader.Open(new Uri("avares://StopwatchOverlay.Desktop/Assets/Nika/controller-map-picker.jpg"));
        _sheet = new Bitmap(stream);
        for (int i = 0; i < NikaThemeCatalog.Backgrounds.Count; i++)
        {
            var choice = NikaThemeCatalog.Backgrounds[i];
            var crop = new CroppedBitmap(_sheet, new PixelRect(i % 3 * 620, i / 3 * 122, 620, 122));
            _thumbnails.Add(crop);
            var image = new Image { Source = crop, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            var tile = new ListBoxItem { Content = image, Tag = choice.Name };
            AutomationProperties.SetName(tile, choice.Name);
            Maps.Items.Add(tile);
        }
        Back.Click += (_, _) => BackRequested?.Invoke();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            BackRequested?.Invoke();
        };
    }

    internal void BindSelection(ComboBox currentMap)
    {
        _selection?.Dispose();
        _selection = Maps.Bind(SelectingItemsControl.SelectedIndexProperty,
            new Binding(nameof(ComboBox.SelectedIndex)) { Source = currentMap, Mode = BindingMode.TwoWay });
    }

    public void Dispose()
    {
        _selection?.Dispose();
        foreach (var thumbnail in _thumbnails) thumbnail.Dispose();
        _sheet.Dispose();
    }
}
