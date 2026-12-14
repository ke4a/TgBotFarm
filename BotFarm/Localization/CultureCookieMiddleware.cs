using Microsoft.AspNetCore.Localization;

namespace BotFarm.Localization;

/// <summary>
/// Stores the culture each admin UI page was served in, so the language cookie records the first-visit choice and stays
/// valid for a year after the last visit.
/// </summary>
public sealed class CultureCookieMiddleware
{
    private readonly RequestDelegate _next;

    /// <summary>
    /// Creates the middleware in front of <paramref name="next"/>.
    /// </summary>
    public CultureCookieMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        _next = next;
    }

    /// <summary>
    /// Writes the language cookie for page requests, then calls the next middleware.
    /// </summary>
    public Task InvokeAsync(HttpContext context)
    {
        if (IsDocumentRequest(context.Request)
            && context.Features.Get<IRequestCultureFeature>() is { } feature)
        {
            CultureCookie.Append(context.Response, context.Request, feature.RequestCulture.UICulture);
        }

        return _next(context);
    }

    private static bool IsDocumentRequest(HttpRequest request) =>
        HttpMethods.IsGet(request.Method)
        && request.Headers.Accept.Any(value =>
            value?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true);
}
