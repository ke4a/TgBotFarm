using System.Globalization;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Helpers;
using BotFarm.Core.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using MudBlazor;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Color = MudBlazor.Color;

namespace BotFarm.Shared.Components;

/// <summary>
/// What the operator asked for when closing <see cref="ChatInfoDialog"/> with one of its action buttons.
/// </summary>
public enum ChatInfoAction
{
    /// <summary>
    /// Compose a message to the chat.
    /// </summary>
    SendMessage,

    /// <summary>
    /// Delete the chat and the data the bot stores for it.
    /// </summary>
    Delete,
}

/// <summary>
/// The result <see cref="ChatInfoDialog"/> closes with when an action button is used.
/// </summary>
/// <param name="Action">The action the operator chose.</param>
/// <param name="ChatName">The chat name the dialog knows, or <see langword="null"/> when it has none.</param>
public sealed record ChatInfoResult(ChatInfoAction Action, string? ChatName);

/// <summary>
/// Dialog showing what is known about one chat of a bot: the chat's Telegram details, the bot's own membership and
/// permissions in it, its administrators, and the settings the bot stores for it. Each part loads on its own, so a slow
/// or failed request leaves the other parts usable. For a chat the bot cannot reach, the reason is shown together
/// with the stored settings. Closes with a <see cref="ChatInfoResult"/> when the operator picks an action.
/// </summary>
public partial class ChatInfoDialog : DashboardComponentBase, IDisposable
{
    private readonly CancellationTokenSource _disposal = new();
    private readonly CancellationToken _cancellation;
    private readonly Part<ChatFullInfo> _chat = new();
    private readonly Part<int> _memberCount = new();
    private readonly Part<ChatMember> _botMember = new();
    private readonly Part<ChatMember[]> _administrators = new();
    private readonly Part<IReadOnlyList<ChatSettingValue>?> _settings = new();
    private IDatabaseService _databaseService = default!;
    private IBotService _botService = default!;
    private string? _photoUrl;
    private bool _isDisposed;

    [CascadingParameter]
    protected IMudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>
    /// The ID of the chat to show.
    /// </summary>
    [Parameter, EditorRequired]
    public long ChatId { get; set; }

    /// <summary>
    /// The chat name already known to the caller, shown until the chat is loaded and when it cannot be loaded.
    /// </summary>
    [Parameter]
    public string? ChatName { get; set; }

    [Inject] protected IBotRegistry BotRegistry { get; set; } = default!;
    [Inject] protected ILogger<ChatInfoDialog> Logger { get; set; } = default!;
    [Inject] protected IStringLocalizer<ChatInfoDialog> L { get; set; } = default!;

    /// <inheritdoc />
    protected override IStringLocalizer Localizer => L;

    public ChatInfoDialog()
    {
        _cancellation = _disposal.Token;
    }

    /// <summary>
    /// The chat name to show: the loaded chat's name, else <see cref="ChatName"/>, else the chat ID.
    /// </summary>
    protected string DisplayName => KnownName ?? ChatId.ToString(CultureInfo.InvariantCulture);

    private string? KnownName => _chat.Value is { } chat ? GetChatName(chat) : ChatName;

    /// <summary>
    /// Whether the loaded chat has members other than one user, so membership, rights and administrators apply.
    /// </summary>
    protected bool IsMultiUserChat => _chat.Value is { Type: not ChatType.Private };

    protected override async Task OnInitializedAsync()
    {
        _databaseService = BotRegistry.GetService<IDatabaseService>(BotName);
        _botService = BotRegistry.GetService<IBotService>(BotName);

        await Task.WhenAll(LoadSettings(), LoadChat());
    }

    private async Task LoadSettings()
    {
        try
        {
            _settings.Value = await _databaseService.GetChatSettingValues(ChatId);
            _settings.Loaded = true;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load stored settings of chat '{ChatId}'", ChatId);
            _settings.Error = L["ChatInfo.Settings.Error"];
        }

        Refresh();
    }

