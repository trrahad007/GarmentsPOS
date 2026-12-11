namespace GarmentsPOS.Application.Security;

/// <summary>Custom claims added to the sign-in cookie by the claims principal factory.</summary>
public static class AppClaimTypes
{
    public const string Permission = "gp:permission";
    public const string FullName = "gp:full_name";
    public const string EmployeeId = "gp:employee_id";
    public const string SupplierId = "gp:supplier_id";
    public const string MustChangePassword = "gp:must_change_password";
}
