using System.ComponentModel.DataAnnotations;

namespace Hub.ViewModels;

public sealed class ForgotPasswordViewModel
{
    [Required]
    [StringLength(254)]
    [Display(Name = "Email")]
    public required string Email { get; init; }

    public string RecaptchaToken { get; init; } = string.Empty;
}