namespace BotFarm.Core.Abstractions;

/// <summary>A button a bot adds to the main screen of its /config dialog.</summary>
public interface IConfigButton : ICallbackHandler
{
    /// <summary>The language-file key of the button's label.</summary>
    string LabelKey { get; }

    /// <summary>Whether only administrators may press the button and the buttons on its screens.</summary>
    bool AdminOnly { get; }

    /// <summary>Whether the button is shown; presses of it and of the buttons on its screens do nothing while it is unavailable.</summary>
    bool IsAvailable => true;
}
