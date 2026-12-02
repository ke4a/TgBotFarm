using Microsoft.AspNetCore.Components.Authorization;

namespace BotFarm.Shared.Utilities;

/// <summary>
/// Reads the signed-in administrator from an <see cref="AuthenticationStateProvider"/>.
/// </summary>
public static class AuthenticationStateProviderExtensions
{
    /// <summary>
    /// The signed-in administrator's name, or <see cref="string.Empty"/> when the user has none.
    /// </summary>
    public static async Task<string> GetUserNameAsync(this AuthenticationStateProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var authenticationState = await provider.GetAuthenticationStateAsync();
        return authenticationState.User.Identity?.Name ?? string.Empty;
    }
}
