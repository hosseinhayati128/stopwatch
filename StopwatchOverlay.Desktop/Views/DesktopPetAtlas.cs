using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace StopwatchOverlay.Desktop.Views;

internal sealed class DesktopPetAtlas : IDisposable
{
    // Idle and cursor poses normally use two rows. Four rows cover the entire
    // 80-frame sleep loop while keeping the decoded atlas bounded.
    private const int CacheCapacity = 4;
    private readonly Uri? _pageRoot;
    private readonly Layout? _layout;
    private readonly Dictionary<int, Page> _pages = [];
    private long _accessOrder;

    private sealed record Layout(int Width, int Height, int RowHeight, int Padding);
    private sealed class Page(Bitmap bitmap, int top)
    {
        public Bitmap Bitmap { get; } = bitmap;
        public int Top { get; } = top;
        public Dictionary<PixelRect, CroppedBitmap> Crops { get; } = [];
        public long AccessOrder { get; set; }
    }

    private DesktopPetAtlas(Uri pageRoot, Layout layout)
    {
        _pageRoot = pageRoot;
        _layout = layout;
        PixelSize = new PixelSize(layout.Width, layout.Height);
    }

    private DesktopPetAtlas(Bitmap singleSheet)
    {
        PixelSize = singleSheet.PixelSize;
        _pages.Add(0, new Page(singleSheet, 0));
    }

    internal PixelSize PixelSize { get; }
    internal int ResidentPageCount => _pages.Count;

    internal static DesktopPetAtlas Open(Uri root, string spriteSheet)
    {
        var pages = new Uri(root, Path.ChangeExtension(spriteSheet, "rows") + "/");
        var layoutUri = new Uri(pages, "layout.json");
        if (!AssetLoader.Exists(layoutUri))
        {
            // Support an artwork update before its matching row archive has been generated.
            using var png = AssetLoader.Open(new Uri(root, spriteSheet));
            return new DesktopPetAtlas(new Bitmap(png));
        }

        using var header = AssetLoader.Open(layoutUri);
        var layout = JsonSerializer.Deserialize<Layout>(header);
        if (layout is not { Width: > 0, Height: > 0, RowHeight: > 0, Padding: >= 0 })
            throw new InvalidDataException("Invalid desktop pet atlas layout.");
        return new DesktopPetAtlas(pages, layout);
    }

    // Present the new crop before trimming so the Image never owns a disposed page.
    internal CroppedBitmap GetFrame(PixelRect cell)
    {
        int row = _layout is { } layout ? cell.Y / layout.RowHeight : 0;
        var page = GetPage(row);
        var rect = new PixelRect(cell.X, cell.Y - page.Top, cell.Width, cell.Height);
        if (!page.Crops.TryGetValue(rect, out var crop))
        {
            if (rect.X < 0 || rect.Y < 0 || rect.Right > page.Bitmap.PixelSize.Width ||
                rect.Bottom > page.Bitmap.PixelSize.Height)
                throw new InvalidDataException("Desktop pet frame lies outside its atlas page.");
            crop = new CroppedBitmap { Source = page.Bitmap, SourceRect = rect };
            page.Crops.Add(rect, crop);
        }
        return crop;
    }

    private Page GetPage(int row)
    {
        if (!_pages.TryGetValue(row, out var page))
        {
            var layout = _layout!;
            int top = Math.Max(0, row * layout.RowHeight - layout.Padding);
            using var png = AssetLoader.Open(new Uri(_pageRoot!, FormattableString.Invariant($"row-{row}.png")));
            page = new Page(new Bitmap(png), top);
            _pages.Add(row, page);
        }
        page.AccessOrder = ++_accessOrder;
        return page;
    }

    internal void Trim()
    {
        if (_pages.Count <= CacheCapacity) return;
        var oldest = _pages.MinBy(entry => entry.Value.AccessOrder);
        _pages.Remove(oldest.Key);
        oldest.Value.Bitmap.Dispose();
    }

    public void Dispose()
    {
        foreach (var page in _pages.Values) page.Bitmap.Dispose();
        _pages.Clear();
    }
}
