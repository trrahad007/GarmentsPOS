namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>The user performing the current operation, or null values for system work such as seeding.</summary>
public interface ICurrentUser
{
    string? UserId { get; }

    string? UserName { get; }
}
