using Telegram.Bot.Types;

namespace BotFarm.Core.Abstractions;

/// <summary>A config button that switches an on/off chat setting and shows its state on the main screen.</summary>
public interface IConfigToggle : IConfigButton
{
    /// <summary>Whether the setting is on in the chat.</summary>
    Task<bool> IsOn(long chatId);

    /// <summary>Saves the setting's state for the chat.</summary>
    Task SetOn(long chatId, bool on);

    Task ICallbackHandler.Handle(string callbackId, Message message, User user, string parameter, string language)
        => Task.CompletedTask;
}
