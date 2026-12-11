namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>Information about the current request, recorded in the audit log.</summary>
public interface IRequestContext
{
    string? IpAddress { get; }

    string? CorrelationId { get; }

    string? UserAgent { get; }
}
