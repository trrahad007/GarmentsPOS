namespace GarmentsPOS.Application.Common.Paging;

/// <summary>The non-generic numbers of a <see cref="PagedResult{T}"/>, for pager views.</summary>
public sealed record PageInfo(int Page, int PageSize, int TotalCount, int TotalPages, int FirstItem, int LastItem)
{
    public bool HasPrevious => Page > 1;

    public bool HasNext => Page < TotalPages;
}

public static class PageInfoExtensions
{
    public static PageInfo ToPageInfo<T>(this PagedResult<T> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new PageInfo(result.Page, result.PageSize, result.TotalCount, result.TotalPages, result.FirstItem, result.LastItem);
    }
}
