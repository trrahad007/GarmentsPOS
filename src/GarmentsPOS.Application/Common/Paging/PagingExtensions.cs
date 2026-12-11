using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Common.Paging;

public static class PagingExtensions
{
    /// <summary>
    /// Runs a COUNT and one page query on the database. The query must be ordered (OrderBy/ThenBy) so pages are
    /// stable; project to a DTO (<c>Select</c>) first to fetch only the needed columns.
    /// A page beyond the end returns the last page.
    /// </summary>
    /// <exception cref="InvalidOperationException">The query has no ordering (a programming error).</exception>
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> source, PageRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);

        if (!OrderingDetector.IsOrdered(source.Expression))
        {
            throw new InvalidOperationException("Paged queries must be ordered (OrderBy/ThenBy) so that pages are stable.");
        }

        var total = await source.CountAsync(cancellationToken).ConfigureAwait(false);
        var lastPage = Math.Max(1, (int)Math.Ceiling(total / (double)request.PageSize));
        var page = Math.Min(request.Page, lastPage);

        var items = await source
            .Skip((page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new PagedResult<T>(items, page, request.PageSize, total);
    }

    private sealed class OrderingDetector : ExpressionVisitor
    {
        private bool _found;

        public static bool IsOrdered(Expression expression)
        {
            var detector = new OrderingDetector();
            detector.Visit(expression);
            return detector._found;
        }

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (node.Method.DeclaringType == typeof(Queryable)
                && node.Method.Name is nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending)
                    or nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending))
            {
                _found = true;
                return node;
            }

            return base.VisitMethodCall(node);
        }
    }
}
