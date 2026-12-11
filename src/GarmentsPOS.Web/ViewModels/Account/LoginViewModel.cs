using System.ComponentModel.DataAnnotations;

namespace GarmentsPOS.Web.ViewModels.Account;

public sealed class LoginViewModel
{
    [Required(ErrorMessage = "Enter your username or email.")]
    [StringLength(256)]
    [Display(Name = "Username or email")]
    public string Login { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter your password.")]
    [StringLength(128)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    public string? ReturnUrl { get; set; }
}
