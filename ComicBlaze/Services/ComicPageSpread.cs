namespace ComicBlaze.Services;

internal readonly record struct ComicPageSpread(int FirstIndex, int LastIndex)
{
    public static ComicPageSpread ForPage(int pageIndex, int pageCount, bool twoPages)
    {
        if (!twoPages || pageIndex == 0)
        {
            return new(pageIndex, pageIndex);
        }

        // The cover stands alone. Spreads start on pages 2, 4, 6, and so on.
        var firstIndex = pageIndex % 2 == 0 ? pageIndex - 1 : pageIndex;
        return new(firstIndex, System.Math.Min(firstIndex + 1, pageCount - 1));
    }

    public int? GetFacingIndex(int pageIndex) =>
        FirstIndex == LastIndex ? null
        : pageIndex == FirstIndex ? LastIndex
        : FirstIndex;

    public int NextIndex => LastIndex + 1;

    public int PreviousIndex(bool twoPages) =>
        twoPages && FirstIndex > 1 ? FirstIndex - 2 : FirstIndex - 1;
}
