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

public partial class ApplicationThemePicker : UserControl, IDisposable
{
    // Two native controller scenes per theme, in catalog order. Both have the same
    // project and elapsed time. The wider composition fits a shorter viewport.
    private const int SceneHeight = 168, RegularWidth = 880, WideWidth = 1370;
    private readonly Bitmap _sheet;
    private readonly List<(Image Image, CroppedBitmap Regular, CroppedBitmap Wide)> _scenes = new();
    private IDisposable? _selection;
    internal event Action? BackRequested;

    public ApplicationThemePicker()
    {
        InitializeComponent();
        Back.FontFamily = FontFamily = ClockPickerPresentation.Body;
        using var stream = AssetLoader.Open(new Uri("avares://StopwatchOverlay.Desktop/Assets/ThemePreviews/controller-scenes.jpg"));
        _sheet = new Bitmap(stream);
        for (int i = 0; i < AppThemeCatalog.All.Count; i++)
        {
            string theme = AppThemeCatalog.All[i];
            int y = i * 2 * SceneHeight;
            var regular = new CroppedBitmap(_sheet, new PixelRect(0, y, RegularWidth, SceneHeight));
            var wide = new CroppedBitmap(_sheet, new PixelRect(0, y + SceneHeight, WideWidth, SceneHeight));
            var image = new Image { Source = regular, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            _scenes.Add((image, regular, wide));
            var tile = new ListBoxItem { Content = image, Tag = theme };
            AutomationProperties.SetName(tile, theme + ", Programming, 00:24:18");
            Themes.Items.Add(tile);
        }

        SizeChanged += (_, e) =>
        {
            double regularHeight = Math.Max(0, e.NewSize.Width - 40) / 2 * SceneHeight / RegularWidth;
            bool compact = 4 * (regularHeight + 34) + 55 > e.NewSize.Height;
            foreach (var scene in _scenes) scene.Image.Source = compact ? scene.Wide : scene.Regular;
        };
        Back.Click += (_, _) => BackRequested?.Invoke();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            BackRequested?.Invoke();
        };
    }

    internal void BindSelection(ComboBox current)
    {
        _selection = Themes.Bind(SelectingItemsControl.SelectedIndexProperty,
            new Binding(nameof(ComboBox.SelectedIndex)) { Source = current, Mode = BindingMode.TwoWay });
    }

    public void Dispose()
    {
        _selection?.Dispose();
        foreach (var scene in _scenes)
        {
            scene.Image.Source = null;
            scene.Regular.Dispose();
            scene.Wide.Dispose();
        }
        _sheet.Dispose();
    }
}
