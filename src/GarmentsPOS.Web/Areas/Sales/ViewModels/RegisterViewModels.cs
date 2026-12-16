using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Domain.Sales;

namespace GarmentsPOS.Web.Areas.Sales.ViewModels;

/// <summary>The cash register page: either the open form or the signed-in employee's open session.</summary>
public sealed class RegisterPageViewModel
{
    public RegisterSessionDetails? Session { get; init; }

    public IReadOnlyList<RegisterOption> Registers { get; init; } = [];

    public OpenRegisterInput Open { get; init; } = new();

    public CloseRegisterInput Close { get; init; } = new();

    public IReadOnlyList<string> Errors { get; init; } = [];
}

public sealed class OpenRegisterInput
{
    [Display(Name = "Register")]
    public int? RegisterId { get; set; }

    [Display(Name = "Opening float")]
    public decimal? OpeningFloat { get; set; }

    public string? Notes { get; set; }
}

public sealed class CloseRegisterInput
{
    public Guid Version { get; set; }

    [Display(Name = "Cash counted")]
    public decimal? CountedCash { get; set; }

    public string? Notes { get; set; }

    /// <summary>Required when someone other than the opener closes the session.</summary>
    public string? Reason { get; set; }
}

public sealed record RegisterSessionListViewModel(PagedResult<RegisterSessionRow> Rows, RegisterSessionQuery Query)
{
    public bool IsFiltered => Query.Status is not null || Query.From is not null || Query.To is not null;
}

public sealed record RegisterSessionDetailsViewModel(RegisterSessionDetails Session, bool CanForceClose, IReadOnlyList<string> Errors)
{
    public bool ShowForceClose => CanForceClose && !Session.IsMine && Session.Status == CashRegisterSessionStatus.Open;
}

public static class RegisterLabels
{
    public static (string Text, string Badge) Status(CashRegisterSessionStatus status) => status switch
    {
        CashRegisterSessionStatus.Open => ("Open", "gp-badge--success"),
        _ => ("Closed", "gp-badge--neutral"),
    };

    /// <summary>"Short ৳120.00", "Over ৳5.00" or "Exact".</summary>
    public static (string Text, string Badge) Variance(decimal? variance) => variance switch
    {
        null => ("—", "gp-badge--neutral"),
        0m => ("Exact", "gp-badge--success"),
        < 0m => ($"Short {Formatting.Money.Format(-variance.Value)}", "gp-badge--danger"),
        _ => ($"Over {Formatting.Money.Format(variance.Value)}", "gp-badge--warning"),
    };
}
