namespace BotFarm.Localization;

/// <summary>
/// Decides which requests belong to the admin UI and therefore take their culture from the operator's language.
/// </summary>
/// <remarks>
/// Bot webhooks and health endpoints run in the server's default culture, so culture-sensitive bot code behaves the
/// same whatever the caller sends.
/// </remarks>
public static class AdminLocalizationScope
{
    private static readonly PathString[] ExcludedSegments = ["/api", "/health", "/healthz"];

    /// <summary>
    /// Whether <paramref name="path"/> belongs to the admin UI.
    /// </summary>
    public static bool Applies(PathString path) =>
        !ExcludedSegments.Any(segment => path.StartsWithSegments(segment, StringComparison.OrdinalIgnoreCase));
}
