using System.Collections.Concurrent;
using System.Globalization;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Exceptions;
using BotFarm.Core.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;

namespace BotFarm.Core.Services;

/// <inheritdoc cref="IBotProfileService"/>
/// <remarks>
/// The last photo read for each bot is kept in memory, so it can be shown before Telegram answers and is downloaded
/// again only when its file changed. Log entries never contain a profile text or the photo's bytes.
/// </remarks>
internal sealed class BotProfileService : IBotProfileService
{
    // For all the requests of one save that change a text, together.
    private static readonly TimeSpan WriteDeadline = TimeSpan.FromSeconds(30);

    private readonly IBotRegistry _botRegistry;
    private readonly IBotSettingsService _botSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly TimeProvider _timeProvider;
    private readonly IAdminHistory _history;
    private readonly ILogger<BotProfileService> _logger;

    private readonly ConcurrentDictionary<string, KnownPhoto> _knownPhotos = new(StringComparer.Ordinal);

    public BotProfileService(
        IBotRegistry botRegistry,
        IBotSettingsService botSettingsService,
        ILocalizationService localizationService,
        TimeProvider timeProvider,
        IAdminHistory history,
        ILogger<BotProfileService> logger)
    {
        _botRegistry = botRegistry;
        _botSettingsService = botSettingsService;
        _localizationService = localizationService;
        _timeProvider = timeProvider;
        _history = history;
        _logger = logger;
    }

    /// <inheritdoc />
    public IReadOnlyList<BotProfileLanguage> GetLanguages(string botName)
    {
        IEnumerable<string> locales;
        try
        {
            locales = _localizationService.GetAvailableLanguages(botName);
        }
        catch (InvalidOperationException)
        {
            // The bot has no translation folder.
            locales = [];
        }

        return BotProfileRules.GetLanguages(locales);
    }

