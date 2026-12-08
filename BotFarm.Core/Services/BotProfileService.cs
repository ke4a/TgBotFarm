using System.Collections.Concurrent;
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
/// Every request goes through the bot's own client, resolved by name from <see cref="IBotRegistry"/>. The requests
/// of one load are started together; the texts of one save are sent one after another. Nothing is kept between
/// calls, so each load asks Telegram again. A bot's languages are the language files
/// <see cref="ILocalizationService"/> has for it. The photo is read and changed apart from the texts, and a
/// change to it has no deadline of its own. The last photo read for each bot is kept in memory with Telegram's
/// identifier of its file, so a read downloads the file only when Telegram reports another one, and the photo can
/// be shown before Telegram answers. The behaviour settings are read with the texts, from the answer that
/// also gives the bot's ID and username, and changed apart from them with one request and no deadline of its own.
/// </remarks>
internal sealed class BotProfileService : IBotProfileService
{
    /// <summary>
    /// How long the requests that change the texts of one save may take together.
    /// </summary>
    private static readonly TimeSpan WriteDeadline = TimeSpan.FromSeconds(30);

    private readonly IBotRegistry _botRegistry;
    private readonly IBotSettingsService _botSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BotProfileService> _logger;

    /// <summary>
    /// The photo last read for each bot, by bot name.
    /// </summary>
    private readonly ConcurrentDictionary<string, KnownPhoto> _knownPhotos = new(StringComparer.Ordinal);

    public BotProfileService(
        IBotRegistry botRegistry,
        IBotSettingsService botSettingsService,
        ILocalizationService localizationService,
        TimeProvider timeProvider,
        ILogger<BotProfileService> logger)
    {
        _botRegistry = botRegistry;
        _botSettingsService = botSettingsService;
        _localizationService = localizationService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    /// <remarks>
    /// A bot without language files has only the default entry.
    /// </remarks>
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
    /// <remarks>
    /// For a language entry the default texts are read together with the language's texts, and each text is
    /// built with <see cref="BotProfileRules.ToText"/>, so a text the language does not have of its own carries
    /// the default text and is marked as a fallback. The behaviour settings come from the same answer as the bot's
    /// ID and username; a setting that answer does not carry counts as off.
    /// </remarks>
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
    /// <para>
    /// The deadline is a timer on the service's <see cref="TimeProvider"/>, started before the first text is sent.
    /// It also ends the client's own waiting when Telegram asks it to slow down for a short time. A request that
    /// fails for another reason before the deadline is reported with that reason, and the texts after it are
    /// still sent.
    /// </para>
    /// <para>
    /// For a language entry the default entry's value of each text in the change is read first, with
    /// <paramref name="cancellationToken"/> only, and each text is sent as
    /// <see cref="BotProfileRules.ToStoredValue"/> gives it. When one of those values cannot be read, no text is
    /// sent and every text in the change is reported with that failure.
    /// </para>
    /// <para>
    /// The profile is read again with <paramref name="cancellationToken"/> only. When the caller cancels during
    /// the save, the cancellation is passed on after the texts Telegram already accepted are logged.
    /// </para>
    /// <para>
    /// Accepted texts are logged together as information. Each refused or unsent text is logged as a warning with
    /// its failure and exception, and a rejected change as a warning with its problems. The entries name the bot,
    /// the fields, the language code and the administrator, never a text.
    /// </para>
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
        var problems = BotProfileRules.Validate(change, GetLanguages(botName));
        if (problems.Count > 0)
        {
            _logger.LogWarning(
                "Rejected a change to the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields}, "
                + "language code '{LanguageCode}', problems {Problems}",
                botName,
                change.ChangedBy,
                string.Join(", ", writes.Select(write => write.Field)),
                change.LanguageCode,
                string.Join(", ", problems.Select(problem => problem.Field is { } field
                    ? $"{field}: {problem.Kind}"
                    : problem.Kind.ToString())));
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
            }
        }

