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
    /// Streams the server file at <paramref name="path"/> to the browser, which saves it as
    /// <paramref name="downloadName"/>. The file can be read while another process is still writing it.
    /// </summary>
    public static async Task DownloadAsync(this IJSRuntime js, string path, string downloadName)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        await js.DownloadAsync(stream, downloadName);
    }

    /// <summary>
    /// Streams <paramref name="content"/> to the browser, which saves it as <paramref name="downloadName"/>, and closes
    /// the stream.
    /// </summary>
    public static async Task DownloadAsync(this IJSRuntime js, Stream content, string downloadName)
    {
        ArgumentNullException.ThrowIfNull(js);

        using var streamRef = new DotNetStreamReference(content);
        await using var module = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
        await module.InvokeVoidAsync("download", downloadName, streamRef);
    }
}
