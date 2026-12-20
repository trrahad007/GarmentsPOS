using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Domain.Administration;

namespace GarmentsPOS.Web.Areas.Administration.ViewModels;

public sealed record AuditLogListViewModel(PagedResult<AuditLogRow> Rows, AuditLogQuery Query, IReadOnlyList<string> EntityNames, bool BusinessOnly)
{
    public bool IsFiltered => !string.IsNullOrWhiteSpace(Query.Entity) || !string.IsNullOrWhiteSpace(Query.EntityId) || Query.Action is not null
        || !string.IsNullOrWhiteSpace(Query.User) || Query.From is not null || Query.To is not null;
}

public static class AuditLabels
{
    public static (string Text, string Badge) Action(AuditAction action) => action switch
    {
        AuditAction.Create => ("Created", "gp-badge--success"),
        AuditAction.Update => ("Changed", "gp-badge--info"),
        AuditAction.SoftDelete => ("Removed", "gp-badge--warning"),
        AuditAction.Delete => ("Deleted", "gp-badge--danger"),
        _ => (action.ToString(), "gp-badge--neutral"),
    };
}
