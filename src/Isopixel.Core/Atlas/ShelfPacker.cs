namespace Isopixel.Core.Atlas;

/// <summary>A placed rectangle inside a page, in texels.</summary>
public readonly record struct AtlasRect(int Page, int X, int Y, int Width, int Height);

/// <summary>
/// Shelf packer over fixed-size pages (the layers of one texture array). Rectangles are placed left to right on
/// shelves; a new shelf opens below, and a new page opens when a page is full. A 1 texel gutter around every
/// rectangle keeps nearest-neighbour sampling from bleeding at non-integer zoom or rounding errors.
/// Deterministic: same request order gives the same layout.
/// </summary>
public sealed class ShelfPacker(int pageSize, int maxPages)
{
    public const int GUTTER = 1;

    private readonly List<PageState> _pages = [];

    public int PageSize { get; } = pageSize;

    public int MaxPages { get; } = maxPages;

    public int PageCount => _pages.Count;

    public bool TryPack(int width, int height, out AtlasRect rect)
    {
        var w = width + GUTTER * 2;
        var h = height + GUTTER * 2;
        if (width <= 0 || height <= 0 || w > PageSize || h > PageSize)
            throw new ArgumentOutOfRangeException(nameof(width), $"{width}x{height} does not fit a {PageSize} page");

        for (var i = 0; i < _pages.Count; i++)
        {
            if (_pages[i].TryPlace(w, h, PageSize, out var x, out var y))
            {
                rect = new AtlasRect(i, x + GUTTER, y + GUTTER, width, height);
                return true;
            }
        }

        if (_pages.Count >= MaxPages)
        {
            rect = default;
            return false;
        }

        var page = new PageState();
        _pages.Add(page);
        var placed = page.TryPlace(w, h, PageSize, out var px, out var py);
        System.Diagnostics.Debug.Assert(placed);
        rect = new AtlasRect(_pages.Count - 1, px + GUTTER, py + GUTTER, width, height);
        return true;
    }

    private sealed class PageState
    {
        private int _shelfY;
        private int _shelfHeight;
        private int _cursorX;

        public bool TryPlace(int w, int h, int pageSize, out int x, out int y)
        {
            var fitsShelf = _shelfHeight == 0 ? _shelfY + h <= pageSize : h <= _shelfHeight;
            if (_cursorX + w <= pageSize && fitsShelf)
            {
                x = _cursorX;
                y = _shelfY;
                _cursorX += w;
                _shelfHeight = Math.Max(_shelfHeight, h);
                return true;
            }

            var nextY = _shelfY + _shelfHeight;
            if (w <= pageSize && nextY + h <= pageSize)
            {
                _shelfY = nextY;
                _shelfHeight = h;
                x = 0;
                y = _shelfY;
                _cursorX = w;
                return true;
            }

            x = y = 0;
            return false;
        }
    }
}
