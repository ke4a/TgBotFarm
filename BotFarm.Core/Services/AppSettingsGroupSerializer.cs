using BotFarm.Core.Models;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;

namespace BotFarm.Core.Services;

/// <summary>
/// Stores an <see cref="AppSettingsGroup"/> as its lowercase name, such as <c>backups</c>, which is the key of the
/// group's stored document.
/// </summary>
/// <remarks>
/// It only writes: a document that is read gets its group from its type.
/// </remarks>
internal sealed class AppSettingsGroupSerializer : SerializerBase<AppSettingsGroup>
{
    /// <summary>
    /// The key of <paramref name="group"/>'s stored document.
    /// </summary>
    public static string ToId(AppSettingsGroup group) =>
        Enum.IsDefined(group)
            ? group.ToString().ToLowerInvariant()
            : throw new ArgumentOutOfRangeException(nameof(group), group, "The settings group is not known.");

    public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, AppSettingsGroup value) =>
        context.Writer.WriteString(ToId(value));
}
