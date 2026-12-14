using BotFarm.Core.Abstractions;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BotFarm.Localization;

/// <summary>
/// Maps the endpoint that switches the admin UI language.
/// </summary>
public static class AdminLanguageEndpoints
{
    /// <summary>
    /// The path of the language switch endpoint.
    /// </summary>
    public const string SetCulturePath = "/culture/set";

    /// <summary>
    /// Maps anonymous <c>GET /culture/set</c>, which stores a supported <c>culture</c> in the language cookie and
    /// redirects to <c>returnUrl</c>.
    /// </summary>
    /// <remarks>
    /// Only a local <c>returnUrl</c> is followed, so the endpoint cannot be used as an open redirect.
    /// </remarks>
    public static IEndpointRouteBuilder MapAdminLanguageEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(SetCulturePath, SetCulture).AllowAnonymous();
        return endpoints;
    }

    private static IResult SetCulture(
        HttpContext context,
        IAdminLanguageCatalog catalog,
        string? culture,
        string? returnUrl)
    {
        if (catalog.Find(culture) is { } language)
        {
            CultureCookie.Append(context.Response, context.Request, language.Culture);
        }

        return Results.Redirect(RedirectHttpResult.IsLocalUrl(returnUrl) ? returnUrl! : "/");
    }
}
