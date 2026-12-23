using BotFarm.Authentication;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;
using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace BotFarm.Pages.Account;

/// <summary>
/// Handles interactive sign-in to the BotFarm dashboard.
/// </summary>
public class LoginModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAdminHistory _history;
    private readonly IStringLocalizer<LoginModel> _localizer;

    public LoginModel(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        IAdminHistory history,
        IStringLocalizer<LoginModel> localizer)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _history = history;
        _localizer = localizer;
    }

    [BindProperty]
    public string UserName { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? ErrorMessage { get; set; }

    /// <summary>
    /// Redirects first-run visitors to the one-time setup flow before showing the login page.
    /// </summary>
    public async Task<IActionResult> OnGet()
    {
        // No admin account yet -> send visitors through the one-time setup flow instead.
        if (!await _userManager.HasAnyUserAsync(HttpContext?.RequestAborted ?? default))
        {
            return RedirectToPage("/Account/Setup");
        }

        return Page();
    }

    /// <summary>
    /// Validates credentials, signs the user into the dashboard and records the attempt in the history.
    /// </summary>
    public async Task<IActionResult> OnPost()
    {
        if (string.IsNullOrWhiteSpace(UserName) || string.IsNullOrWhiteSpace(Password))
        {
            ErrorMessage = _localizer["Login.Error.Required"];
            return Page();
        }

        // Looked up here so that the history gets the stored user name and never the entered text.
        var user = await _userManager.FindByNameAsync(UserName);
        var result = user is null
            ? SignInResult.Failed
            : await _signInManager.PasswordSignInAsync(user, Password, isPersistent: true, lockoutOnFailure: true);

        await _history.RecordAsync(new AdminHistoryEntry
        {
            Administrator = user?.UserName,
            Action = AdminActions.AccessSignIn,
            Result = result.Succeeded ? AdminHistoryResult.Done : AdminHistoryResult.Failed,
            Reason = (user, result) switch
            {
                (null, _) => AdminActions.Reasons.UnknownUser,
                (_, { Succeeded: true }) => null,
                (_, { IsLockedOut: true }) => AdminActions.Reasons.LockedOut,
                _ => AdminActions.Reasons.InvalidCredentials
            }
        });

        if (result.Succeeded)
        {
            return LocalRedirect(string.IsNullOrEmpty(ReturnUrl) ? "~/" : ReturnUrl);
        }

        ErrorMessage = result.IsLockedOut
            ? _localizer["Login.Error.LockedOut"]
            : _localizer["Login.Error.InvalidCredentials"];

        return Page();
    }
}
