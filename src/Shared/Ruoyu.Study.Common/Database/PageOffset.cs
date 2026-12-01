namespace Ruoyu.Study.Common.Database;

public static class PageOffset
{
    // Lists report an int total, so this offset is past the last row even at maximum capacity.
    public static int FromPage(int page, int pageSize) =>
        (int)Math.Min(((long)page - 1) * pageSize, int.MaxValue);
}
