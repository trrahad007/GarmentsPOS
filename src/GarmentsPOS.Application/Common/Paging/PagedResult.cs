namespace GarmentsPOS.Application.Common.Paging;

/// <summary>One page of results plus the numbers a pager needs.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => TotalCount == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public bool HasPrevious => Page > 1;

    public bool HasNext => Page < TotalPages;

    /// <summary>1-based position of the first item on this page (0 when empty).</summary>
    public int FirstItem => TotalCount == 0 ? 0 : ((Page - 1) * PageSize) + 1;

    public int LastItem => TotalCount == 0 ? 0 : FirstItem + Items.Count - 1;
}
