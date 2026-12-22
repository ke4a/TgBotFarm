namespace BotFarm.Core.Exceptions;

public sealed class BotControlBusyException : InvalidOperationException
{
    public BotControlBusyException(string botName)
        : base($"Another operation on bot '{botName}' is in progress, or the bot is not available.")
    {
        BotName = botName;
    }

    public string BotName { get; }
}
