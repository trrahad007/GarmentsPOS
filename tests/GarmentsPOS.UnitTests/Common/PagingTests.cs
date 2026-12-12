using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.UnitTests.Support;

namespace GarmentsPOS.UnitTests.Common;

public sealed class PagingTests : IDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(null, null, 1, 25)]
    [InlineData(0, 0, 1, 1)]
    [InlineData(-3, 500, 1, 100)]
    [InlineData(4, 10, 4, 10)]
    public void Page_requests_are_clamped_to_safe_values(int? page, int? size, int expectedPage, int expectedSize)
    {
        var request = new PageRequest(page, size);

        Assert.Equal(expectedPage, request.Page);
        Assert.Equal(expectedSize, request.PageSize);
    }

    [Fact]
    public void Paged_result_exposes_pager_numbers()
    {
        var result = new PagedResult<int>([11, 12, 13, 14, 15, 16, 17, 18, 19, 20], Page: 2, PageSize: 10, TotalCount: 23);

        Assert.Equal(3, result.TotalPages);
        Assert.True(result.HasPrevious);
        Assert.True(result.HasNext);
        Assert.Equal(11, result.FirstItem);
        Assert.Equal(20, result.LastItem);
    }

    [Fact]
    public void Empty_result_has_no_pages()
    {
        var result = new PagedResult<int>([], 1, 25, 0);

        Assert.Equal(0, result.TotalPages);
        Assert.False(result.HasNext);
        Assert.Equal(0, result.FirstItem);
    }

    [Fact]
    public async Task Database_paging_counts_and_takes_one_ordered_page()
    {
        await SeedAsync(23);
        await using var context = _db.CreateContext();

        var page = await context.TestProducts.OrderBy(p => p.Name).Select(p => p.Name).ToPagedResultAsync(new PageRequest(3, 10), _ct);

        Assert.Equal(23, page.TotalCount);
        Assert.Equal(["Item 20", "Item 21", "Item 22"], page.Items);
        Assert.False(page.HasNext);
    }

    [Fact]
    public async Task A_page_past_the_end_returns_the_last_page()
    {
        await SeedAsync(5);
        await using var context = _db.CreateContext();

        var page = await context.TestProducts.OrderBy(p => p.Name).Select(p => p.Name).ToPagedResultAsync(new PageRequest(9, 2), _ct);

        Assert.Equal(3, page.Page);
        Assert.Equal(["Item 04"], page.Items);
    }

    private async Task SeedAsync(int count)
    {
        await using var context = _db.CreateContext();
        for (var i = 0; i < count; i++)
        {
            context.TestProducts.Add(new TestProduct { Name = $"Item {i:00}", Price = 100m });
        }

        await context.SaveChangesAsync(_ct);
    }

    [Fact]
    public async Task Unordered_queries_are_rejected()
    {
        await using var context = _db.CreateContext();

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.TestProducts.Select(p => p.Name).ToPagedResultAsync(new PageRequest(), _ct));
    }
}