        var profile = await LoadAsync(botName, change.LanguageCode, cancellationToken).ConfigureAwait(false);
        return new BotProfileSaveResult.Completed(outcomes, profile);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Asks Telegram for the newest photo of the bot's own account and takes the size
    /// <see cref="BotProfileRules.PickPhotoSize"/> chooses. Its file is downloaded unless it is the file of the
    /// photo kept for the bot, which is then returned as it is. The photo read is kept for
    /// <see cref="GetKnownPhoto"/>, and a bot found without a photo has none kept. A failed request is logged as
    /// a warning with its exception. A caller's cancellation is passed on and not logged.
    /// </remarks>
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
    /// The photo is the one kept in memory by the last <see cref="LoadPhotoAsync"/> for the bot. It is not given
    /// when it was read for another Telegram account than the one the bot's token belongs to now.
    /// </remarks>
    public BotProfilePhoto? GetKnownPhoto(string botName)
    {
        return GetClient(botName) is { } client ? GetKnown(botName, client)?.Photo : null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The size is checked before the signature. The file is sent under the name <c>photo.jpg</c> or
    /// <c>photo.png</c>, whichever its signature says. An accepted change is logged as information, a refused or
    /// unsent one as a warning with its failure and exception, and a rejected file as a warning with its problem.
    /// The entries name the bot, the field and the administrator, never the file's bytes. A caller's cancellation
    /// is passed on and not logged.
    /// </remarks>
    public async Task<BotProfilePhotoResult> SetPhotoAsync(
        string botName,
        byte[] photo,
        string changedBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(photo);

        if (GetClient(botName) is not { } client)
        {
            return new BotProfilePhotoResult.NotConfigured();
        }

        BotProfilePhotoProblem? problem = photo.Length > BotProfileRules.MaxPhotoBytes
            ? BotProfilePhotoProblem.TooLarge
            : !BotProfileRules.IsSupportedPhoto(photo)
                ? BotProfilePhotoProblem.UnsupportedFormat
                : null;
        if (problem is { } broken)
        {
            _logger.LogWarning(
                "Rejected a change to the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields}, "
                + "problems {Problems}",
                botName,
                changedBy,
                BotProfileField.Photo,
                broken);
            return new BotProfilePhotoResult.Rejected(broken);
        }

        var fileName = photo[0] == 0xFF ? "photo.jpg" : "photo.png";
        return await ChangePhotoAsync(
                botName,
                changedBy,
                "set",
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
    /// <remarks>
    /// An accepted removal is logged as information and a refused or unsent one as a warning with its failure and
    /// exception, each with the bot, the field and the administrator. A caller's cancellation is passed on and not
    /// logged.
    /// </remarks>
    public async Task<BotProfilePhotoResult> RemovePhotoAsync(
        string botName,
        string changedBy,
        CancellationToken cancellationToken = default)
    {
        if (GetClient(botName) is not { } client)
        {
            return new BotProfilePhotoResult.NotConfigured();
        }

        return await ChangePhotoAsync(
                botName,
                changedBy,
                "removed",
                token => client.RemoveMyProfilePhoto(token),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The settings in the change go to Telegram in one request that carries only them, so Telegram leaves the
    /// other settings as they are. An accepted change is logged as information and a refused or unsent one as a
    /// warning with its failure and exception, each with the bot, the administrator and the settings in the change
    /// with their new values. A change with no setting set is not logged. A caller's cancellation is passed on and
    /// not logged.
    /// </remarks>
    public async Task<BotProfileSettingsResult> SaveSettingsAsync(
        string botName,
        BotProfileSettingsChange change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        if (GetClient(botName) is not { } client)
        {
            return new BotProfileSettingsResult.NotConfigured();
        }

        var saved = new BotProfileSettingsResult.Completed(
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
            return new BotProfileSettingsResult.Completed(
                new BotProfileFieldOutcome(BotProfileField.Settings, false, failure));
        }

        _logger.LogInformation(
            "Saved the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields} ({Settings})",
            botName,
            change.ChangedBy,
            BotProfileField.Settings,
            settings);
        return saved;
    }

    /// <summary>
    /// The settings set in <paramref name="change"/> with their new values, for the log; empty when none is set.
    /// </summary>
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

    /// <summary>
    /// The photo kept for the bot, when it was read for the Telegram account <paramref name="client"/> signs in
    /// as.
    /// </summary>
    private KnownPhoto? GetKnown(string botName, TelegramBotClient client)
    {
        return _knownPhotos.TryGetValue(botName, out var known) && known.TelegramBotId == client.BotId
            ? known
            : null;
    }

    /// <summary>
    /// Sends one change of the photo and logs whether Telegram accepted it. A change Telegram accepted leaves no
    /// photo kept for the bot, so the next read downloads the new one.
    /// </summary>
    /// <param name="botName">The bot whose photo is changed.</param>
    /// <param name="changedBy">The administrator making the change.</param>
    /// <param name="change">What the change does to the photo, for the log: <c>set</c> or <c>removed</c>.</param>
    /// <param name="send">Sends the change to Telegram.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    private async Task<BotProfilePhotoResult> ChangePhotoAsync(
        string botName,
        string changedBy,
        string change,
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
            return new BotProfilePhotoResult.Completed(
                new BotProfileFieldOutcome(BotProfileField.Photo, false, failure));
        }

        _knownPhotos.TryRemove(botName, out _);
        _logger.LogInformation(
            "Saved the Telegram profile of bot '{BotName}' by '{ChangedBy}': fields {Fields} ({Change})",
            botName,
            changedBy,
            BotProfileField.Photo,
            change);
        return new BotProfilePhotoResult.Completed(new BotProfileFieldOutcome(BotProfileField.Photo, true, null));
    }

    /// <summary>
    /// The bot's Telegram client, or <see langword="null"/> when the bot has no usable token.
    /// </summary>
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

    /// <summary>
    /// One write per text set in <paramref name="change"/>, in the order they are sent, each with the text
    /// without leading and trailing white space as its value.
    /// </summary>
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

    /// <summary>
    /// Sends one text unless the deadline has passed, and logs it when Telegram did not accept it.
    /// </summary>
    /// <param name="botName">The bot whose profile is changed.</param>
    /// <param name="change">The change the text belongs to.</param>
    /// <param name="write">The text to send.</param>
    /// <param name="deadline">Cancelled when the deadline passes or the caller cancels.</param>
    /// <param name="cancellationToken">The caller's own token.</param>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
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

    /// <summary>
    /// Logs that one text of <paramref name="change"/> was refused or not sent.
    /// </summary>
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

    /// <summary>
    /// One text of an entry: the default entry's text as it is, or a language's text with its fallback.
    /// </summary>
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

    /// <summary>
    /// A photo read from Telegram.
    /// </summary>
    /// <param name="TelegramBotId">The Telegram account the photo was read for.</param>
    /// <param name="FileUniqueId">Telegram's identifier of the photo's file, which stays the same for one file.</param>
    /// <param name="Photo">The photo.</param>
    private sealed record KnownPhoto(long TelegramBotId, string FileUniqueId, BotProfilePhoto Photo);

    /// <summary>
    /// The change of one text of a profile entry.
    /// </summary>
    /// <param name="Field">The text that is changed.</param>
    /// <param name="Value">The value to send.</param>
    /// <param name="Send">Sends a value for the text to Telegram.</param>
    /// <param name="ReadDefault">Reads the default entry's value of the text from Telegram.</param>
    private sealed record TextWrite(
        BotProfileField Field,
        string Value,
        Func<string, CancellationToken, Task> Send,
        Func<CancellationToken, Task<string>> ReadDefault);
}
