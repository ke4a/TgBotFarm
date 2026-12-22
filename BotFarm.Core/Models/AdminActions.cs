namespace BotFarm.Core.Models;

/// <summary>
/// Codes of the administrator actions in the history. The part before the dot is the action type.
/// </summary>
/// <remarks>Codes are stored, so changing one orphans the entries that carry it.</remarks>
public static class AdminActions
{
    public const string SettingsSave = "settings.save";
    public const string SettingsReset = "settings.reset";
    public const string BotEnable = "bot.enable";
    public const string BotDisable = "bot.disable";
    public const string BotRetry = "bot.retry";
    public const string BotDropUpdates = "bot.drop-updates";
    public const string MessageBroadcast = "message.broadcast";
    public const string MessageSend = "message.send";
    public const string ChatDelete = "chat.delete";
    public const string ChatCleanup = "chat.cleanup";
    public const string ProfileTexts = "profile.texts";
    public const string ProfilePhotoSet = "profile.photo-set";
    public const string ProfilePhotoRemove = "profile.photo-remove";
    public const string ProfileSettings = "profile.settings";
    public const string BackupCreate = "backup.create";
    public const string BackupCopy = "backup.copy";
    public const string BackupDownload = "backup.download";
    public const string BackupRestore = "backup.restore";
    public const string BackupDelete = "backup.delete";
    public const string AccessSignIn = "access.sign-in";
    public const string AccessSetup = "access.setup";
    public const string RefundDonation = "refund.donation";
    public const string AppShutdown = "app.shutdown";

    /// <summary>Every action code.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        SettingsSave, SettingsReset,
        BotEnable, BotDisable, BotRetry, BotDropUpdates,
        MessageBroadcast, MessageSend,
        ChatDelete, ChatCleanup,
        ProfileTexts, ProfilePhotoSet, ProfilePhotoRemove, ProfileSettings,
        BackupCreate, BackupCopy, BackupDownload, BackupRestore, BackupDelete,
        AccessSignIn, AccessSetup,
        RefundDonation,
        AppShutdown
    ];

    /// <summary>
    /// Action types.
    /// </summary>
    public static class Types
    {
        public const string Settings = "settings";
        public const string Bot = "bot";
        public const string Message = "message";
        public const string Chat = "chat";
        public const string Profile = "profile";
        public const string Backup = "backup";
        public const string Access = "access";
        public const string Refund = "refund";
        public const string App = "app";

        /// <summary>Every action type.</summary>
        public static IReadOnlyList<string> All { get; } =
            [Settings, Bot, Message, Chat, Profile, Backup, Access, Refund, App];
    }

    /// <summary>
    /// Reasons of a partial or failed result. A backup or profile failure is recorded under the name of its
    /// <see cref="BackupOperationFailure"/> or <see cref="BotProfileFailureKind"/> instead.
    /// </summary>
    public static class Reasons
    {
        public const string NotApplied = "NotApplied";
        public const string StoreUnavailable = "StoreUnavailable";
        public const string Unreachable = "Unreachable";
        public const string SomeChatsFailed = "SomeChatsFailed";
        public const string AllChatsFailed = "AllChatsFailed";
        public const string RefusedByTelegram = "RefusedByTelegram";
        public const string AlreadyRefunded = "AlreadyRefunded";
        public const string InvalidCredentials = "InvalidCredentials";
        public const string UnknownUser = "UnknownUser";
        public const string LockedOut = "LockedOut";
        public const string Unexpected = "Unexpected";
    }

    /// <summary>
    /// Codes of <see cref="AdminHistoryDetail"/>.
    /// </summary>
    public static class Details
    {
        public const string Changed = "changed";
        public const string Replaced = "replaced";
        public const string Cleared = "cleared";
        public const string NotChanged = "not-changed";
        public const string Sent = "sent";
        public const string Unreachable = "unreachable";
        public const string Failed = "failed";
        public const string Deleted = "deleted";
        public const string Found = "found";
        public const string From = "from";
        public const string DeletedFrom = "deleted-from";
        public const string NotDeletedFrom = "not-deleted-from";
        public const string Stars = "stars";
        public const string TelegramError = "telegram-error";
    }
}
