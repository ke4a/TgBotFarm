using BotFarm.Core.Models;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;

namespace BotFarm.Core.Services;

/// <summary>
/// Maps the core models stored in MongoDB to their documents, so the models carry no storage attributes.
/// </summary>
/// <remarks>
/// <see cref="BotSettings.TelegramBotId"/> must be left out of the document when absent, so the sparse unique index
/// skips it.
/// </remarks>
public static class MongoClassMaps
{
    private static readonly Lock RegistrationLock = new();
    private static bool _registered;

    /// <summary>
    /// Registers the maps. Safe to call any number of times; must run before any mapped model is serialized.
    /// </summary>
    /// <exception cref="InvalidOperationException">A model was already mapped, for example by serializing it first.</exception>
    public static void Register()
    {
        lock (RegistrationLock)
        {
            if (_registered)
            {
                return;
            }

            Map<BotSettings>(map =>
            {
                map.AutoMap();
                map.SetIgnoreExtraElements(true);
                map.MapIdMember(settings => settings.BotName);
                map.GetMemberMap(settings => settings.TelegramBotId).SetIgnoreIfNull(true);
            });

            Map<BotControlState>(map =>
            {
                map.AutoMap();
                map.SetIgnoreExtraElements(true);
                map.MapIdMember(state => state.BotName);
            });

            Map<PaymentSettings>(map =>
            {
                map.AutoMap();
                map.SetIgnoreExtraElements(true);
                map.MapIdMember(settings => settings.BotName);
            });

            Map<ChatSettings>(map =>
            {
                map.AutoMap();
                map.MapIdMember(settings => settings.ChatId);
            });

            Map<RemoteCopyStatus>(map =>
            {
                map.AutoMap();
                map.SetIgnoreExtraElements(true);
                map.GetMemberMap(status => status.LastSuccessAt).SetIgnoreIfNull(true);
            });

            Map<BackupCopyFailure>(map =>
            {
                map.AutoMap();
                map.SetIgnoreExtraElements(true);
                map.GetMemberMap(failure => failure.Reason)
                    .SetSerializer(new EnumSerializer<BackupOperationFailure>(BsonType.String));
            });

            Map<AdminHistoryEntry>(map =>
            {
                map.AutoMap();
                map.SetIgnoreExtraElements(true);
                map.GetMemberMap(entry => entry.Administrator).SetIgnoreIfNull(true);
                map.GetMemberMap(entry => entry.TelegramUserId).SetIgnoreIfNull(true);
                map.GetMemberMap(entry => entry.BotName).SetIgnoreIfNull(true);
                map.GetMemberMap(entry => entry.Target).SetIgnoreIfNull(true);
                map.GetMemberMap(entry => entry.TargetName).SetIgnoreIfNull(true);
                map.GetMemberMap(entry => entry.Result)
                    .SetSerializer(new EnumSerializer<AdminHistoryResult>(BsonType.String));
                map.GetMemberMap(entry => entry.Reason).SetIgnoreIfNull(true);
                map.GetMemberMap(entry => entry.Details)
                    .SetShouldSerializeMethod(entry => ((AdminHistoryEntry)entry).Details.Count > 0);
            });

            Map<AdminHistoryDetail>(map =>
            {
                map.AutoMap();
                map.SetIgnoreExtraElements(true);
                map.MapCreator(detail => new AdminHistoryDetail(detail.Code, detail.Value));
            });

            Map<AppSettingsDocument>(map =>
            {
                map.MapIdMember(document => document.Group).SetSerializer(new AppSettingsGroupSerializer());
                map.AutoMap();
                UseCamelCaseNames(map);
            });

            MapAppSettings<BackupSettingsDocument>();
            MapAppSettings<SftpSettingsDocument>();
            MapAppSettings<AppGroupSettingsDocument>();
            MapAppSettings<LoggingSettingsDocument>();

            _registered = true;
        }
    }

    private static void MapAppSettings<T>() where T : AppSettingsDocument =>
        Map<T>(map =>
        {
            map.AutoMap();
            map.SetIgnoreExtraElements(true);
            UseCamelCaseNames(map);
            foreach (var member in map.DeclaredMemberMaps)
            {
                member.SetIgnoreIfNull(true);
            }
        });

    private static void UseCamelCaseNames<T>(BsonClassMap<T> map)
    {
        foreach (var member in map.DeclaredMemberMaps.Where(member => member != map.IdMemberMap))
        {
            member.SetElementName(char.ToLowerInvariant(member.MemberName[0]) + member.MemberName[1..]);
        }
    }

    private static void Map<T>(Action<BsonClassMap<T>> configure)
    {
        if (!BsonClassMap.TryRegisterClassMap(configure))
        {
            throw new InvalidOperationException(
                $"{typeof(T).Name} was mapped before {nameof(MongoClassMaps)}.{nameof(Register)} ran.");
        }
    }
}
