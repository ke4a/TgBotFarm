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
    /// Maps anonymous <c>GET /culture/set?culture=&lt;name&gt;&amp;returnUrl=&lt;local url&gt;</c>. A supported
    /// <c>culture</c>, matched ignoring case, is stored in the language cookie; any other value is ignored. The
    /// response always redirects: to <c>returnUrl</c> when it is a local URL, and to <c>/</c> otherwise.
    /// </summary>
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