    /// <inheritdoc />
    public async Task<BotProfileLoadResult> LoadAsync(
        string botName,
        string languageCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(languageCode);
        var language = GetLanguages(botName)
            .FirstOrDefault(entry => string.Equals(entry.Code, languageCode, StringComparison.Ordinal))
            ?? throw new ArgumentException(
                $"Bot '{botName}' has no profile entry for language code '{languageCode}'.", nameof(languageCode));

        if (GetClient(botName) is not { } client)
        {
            return new BotProfileLoadResult.NotConfigured();
        }

        try
        {
            var isLanguage = language.Code.Length > 0;
            var me = client.GetMe(cancellationToken);
            var name = client.GetMyName(string.Empty, cancellationToken);
            var shortDescription = client.GetMyShortDescription(string.Empty, cancellationToken);
            var description = client.GetMyDescription(string.Empty, cancellationToken);
            var ownName = isLanguage ? client.GetMyName(language.Code, cancellationToken) : name;
            var ownShortDescription = isLanguage
                ? client.GetMyShortDescription(language.Code, cancellationToken)
                : shortDescription;
            var ownDescription = isLanguage ? client.GetMyDescription(language.Code, cancellationToken) : description;
            await Task.WhenAll(me, name, shortDescription, description, ownName, ownShortDescription, ownDescription)
                .ConfigureAwait(false);

            var user = await me.ConfigureAwait(false);
            return new BotProfileLoadResult.Loaded(new BotProfileView(
                botName,
                user.Id,
                user.Username ?? string.Empty,
                language,
                ToText(isLanguage, (await ownName.ConfigureAwait(false)).Name, (await name.ConfigureAwait(false)).Name),
                ToText(
                    isLanguage,
                    (await ownShortDescription.ConfigureAwait(false)).ShortDescription,
                    (await shortDescription.ConfigureAwait(false)).ShortDescription),
                ToText(
                    isLanguage,
                    (await ownDescription.ConfigureAwait(false)).Description,
                    (await description.ConfigureAwait(false)).Description),
                new BotProfileSettings(user.CanJoinGroups, user.CanReadAllGroupMessages, user.SupportsInlineQueries)));
        }
        catch (Exception ex) when (ex is RequestException or HttpRequestException or OperationCanceledException)
        {
            // A request the caller cancelled is not a failed load.
            cancellationToken.ThrowIfCancellationRequested();

            var failure = ToFailure(ex);
            _logger.LogError(
                ex,
                "Failed to load the Telegram profile of bot '{BotName}' (Telegram error code: {ErrorCode})",
                botName,
                failure.ErrorCode);
            return new BotProfileLoadResult.Unavailable(_botSettingsService.GetView(botName).TelegramBotId, failure);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// One deadline covers all the requests that change a text; a text not answered in time is reported as
    /// <see cref="BotProfileFailureKind.TimedOut"/>. For a language, the default texts are read first, and when they
    /// cannot be read nothing is sent.
    /// </remarks>
    public async Task<BotProfileSaveResult> SaveTextsAsync(
        string botName,
        BotProfileTextChange change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        if (GetClient(botName) is not { } client)
        {
            return new BotProfileSaveResult.NotConfigured();
        }

        var writes = GetWrites(client, change);
        var problems = BotProfileRules.Validate(change);
        if (problems.Count > 0)
        {
            _logger.LogWarning(
                "Rejected a change to the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields}, "
                + "language code '{LanguageCode}', problems {Problems}",
                botName,
                change.ChangedBy,
                string.Join(", ", writes.Select(write => write.Field)),
                change.LanguageCode,
                string.Join(", ", problems.Select(problem => $"{problem.Field}: {problem.Kind}")));
            return new BotProfileSaveResult.Rejected(problems);
        }

        var outcomes = new List<BotProfileFieldOutcome>(writes.Count);
        if (change.LanguageCode.Length > 0 && writes.Count > 0)
        {
            try
            {
                var defaultTexts = await Task.WhenAll(writes.Select(write => write.ReadDefault(cancellationToken)))
                    .ConfigureAwait(false);
                writes = writes
                    .Select((write, index) => write with
                    {
                        Value = BotProfileRules.ToStoredValue(write.Value, defaultTexts[index])
                    })
                    .ToList();
            }
            catch (Exception ex) when (ex is RequestException or HttpRequestException or OperationCanceledException)
            {
                // A read the caller cancelled is not a failed change.
                cancellationToken.ThrowIfCancellationRequested();

                var failure = ToFailure(ex);
                foreach (var write in writes)
                {
                    LogNotSaved(botName, change, write.Field, failure, ex);
                    outcomes.Add(new BotProfileFieldOutcome(write.Field, false, failure));
                }

                writes = [];
            }
        }

        using (var timeout = new CancellationTokenSource(WriteDeadline, _timeProvider))
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token))
        {
            try
            {
                foreach (var write in writes)
                {
                    outcomes.Add(await SendAsync(botName, change, write, deadline.Token, cancellationToken)
                        .ConfigureAwait(false));
                }
            }
            finally
            {
                var saved = outcomes.Where(outcome => outcome.Saved).Select(outcome => outcome.Field).ToList();
                if (saved.Count > 0)
                {
                    _logger.LogInformation(
                        "Saved the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields}, "
                        + "language code '{LanguageCode}'",
                        botName,
                        change.ChangedBy,
                        string.Join(", ", saved),
                        change.LanguageCode);
                }

                if (outcomes.Count > 0)
                {
                    await RecordChangeAsync(
                            AdminActions.ProfileTexts,
                            botName,
                            change.ChangedBy,
                            change.LanguageCode.Length > 0 ? change.LanguageCode : null,
                            outcomes,
                            outcomes.Select(outcome => ToDetail(outcome.Saved, outcome.Field.ToString())))
                        .ConfigureAwait(false);
                }
            }
        }

        var profile = await LoadAsync(botName, change.LanguageCode, cancellationToken).ConfigureAwait(false);
        return new BotProfileSaveResult.Completed(outcomes, profile);
    }

