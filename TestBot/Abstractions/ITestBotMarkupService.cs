using BotFarm.Core.Abstractions;
using Telegram.Bot.Types.ReplyMarkups;

namespace TestBot.Abstractions;

/// <summary>
/// Builds TestBot-specific inline keyboards.
/// </summary>
public interface ITestBotMarkupService : IMarkupService
{
    /// <summary>
    /// Creates the confirmation screen's keyboard for clearing a chat's stored GIF data: Yes, No and Back.
    /// </summary>
    InlineKeyboardMarkup GenerateClearChatDataMarkup(string language);
}
