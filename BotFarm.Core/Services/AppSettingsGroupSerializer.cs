using System.Diagnostics.CodeAnalysis;
using BotFarm.Core.Models;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;

namespace BotFarm.Core.Services;

/// <summary>
/// Stores an <see cref="AppSettingsGroup"/> as its lowercase name, such as <c>backups</c>, which is the key of the
/// group's stored document.
/// </summary>
internal sealed class AppSettingsGroupSerializer : SerializerBase<AppSettingsGroup>
{
    /// <summary>
    /// The key of <paramref name="group"/>'s stored document.
    /// </summary>
    public static string ToId(AppSettingsGroup group) =>
        Enum.IsDefined(group)
            ? group.ToString().ToLowerInvariant()
            : throw new ArgumentOutOfRangeException(nameof(group), group, "The settings group is not known.");

    /// <summary>
    /// Finds the group whose stored document has the key <paramref name="id"/>.
    /// </summary>
    /// <returns>Whether <paramref name="id"/> is the key of a group.</returns>
    public static bool TryParseId(string? id, [NotNullWhen(true)] out AppSettingsGroup? group)
    {
        foreach (var candidate in Enum.GetValues<AppSettingsGroup>())
        {
            if (string.Equals(id, ToId(candidate), StringComparison.Ordinal))
            {
                group = candidate;
                return true;
            }
        }

        group = null;
        return false;
    }

    public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, AppSettingsGroup value) =>
        context.Writer.WriteString(ToId(value));

    public override AppSettingsGroup Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
    {
        var id = context.Reader.ReadString();
        return TryParseId(id, out var group)
            ? group.Value
            : throw new FormatException($"'{id}' is not the key of an app settings group.");
    }
}
