using BotFarm.Core.Extensions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;

namespace BotFarm.Core.UnitTests.Extensions;

[TestFixture]
public class CallbackQueryExtensionsTests
{
    private ITelegramBotClient _client = null!;
    private ILogger _logger = null!;

    [SetUp]
    public void SetUp()
    {
        _client = Substitute.For<ITelegramBotClient>();
        _logger = Substitute.For<ILogger>();
    }

    [Test]
    public async Task TryAnswerCallbackQuery_SendsAnswer()
    {
        await _client.TryAnswerCallbackQuery("cb", _logger, text: "Done", showAlert: true);

        await _client.Received(1).SendRequest(
            Arg.Is<AnswerCallbackQueryRequest>(r => r.CallbackQueryId == "cb" && r.Text == "Done" && r.ShowAlert),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public void TryAnswerCallbackQuery_WhenQueryExpired_DoesNotThrow()
    {
        StubError("Bad Request: query is too old and response timeout expired or query ID is invalid");

        Assert.DoesNotThrowAsync(() => _client.TryAnswerCallbackQuery("cb", _logger));
    }

    [Test]
    public void TryAnswerCallbackQuery_WhenOtherError_Throws()
    {
        StubError("Bad Request: MESSAGE_TOO_LONG");

        Assert.ThrowsAsync<ApiRequestException>(() => _client.TryAnswerCallbackQuery("cb", _logger));
    }

    private void StubError(string message)
    {
        _client.SendRequest(Arg.Any<AnswerCallbackQueryRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiRequestException(message, 400));
    }
}