    private async Task LoadChat()
    {
        await Load(_chat, (client, ct) => client.GetChat(ChatId, ct), "loading a chat", describeUnreachable: true);
        if (_chat.Value is not { } chat)
        {
            return;
        }

        var tasks = new List<Task>();
        if (chat.Photo is { } photo)
        {
            tasks.Add(LoadPhoto(photo));
        }

        if (chat.Type != ChatType.Private)
        {
            tasks.Add(Load(_memberCount, (client, ct) => client.GetChatMemberCount(ChatId, ct), "counting chat members"));
            tasks.Add(Load(_botMember, (client, ct) => client.GetChatMember(ChatId, client.BotId, ct), "loading the bot's membership"));
            tasks.Add(Load(_administrators, (client, ct) => client.GetChatAdministrators(ChatId, returnBots: true, cancellationToken: ct), "loading chat administrators"));
        }

        await Task.WhenAll(tasks);
    }

    /// <summary>
    /// Runs one Telegram request and stores its result or a localized failure message in <paramref name="part"/>.
    /// </summary>
    private async Task Load<T>(
        Part<T> part,
        Func<TelegramBotClient, CancellationToken, Task<T>> fetch,
        string operation,
        bool describeUnreachable = false)
    {
        part.Loading = true;
        try
        {
            part.Value = await fetch(_botService.Client, _cancellation);
            part.Loaded = true;
        }
        catch (OperationCanceledException) when (_isDisposed)
        {
            return;
        }
        catch (BotNotConfiguredException)
        {
            part.Error = L["Common.NotConfigured"];
        }
        catch (RequestException ex)
        {
            LogTelegramFailure(Logger, ex, operation, ChatId);
            part.Error = describeUnreachable && ChatReachability.IsUnreachable(ex)
                ? DescribeUnreachable((ApiRequestException)ex)
                : GetTelegramFailureMessage(ex);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error while {Operation} for chat '{ChatId}'", operation, ChatId);
            part.Error = L["ChatInfo.LoadError"];
        }
        finally
        {
            part.Loading = false;
        }

        Refresh();
    }

    /// <summary>
    /// Downloads the chat's small photo through the bot and keeps it as a data URL, so the browser never needs the
    /// bot token. A failed download leaves the placeholder avatar.
    /// </summary>
    private async Task LoadPhoto(ChatPhoto photo)
    {
        try
        {
            using var stream = new MemoryStream();
            await _botService.Client.GetInfoAndDownloadFile(photo.SmallFileId, stream, _cancellation);
            _photoUrl = "data:image/jpeg;base64," + Convert.ToBase64String(stream.ToArray());
        }
        catch (OperationCanceledException) when (_isDisposed)
        {
            return;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Could not load the photo of chat '{ChatId}'", ChatId);
            return;
        }

        Refresh();
    }

