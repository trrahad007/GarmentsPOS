using Microsoft.AspNetCore.Identity;

namespace GarmentsPOS.Infrastructure.Identity;

public sealed class ApplicationRole : IdentityRole
{
    public ApplicationRole()
    {
    }

    public ApplicationRole(string roleName)
        : base(roleName)
    {
    }

    public string? Description { get; set; }
}
