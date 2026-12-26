using System.Text.Json;
using System.Text.Json.Serialization;

namespace JWinTool.Core.Settings;

/// <summary>
/// Feature toggles, persisted so they survive a restart.
/// </summary>
public sealed record AppSettings
{
    [JsonPropertyName("arrowKeyRemapEnabled")]
    public bool ArrowKeyRemapEnabled { get; init; }

    /// <remarks>
    /// The macOS chord for the word-wise jump was Option+Arrow, which is that
    /// platform's jump-by-word. On Windows the same intent is Ctrl+Arrow — Alt
    /// there means browser back/forward — so this defaults to true; false sends a
    /// plain arrow, which moves by one character.
    /// </remarks>
    [JsonPropertyName("useControlForWordJump")]
    public bool UseControlForWordJump { get; init; } = true;

    /// <remarks>
    /// Which key arms the arrow remap: a name from
    /// <see cref="Features.RemapLayerKeys.Known"/>, or a key code of the user's own as
    /// <c>0x14</c> or <c>0xFF:0x63</c>. Unrecognised names fall back to the default
    /// rather than disabling the feature, and the tray says so.
    /// </remarks>
    [JsonPropertyName("remapLayerKey")]
    public string RemapLayerKey { get; init; } = Features.RemapLayerKeys.DefaultName;
}

/// <summary>
/// Reads and writes <c>%APPDATA%\JWinTool\settings.json</c>.
/// </summary>
/// <remarks>
/// File-based rather than registry-based so it goes through the same injectable
/// file context as everything else and can be tested against a scratch home.
/// Kept out of <c>~/.jpmanager</c>, which is the jpmanager-compatible data store
/// other tools read.
/// </remarks>
public sealed class AppSettingsStore
{
    private readonly Proxy.ProxyFileContext _context;

    public AppSettingsStore(Proxy.ProxyFileContext context)
    {
        _context = context;
    }

    public string SettingsPath =>
        Path.Combine(
            _context.EnvironmentLookup("APPDATA") ?? _context.HomeDirectory,
            "JWinTool",
            "settings.json");

    public AppSettings Load()
    {
        var content = _context.ReadTextFile(SettingsPath);
        if (content.Trim().Length == 0)
        {
            return new AppSettings();
        }

        try
        {
            return JsonSerializer.Deserialize<AppSettings>(content) ?? new AppSettings();
        }
        catch (JsonException)
        {
            // A corrupt settings file must not stop the app from starting.
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var content = JsonSerializer.Serialize(settings, new JsonSerializerOptions
        {
            WriteIndented = true,
            NewLine = "\n",
        });

        _context.WriteTextFile(SettingsPath, content + "\n");
    }
}