    /// <summary>
    /// The localized reason the bot cannot reach the chat, chosen from Telegram's error description.
    /// </summary>
    private string DescribeUnreachable(ApiRequestException exception)
    {
        var description = exception.Message;
        var key = exception.ErrorCode == 400 ? "ChatInfo.Unreachable.NotFound"
            : Mentions("kicked") ? "ChatInfo.Unreachable.Kicked"
            : Mentions("blocked") ? "ChatInfo.Unreachable.Blocked"
            : Mentions("deactivated") ? "ChatInfo.Unreachable.Deactivated"
            : Mentions("not a member") ? "ChatInfo.Unreachable.NotMember"
            : null;

        return key != null ? L[key] : L["ChatInfo.Unreachable.Other", exception.ErrorCode];

        bool Mentions(string text) => description.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The localized name of the loaded chat's type.
    /// </summary>
    protected string TypeLabel(ChatType type) => type switch
    {
        ChatType.Private => L["ChatInfo.Type.Private"],
        ChatType.Group => L["ChatInfo.Type.Group"],
        ChatType.Supergroup => L["ChatInfo.Type.Supergroup"],
        ChatType.Channel => L["ChatInfo.Type.Channel"],
        _ => type.ToString(),
    };

    /// <summary>
    /// The localized name of a member's status in the chat.
    /// </summary>
    protected string StatusLabel(ChatMemberStatus status) => status switch
    {
        ChatMemberStatus.Creator => L["ChatInfo.Status.Creator"],
        ChatMemberStatus.Administrator => L["ChatInfo.Status.Administrator"],
        ChatMemberStatus.Member => L["ChatInfo.Status.Member"],
        ChatMemberStatus.Restricted => L["ChatInfo.Status.Restricted"],
        ChatMemberStatus.Left => L["ChatInfo.Status.Left"],
        ChatMemberStatus.Kicked => L["ChatInfo.Status.Kicked"],
        _ => status.ToString(),
    };

    /// <summary>
    /// The color marking how much a member with <paramref name="status"/> can do in the chat.
    /// </summary>
    protected static Color StatusColor(ChatMemberStatus status) => status switch
    {
        ChatMemberStatus.Creator or ChatMemberStatus.Administrator => Color.Success,
        ChatMemberStatus.Member => Color.Info,
        ChatMemberStatus.Restricted => Color.Warning,
        _ => Color.Error,
    };

    /// <summary>
    /// What the bot may do in the chat: its administrator permissions when it is an administrator, its own
    /// restrictions when it is restricted, and the chat's default member permissions when it is an ordinary member
    /// of a group. <see langword="null"/> when no permissions apply or are known, such as for the owner or a bot
    /// that is not in the chat.
    /// </summary>
    protected IReadOnlyList<Flag>? BotPermissions(ChatMember bot, ChatFullInfo chat) => bot switch
    {
        ChatMemberAdministrator admin => AdminRights(admin, chat),
        ChatMemberRestricted restricted => MemberPermissions(ToPermissions(restricted), chat),
        ChatMemberMember when chat.Type != ChatType.Channel && chat.Permissions is { } permissions
            => MemberPermissions(permissions, chat),
        _ => null,
    };

    private static ChatPermissions ToPermissions(ChatMemberRestricted restricted) => new()
    {
        CanSendMessages = restricted.CanSendMessages,
        CanSendAudios = restricted.CanSendAudios,
        CanSendDocuments = restricted.CanSendDocuments,
        CanSendPhotos = restricted.CanSendPhotos,
        CanSendVideos = restricted.CanSendVideos,
        CanSendVideoNotes = restricted.CanSendVideoNotes,
        CanSendVoiceNotes = restricted.CanSendVoiceNotes,
        CanSendPolls = restricted.CanSendPolls,
        CanSendOtherMessages = restricted.CanSendOtherMessages,
        CanAddWebPagePreviews = restricted.CanAddWebPagePreviews,
        CanChangeInfo = restricted.CanChangeInfo,
        CanInviteUsers = restricted.CanInviteUsers,
        CanPinMessages = restricted.CanPinMessages,
        CanManageTopics = restricted.CanManageTopics,
    };

    /// <summary>
    /// The administrator rights that matter for the chat's type, each with whether the bot holds it.
    /// </summary>
    protected IReadOnlyList<Flag> AdminRights(ChatMemberAdministrator admin, ChatFullInfo chat)
    {
        var rights = new List<Flag>();
        if (chat.Type == ChatType.Channel)
        {
            rights.Add(new Flag(L["ChatInfo.Right.PostMessages"], admin.CanPostMessages));
            rights.Add(new Flag(L["ChatInfo.Right.EditMessages"], admin.CanEditMessages));
        }

        rights.Add(new Flag(L["ChatInfo.Right.DeleteMessages"], admin.CanDeleteMessages));
        if (chat.Type != ChatType.Channel)
        {
            rights.Add(new Flag(L["ChatInfo.Right.RestrictMembers"], admin.CanRestrictMembers));
            rights.Add(new Flag(L["ChatInfo.Right.PinMessages"], admin.CanPinMessages));
        }

        rights.Add(new Flag(L["ChatInfo.Right.InviteUsers"], admin.CanInviteUsers));
        rights.Add(new Flag(L["ChatInfo.Right.ChangeInfo"], admin.CanChangeInfo));
        if (chat.IsForum)
        {
            rights.Add(new Flag(L["ChatInfo.Right.ManageTopics"], admin.CanManageTopics));
        }

        rights.Add(new Flag(L["ChatInfo.Right.PromoteMembers"], admin.CanPromoteMembers));
        rights.Add(new Flag(L["ChatInfo.Right.ManageVideoChats"], admin.CanManageVideoChats));
        return rights;
    }

    /// <summary>
    /// What a member holding <paramref name="permissions"/> may do in the chat. Sending media counts as allowed
    /// only when every kind of media is allowed.
    /// </summary>
    protected IReadOnlyList<Flag> MemberPermissions(ChatPermissions permissions, ChatFullInfo chat)
    {
        var sendMedia = permissions.CanSendAudios
            && permissions.CanSendDocuments
            && permissions.CanSendPhotos
            && permissions.CanSendVideos
            && permissions.CanSendVideoNotes
            && permissions.CanSendVoiceNotes;

        var flags = new List<Flag>
        {
            new(L["ChatInfo.Perm.SendMessages"], permissions.CanSendMessages),
            new(L["ChatInfo.Perm.SendMedia"], sendMedia),
            new(L["ChatInfo.Perm.SendOther"], permissions.CanSendOtherMessages),
            new(L["ChatInfo.Perm.SendPolls"], permissions.CanSendPolls),
            new(L["ChatInfo.Perm.WebPreviews"], permissions.CanAddWebPagePreviews),
            new(L["ChatInfo.Right.InviteUsers"], permissions.CanInviteUsers),
            new(L["ChatInfo.Right.PinMessages"], permissions.CanPinMessages),
            new(L["ChatInfo.Right.ChangeInfo"], permissions.CanChangeInfo),
        };
        if (chat.IsForum)
        {
            flags.Add(new Flag(L["ChatInfo.Right.ManageTopics"], permissions.CanManageTopics == true));
        }

        return flags;
    }

    /// <summary>
    /// The administrators with the owner first, then people before bots, each group in name order.
    /// </summary>
    protected static IEnumerable<ChatMember> SortAdministrators(IEnumerable<ChatMember> administrators) =>
        administrators
            .OrderByDescending(member => member.Status == ChatMemberStatus.Creator)
            .ThenBy(member => member.User.IsBot)
            .ThenBy(member => GetUserName(member.User), StringComparer.CurrentCultureIgnoreCase);

    /// <summary>
    /// The custom title an owner or administrator was given in the chat, if any.
    /// </summary>
    protected static string? CustomTitle(ChatMember member) => member switch
    {
        ChatMemberOwner owner => owner.CustomTitle,
        ChatMemberAdministrator admin => admin.CustomTitle,
        _ => null,
    };

    protected static string GetUserName(User user) => $"{user.FirstName} {user.LastName}".Trim();

    private static string GetChatName(ChatFullInfo chat)
    {
        return !string.IsNullOrWhiteSpace(chat.Title)
            ? chat.Title
            : $"{chat.FirstName} {chat.LastName}".Trim();
    }

    /// <summary>
    /// The first letter of the chat name, shown in the avatar while the chat has no loaded photo.
    /// </summary>
    protected string Initial
    {
        get
        {
            var name = KnownName;
            return string.IsNullOrWhiteSpace(name)
                ? "?"
                : new StringInfo(name.Trim()).SubstringByTextElements(0, 1).ToUpper(CultureInfo.CurrentCulture);
        }
    }

    private void Refresh()
    {
        if (!_isDisposed)
        {
            StateHasChanged();
        }
    }

    private void Close() => MudDialog.Cancel();

    private void Choose(ChatInfoAction action) =>
        MudDialog.Close(DialogResult.Ok(new ChatInfoResult(action, KnownName)));

    /// <summary>
    /// Cancels the requests still in flight, so a closed dialog stops loading.
    /// </summary>
    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _isDisposed = true;
        _disposal.Cancel();
        _disposal.Dispose();
    }

    /// <summary>
    /// A labelled yes or no fact about the chat, such as one right or permission.
    /// </summary>
    protected sealed record Flag(string Label, bool On);

    /// <summary>
    /// The load state of one independently loaded part of the dialog.
    /// </summary>
    protected sealed class Part<T>
    {
        /// <summary>
        /// Whether the part is still to be loaded or being loaded.
        /// </summary>
        public bool Loading { get; set; } = true;

        /// <summary>
        /// Whether <see cref="Value"/> holds a loaded result.
        /// </summary>
        public bool Loaded { get; set; }

        public T? Value { get; set; }

        /// <summary>
        /// The localized message for a failed load, or <see langword="null"/> when it did not fail.
        /// </summary>
        public string? Error { get; set; }
    }
}
