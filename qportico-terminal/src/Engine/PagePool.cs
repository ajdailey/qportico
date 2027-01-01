namespace QPortico.Terminal.Engine;

/// <summary>
/// Limits the memory of one terminal's scrollback and pictures together. While the rows are wrapped
/// again, the old and the new scrollback share the limit.
/// </summary>
/// <param name="most">The most pages, at least 2.</param>
internal sealed class PagePool(int most = PagePool.Most)
{
    /// <summary>The most pages, unless a test sets fewer: 256 MB.</summary>
    internal const int Most = 1024;

    private Page? _spare;

    /// <summary>The pictures that share the limit, if there can be any.</summary>
    internal PictureStore? Pictures { get; set; }

    /// <summary>The pages that exist, a spare one included.</summary>
    internal int Count { get; private set; }

    /// <summary>True when the pages and the pictures need more than the limit.</summary>
    internal bool IsOver => Count > Allowed;

    /// <summary>The pages that the pictures leave.</summary>
    private int Allowed => most - (int)(((Pictures?.Bytes ?? 0) + Page.Bytes - 1) / Page.Bytes);

    /// <summary>
    /// Gives an empty page, or null at the limit. The last page is kept for a scrollback that has
    /// none, so that it can always store a row, however much the pictures take.
    /// </summary>
    /// <param name="hasPages">True when the scrollback has a page.</param>
    internal Page? Rent(bool hasPages)
    {
        var used = Count - (_spare == null ? 0 : 1);
        if (used >= (hasPages ? Allowed - 1 : most))
        {
            return null;
        }
        if (_spare is { } spare)
        {
            _spare = null;
            return spare;
        }
        Count++;
        return new Page();
    }

    /// <summary>Takes a page back. One is kept, so that steady output allocates nothing.</summary>
    /// <param name="page">The page, which the caller stops using.</param>
    internal void Return(Page page)
    {
        if (_spare == null && !IsOver)
        {
            _spare = page;
        }
        else
        {
            Count--;
        }
    }

    /// <summary>Gives up the page that is not in use, if there is one.</summary>
    internal void DropSpare()
    {
        if (_spare != null)
        {
            _spare = null;
            Count--;
        }
    }
}
