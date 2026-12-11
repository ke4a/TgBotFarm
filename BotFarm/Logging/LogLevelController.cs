using System.Text.Json;
using BotFarm.Core.Abstractions;
using BotFarm.Core.Models;
using BotFarm.Core.Services;
using Microsoft.Extensions.Primitives;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace BotFarm.Logging;

/// <summary>
/// Holds the minimum log level and applies it to the NLog console and file rules and to the filter of the logging
/// factory, which decides what the OpenTelemetry log export receives.
/// </summary>
/// <remarks>
/// The saved level is also kept in a local copy, so it can apply before the database is reachable. NLog reads the level
/// from a global diagnostics value because, unlike a variable, it survives a reload of <c>nlog.config</c>.
/// </remarks>
public sealed class LogLevelController
{
    /// <summary>The name of the global diagnostics value <c>nlog.config</c> reads the minimum level from.</summary>
    public const string NLogVariable = "minLevel";

    private const string FileName = "log-level.json";
    private const int NotSaved = -1;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string _copyPath;
    private readonly bool _copyUnusable;
    private readonly Exception? _copyException;
    private int _saved = NotSaved;

    /// <summary>
    /// Reads the default level from <c>Logging:LogLevel:Default</c> in <paramref name="configuration"/> and the saved
    /// level from the local copy, then applies the level to NLog.
    /// </summary>
    public LogLevelController(IConfiguration configuration, IAppDataPaths dataPaths)
    {
        DefaultLevel = LoggingSettingsDocument.TryParseLevel(configuration["Logging:LogLevel:Default"], out var configured)
            ? configured
            : LogLevel.Information;
        _copyPath = Path.Combine(dataPaths.Settings, FileName);
        if (File.Exists(_copyPath))
        {
            try
            {
                var copy = JsonSerializer.Deserialize<LocalCopy>(File.ReadAllText(_copyPath), JsonOptions);
                if (LoggingSettingsDocument.TryParseLevel(copy?.MinimumLevel, out var saved))
                {
                    _saved = (int)saved;
                }
                else
                {
                    _copyUnusable = true;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                _copyUnusable = true;
                _copyException = exception;
            }
        }

        SetNLogLevel();
    }

    /// <summary>The level that applies while none is saved: the settings file's, else Information.</summary>
    public LogLevel DefaultLevel { get; }

    /// <summary>Whether a level was saved on the dashboard.</summary>
    public bool IsSaved => Volatile.Read(ref _saved) != NotSaved;

    /// <summary>The minimum level in effect.</summary>
    public LogLevel Level => Volatile.Read(ref _saved) is var saved && saved != NotSaved ? (LogLevel)saved : DefaultLevel;

    /// <summary>
    /// Reports a local copy that could not be used, then follows the logging settings of <paramref name="provider"/>:
    /// every load, save and reset puts the level it holds in effect and brings the local copy in line.
    /// </summary>
    public void Attach(AppSettingsProvider provider, ILogger<LogLevelController> logger)
    {
        if (_copyUnusable)
        {
            logger.LogWarning(
                _copyException,
                "The saved log level in {Path} could not be used. The default level {Level} applies until the saved level is read from the database.",
                _copyPath,
                DefaultLevel);
        }

        ChangeToken.OnChange(
            () => provider.GetChangeToken(AppSettingsGroup.Logging),
            () => Apply(provider.GetSettings(AppSettingsGroup.Logging) as LoggingSettingsDocument));
    }

    private void Apply(LoggingSettingsDocument? settings)
    {
        LogLevel? saved = LoggingSettingsDocument.TryParseLevel(settings?.MinimumLevel, out var level) ? level : null;
        Volatile.Write(ref _saved, saved is { } value ? (int)value : NotSaved);
        SetNLogLevel();
        WriteCopy(saved);
    }

    private void SetNLogLevel()
    {
        NLog.GlobalDiagnosticsContext.Set(NLogVariable, NLog.LogLevel.FromOrdinal((int)Level).ToString());
        NLog.LogManager.ReconfigExistingLoggers();
    }

    /// <summary>
    /// Writes the local copy through a temporary file, so a crash cannot leave a partial file, or deletes it when no
    /// level is saved.
    /// </summary>
    private void WriteCopy(LogLevel? saved)
    {
        if (saved is null)
        {
            if (File.Exists(_copyPath))
            {
                File.Delete(_copyPath);
            }

            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_copyPath)!);
        var temporaryPath = _copyPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(new LocalCopy(saved.ToString()), JsonOptions));
        File.Move(temporaryPath, _copyPath, overwrite: true);
    }

    private sealed record LocalCopy(string? MinimumLevel);
}