    /// <inheritdoc />
    public async Task<BotProfilePhoto?> LoadPhotoAsync(string botName, CancellationToken cancellationToken = default)
    {
        if (GetClient(botName) is not { } client)
        {
            return null;
        }

        try
        {
            var photos = await client.GetUserProfilePhotos(client.BotId, limit: 1, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (photos.Photos.FirstOrDefault() is not { } sizes || BotProfileRules.PickPhotoSize(sizes) is not { } size)
            {
                _knownPhotos.TryRemove(botName, out _);
                return null;
            }

            if (GetKnown(botName, client) is { } known
                && string.Equals(known.FileUniqueId, size.FileUniqueId, StringComparison.Ordinal))
            {
                return known.Photo;
            }

            using var stream = new MemoryStream();
            await client.GetInfoAndDownloadFile(size.FileId, stream, cancellationToken).ConfigureAwait(false);
            var photo = new BotProfilePhoto(stream.ToArray());
            _knownPhotos[botName] = new KnownPhoto(client.BotId, size.FileUniqueId, photo);
            return photo;
        }
        catch (Exception ex) when (ex is RequestException or HttpRequestException or OperationCanceledException)
        {
            // A request the caller cancelled is not a failed load.
            cancellationToken.ThrowIfCancellationRequested();

            _logger.LogWarning(
                ex,
                "Could not load the Telegram profile photo of bot '{BotName}' (Telegram error code: {ErrorCode})",
                botName,
                ToFailure(ex).ErrorCode);
            return GetKnown(botName, client)?.Photo;
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// A photo read for another Telegram account than the one the bot's token belongs to now is not given.
    /// </remarks>
    public BotProfilePhoto? GetKnownPhoto(string botName)
    {
        return GetClient(botName) is { } client ? GetKnown(botName, client)?.Photo : null;
    }

    /// <inheritdoc />
    public async Task<BotProfileChangeResult> SetPhotoAsync(
        string botName,
        byte[] photo,
        string changedBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(photo);

        if (GetClient(botName) is not { } client)
        {
            return new BotProfileChangeResult.NotConfigured();
        }

        var problem = photo.Length > BotProfileRules.MaxPhotoBytes
            ? "TooLarge"
            : !BotProfileRules.IsSupportedPhoto(photo)
                ? "UnsupportedFormat"
                : null;
        if (problem is not null)
        {
            _logger.LogWarning(
                "Rejected a change to the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields}, "
                + "problems {Problems}",
                botName,
                changedBy,
                BotProfileField.Photo,
                problem);
            return new BotProfileChangeResult.Rejected();
        }

        var fileName = photo[0] == 0xFF ? "photo.jpg" : "photo.png";
        return await ChangePhotoAsync(
                botName,
                changedBy,
                "set",
                AdminActions.ProfilePhotoSet,
                async token =>
                {
                    using var stream = new MemoryStream(photo, writable: false);
                    await client.SetMyProfilePhoto(
                            new InputProfilePhotoStatic { Photo = InputFile.FromStream(stream, fileName) },
                            token)
                        .ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<BotProfileChangeResult> RemovePhotoAsync(
        string botName,
        string changedBy,
        CancellationToken cancellationToken = default)
    {
        if (GetClient(botName) is not { } client)
        {
            return new BotProfileChangeResult.NotConfigured();
        }

        return await ChangePhotoAsync(
                botName,
                changedBy,
                "removed",
                AdminActions.ProfilePhotoRemove,
                token => client.RemoveMyProfilePhoto(token),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Only the settings in the change are sent, so Telegram leaves the others as they are.
    /// </remarks>
    public async Task<BotProfileChangeResult> SaveSettingsAsync(
        string botName,
        BotProfileSettingsChange change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        if (GetClient(botName) is not { } client)
        {
            return new BotProfileChangeResult.NotConfigured();
        }

        var saved = new BotProfileChangeResult.Completed(
            new BotProfileFieldOutcome(BotProfileField.Settings, true, null));
        var settings = Describe(change);
        if (settings.Length == 0)
        {
            return saved;
        }

        try
        {
            await client.SetMySettings(
                    supportsInlineQueries: change.SupportsInlineQueries,
                    canJoinGroups: change.CanJoinGroups,
                    canReadAllGroupMessages: change.CanReadAllGroupMessages,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is RequestException or HttpRequestException or OperationCanceledException)
        {
            // A request the caller cancelled is not a failed change.
            cancellationToken.ThrowIfCancellationRequested();

            var failure = ToFailure(ex);
            _logger.LogWarning(
                ex,
                "Did not save the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields} ({Settings}), "
                + "failure {FailureKind} (Telegram error code: {ErrorCode})",
                botName,
                change.ChangedBy,
                BotProfileField.Settings,
                settings,
                failure.Kind,
                failure.ErrorCode);
            var notSaved = new BotProfileFieldOutcome(BotProfileField.Settings, false, failure);
            await RecordSettingsAsync(botName, change, notSaved).ConfigureAwait(false);
            return new BotProfileChangeResult.Completed(notSaved);
        }

        _logger.LogInformation(
            "Saved the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields} ({Settings})",
            botName,
            change.ChangedBy,
            BotProfileField.Settings,
            settings);
        await RecordSettingsAsync(botName, change, saved.Outcome).ConfigureAwait(false);
        return saved;
    }

    private static string Describe(BotProfileSettingsChange change)
    {
        var settings = new List<string>(3);
        if (change.CanJoinGroups is { } canJoinGroups)
        {
            settings.Add($"{nameof(change.CanJoinGroups)}={canJoinGroups}");
        }

        if (change.CanReadAllGroupMessages is { } canReadAllGroupMessages)
        {
            settings.Add($"{nameof(change.CanReadAllGroupMessages)}={canReadAllGroupMessages}");
        }

        if (change.SupportsInlineQueries is { } supportsInlineQueries)
        {
            settings.Add($"{nameof(change.SupportsInlineQueries)}={supportsInlineQueries}");
        }

        return string.Join(", ", settings);
    }

    // The names only: Describe carries the values, which the history does not keep.
    private static IEnumerable<string> SettingNames(BotProfileSettingsChange change)
    {
        if (change.CanJoinGroups is not null)
        {
            yield return nameof(change.CanJoinGroups);
        }

        if (change.CanReadAllGroupMessages is not null)
        {
            yield return nameof(change.CanReadAllGroupMessages);
        }

        if (change.SupportsInlineQueries is not null)
        {
            yield return nameof(change.SupportsInlineQueries);
        }
    }

    private Task RecordSettingsAsync(
        string botName,
        BotProfileSettingsChange change,
        BotProfileFieldOutcome outcome) =>
        RecordChangeAsync(
            AdminActions.ProfileSettings,
            botName,
            change.ChangedBy,
            null,
            [outcome],
            SettingNames(change).Select(name => ToDetail(outcome.Saved, name)));

    private static AdminHistoryDetail ToDetail(bool saved, string name) =>
        new(saved ? AdminActions.Details.Changed : AdminActions.Details.NotChanged, name);

    // The first failure gives the reason and the Telegram error of the entry.
    private Task RecordChangeAsync(
        string action,
        string botName,
        string changedBy,
        string? target,
        IReadOnlyList<BotProfileFieldOutcome> outcomes,
        IEnumerable<AdminHistoryDetail> details)
    {
        var failure = outcomes.FirstOrDefault(outcome => !outcome.Saved)?.Failure;
        if (failure?.ErrorCode is { } errorCode)
        {
            details = details.Append(new AdminHistoryDetail(
                AdminActions.Details.TelegramError,
                errorCode.ToString(CultureInfo.InvariantCulture)));
        }

        return _history.RecordAsync(new AdminHistoryEntry
        {
            Administrator = changedBy,
            BotName = botName,
            Action = action,
            Target = target,
            Result = failure is null ? AdminHistoryResult.Done
                : outcomes.Any(outcome => outcome.Saved) ? AdminHistoryResult.Partial
                : AdminHistoryResult.Failed,
            Reason = failure?.Kind.ToString(),
            Details = [.. details]
        });
    }

    private KnownPhoto? GetKnown(string botName, TelegramBotClient client)
    {
        return _knownPhotos.TryGetValue(botName, out var known) && known.TelegramBotId == client.BotId
            ? known
            : null;
    }

    // A change Telegram accepted leaves no photo kept for the bot, so the next read downloads the new one.
    private async Task<BotProfileChangeResult> ChangePhotoAsync(
        string botName,
        string changedBy,
        string change,
        string action,
        Func<CancellationToken, Task> send,
        CancellationToken cancellationToken)
    {
        try
        {
            await send(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is RequestException or HttpRequestException or OperationCanceledException)
        {
            // A request the caller cancelled is not a failed change.
            cancellationToken.ThrowIfCancellationRequested();

            var failure = ToFailure(ex);
            _logger.LogWarning(
                ex,
                "Did not save the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields} ({Change}), "
                + "failure {FailureKind} (Telegram error code: {ErrorCode})",
                botName,
                changedBy,
                BotProfileField.Photo,
                change,
                failure.Kind,
                failure.ErrorCode);
            var notSaved = new BotProfileFieldOutcome(BotProfileField.Photo, false, failure);
            await RecordChangeAsync(action, botName, changedBy, null, [notSaved], []).ConfigureAwait(false);
            return new BotProfileChangeResult.Completed(notSaved);
        }

        _knownPhotos.TryRemove(botName, out _);
        _logger.LogInformation(
            "Saved the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields} ({Change})",
            botName,
            changedBy,
            BotProfileField.Photo,
            change);
        var saved = new BotProfileFieldOutcome(BotProfileField.Photo, true, null);
        await RecordChangeAsync(action, botName, changedBy, null, [saved], []).ConfigureAwait(false);
        return new BotProfileChangeResult.Completed(saved);
    }

    private TelegramBotClient? GetClient(string botName)
    {
        try
        {
            return _botRegistry.GetService<IBotService>(botName).Client;
        }
        catch (BotNotConfiguredException)
        {
            return null;
        }
    }

    private static List<TextWrite> GetWrites(TelegramBotClient client, BotProfileTextChange change)
    {
        var languageCode = change.LanguageCode;
        var writes = new List<TextWrite>(3);
        if (change.Name is { } name)
        {
            writes.Add(new TextWrite(
                BotProfileField.Name,
                BotProfileRules.Normalize(name),
                (value, token) => client.SetMyName(value, languageCode, token),
                async token => (await client.GetMyName(string.Empty, token).ConfigureAwait(false)).Name));
        }

        if (change.ShortDescription is { } shortDescription)
        {
            writes.Add(new TextWrite(
                BotProfileField.ShortDescription,
                BotProfileRules.Normalize(shortDescription),
                (value, token) => client.SetMyShortDescription(value, languageCode, token),
                async token => (await client.GetMyShortDescription(string.Empty, token).ConfigureAwait(false))
                    .ShortDescription));
        }

        if (change.Description is { } description)
        {
            writes.Add(new TextWrite(
                BotProfileField.Description,
                BotProfileRules.Normalize(description),
                (value, token) => client.SetMyDescription(value, languageCode, token),
                async token => (await client.GetMyDescription(string.Empty, token).ConfigureAwait(false)).Description));
        }

        return writes;
    }

    private async Task<BotProfileFieldOutcome> SendAsync(
        string botName,
        BotProfileTextChange change,
        TextWrite write,
        CancellationToken deadline,
        CancellationToken cancellationToken)
    {
        Exception? exception = null;
        if (!deadline.IsCancellationRequested)
        {
            try
            {
                await write.Send(write.Value, deadline).ConfigureAwait(false);
                return new BotProfileFieldOutcome(write.Field, true, null);
            }
            catch (Exception ex) when (ex is RequestException or HttpRequestException or OperationCanceledException)
            {
                exception = ex;
            }
        }

        var stopped = exception is null or OperationCanceledException;
        if (stopped)
        {
            // A text the caller's cancellation stopped is not a failed change.
            cancellationToken.ThrowIfCancellationRequested();
        }

        var failure = stopped && deadline.IsCancellationRequested
            ? new BotProfileFailure(BotProfileFailureKind.TimedOut, null, null)
            : ToFailure(exception!);
        LogNotSaved(botName, change, write.Field, failure, exception);
        return new BotProfileFieldOutcome(write.Field, false, failure);
    }

    private void LogNotSaved(
        string botName,
        BotProfileTextChange change,
        BotProfileField field,
        BotProfileFailure failure,
        Exception? exception)
    {
        _logger.LogWarning(
            exception,
            "Did not save the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields}, "
            + "language code '{LanguageCode}', failure {FailureKind} (Telegram error code: {ErrorCode})",
            botName,
            change.ChangedBy,
            field,
            change.LanguageCode,
            failure.Kind,
            failure.ErrorCode);
    }

    private static BotProfileText ToText(bool isLanguage, string? own, string? defaultText)
    {
        return isLanguage
            ? BotProfileRules.ToText(own, defaultText)
            : new BotProfileText(defaultText ?? string.Empty, false);
    }

    private static BotProfileFailure ToFailure(Exception exception)
    {
        return exception switch
        {
            ApiRequestException { ErrorCode: StatusCodes.Status429TooManyRequests } rateLimit => new BotProfileFailure(
                BotProfileFailureKind.RateLimited,
                rateLimit.ErrorCode,
                rateLimit.Parameters?.RetryAfter is { } seconds ? TimeSpan.FromSeconds(seconds) : null),
            ApiRequestException refusal => new BotProfileFailure(
                BotProfileFailureKind.RefusedByTelegram, refusal.ErrorCode, null),
            _ => new BotProfileFailure(BotProfileFailureKind.Unreachable, null, null)
        };
    }

    // FileUniqueId stays the same for one file, so it tells whether the photo changed.
    private sealed record KnownPhoto(long TelegramBotId, string FileUniqueId, BotProfilePhoto Photo);

    private sealed record TextWrite(
        BotProfileField Field,
        string Value,
        Func<string, CancellationToken, Task> Send,
        Func<CancellationToken, Task<string>> ReadDefault);
}
