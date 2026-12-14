using System.Globalization;
using Microsoft.AspNetCore.Localization;

namespace BotFarm.Localization;

/// <summary>
/// Writes the admin UI language cookie read by <see cref="CookieRequestCultureProvider"/>.
/// </summary>
public static class CultureCookie
{
    /// <summary>
    /// How long the browser keeps the cookie.
    /// </summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(365);

    /// <summary>
    /// Appends the language cookie for <paramref name="culture"/> to <paramref name="response"/>, valid for one year.
    /// </summary>
    public static void Append(HttpResponse response, HttpRequest request, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(culture);

        response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions
            {
                MaxAge = MaxAge,
                Path = "/",
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = request.IsHttps,
                IsEssential = true,
            });
    }
}
