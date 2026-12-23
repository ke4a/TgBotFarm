using BotFarm.Shared.Utilities;
using BotFarm.TestKit;
using Microsoft.JSInterop;
using Microsoft.JSInterop.Infrastructure;
using NSubstitute;

namespace BotFarm.Shared.UnitTests.Utilities;

[TestFixture]
public class BrowserFileTests
{
    private IJSRuntime _jsRuntime = default!;
    private IJSObjectReference _module = default!;
    private string? _downloadedName;
    private string? _downloadedContent;

    [SetUp]
    public void SetUp()
    {
        _downloadedName = null;
        _downloadedContent = null;
        _jsRuntime = Substitute.For<IJSRuntime>();
        _module = Substitute.For<IJSObjectReference>();
        _jsRuntime.InvokeAsync<IJSObjectReference>("import", Arg.Any<object?[]?>()).Returns(_module);
        _module.InvokeAsync<IJSVoidResult>("download", Arg.Any<object?[]?>()).Returns(callInfo =>
        {
            var args = callInfo.ArgAt<object?[]?>(1)!;
            _downloadedName = args[0] as string;
            using var reader = new StreamReader(((DotNetStreamReference)args[1]!).Stream);
            _downloadedContent = reader.ReadToEnd();
            return new ValueTask<IJSVoidResult>(default(IJSVoidResult)!);
        });
    }

    [Test]
    public async Task DownloadAsync_StreamsTheFileThroughTheSharedModuleUnderTheDownloadName()
    {
        using var tempDirectory = new TempDirectoryScope(nameof(BrowserFileTests));
        var path = tempDirectory.GetPath("20261128050000.zip");
        await File.WriteAllTextAsync(path, "archive content");

        await _jsRuntime.DownloadAsync(path, "backup.zip");

        using (Assert.EnterMultipleScope())
        {
            await _jsRuntime.Received(1).InvokeAsync<IJSObjectReference>(
                "import",
                Arg.Is<object?[]?>(args => args != null && args[0] as string == BrowserFile.ModulePath));
            Assert.That(_downloadedName, Is.EqualTo("backup.zip"));
            Assert.That(_downloadedContent, Is.EqualTo("archive content"));
        }
    }

    [Test]
    public async Task DownloadAsync_WhileAnotherWriterHasTheFileOpen_StreamsItsContent()
    {
        using var tempDirectory = new TempDirectoryScope(nameof(BrowserFileTests));
        var path = tempDirectory.GetPath("botfarm.log");
        await using (var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
        {
            await writer.WriteAsync("log line"u8.ToArray());
            await writer.FlushAsync();

            await _jsRuntime.DownloadAsync(path, "botfarm.log");
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_downloadedName, Is.EqualTo("botfarm.log"));
            Assert.That(_downloadedContent, Is.EqualTo("log line"));
        }
    }

    [Test]
    public async Task DownloadAsync_OfAStream_StreamsItsContentUnderTheDownloadName()
    {
        using var content = new MemoryStream("stream content"u8.ToArray());

        await _jsRuntime.DownloadAsync(content, "history.csv");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_downloadedName, Is.EqualTo("history.csv"));
            Assert.That(_downloadedContent, Is.EqualTo("stream content"));
        }

        await _module.Received(1).DisposeAsync();
    }

    [Test]
    public async Task DownloadAsync_ReleasesTheModule()
    {
        using var tempDirectory = new TempDirectoryScope(nameof(BrowserFileTests));
        var path = tempDirectory.GetPath("botfarm.log");
        await File.WriteAllTextAsync(path, "log line");

        await _jsRuntime.DownloadAsync(path, "botfarm.log");

        await _module.Received(1).DisposeAsync();
    }
}
