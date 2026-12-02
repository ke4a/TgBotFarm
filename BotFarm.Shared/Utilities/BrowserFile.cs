using Microsoft.JSInterop;

namespace BotFarm.Shared.Utilities;

/// <summary>
/// Sends files on the server to the browser as downloads.
/// </summary>
internal static class BrowserFile
{
    /// <summary>
    /// The JavaScript module that saves a streamed file in the browser.
    /// </summary>
    internal const string ModulePath = "./_content/BotFarm.Shared/js/browserFile.js";

    /// <summary>
    /// Streams the file at <paramref name="path"/> to the browser, which saves it as
    /// <paramref name="downloadName"/>. The file can be read while another process is still writing it.
    /// </summary>
    /// <param name="js">The JavaScript runtime of the current circuit.</param>
    /// <param name="path">The full path of the file on the server.</param>
    /// <param name="downloadName">The file name the browser saves the download under.</param>
    public static async Task DownloadAsync(this IJSRuntime js, string path, string downloadName)
    {
        ArgumentNullException.ThrowIfNull(js);

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var streamRef = new DotNetStreamReference(stream);
        await using var module = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
        await module.InvokeVoidAsync("download", downloadName, streamRef);
    }
}
