using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using JWinTool.Core.Proxy;

namespace JWinTool.Core.Updates;

/// <summary>
/// Protects the proxy password at rest. The live implementation is DPAPI in
/// the current user's scope; tests substitute a reversible stand-in.
/// </summary>
public interface IUpdateProxyProtector
{
    string Protect(string plaintext);

    string Unprotect(string protectedValue);
}

/// <summary>DPAPI (<c>CurrentUser</c>), which ties the ciphertext to this Windows account.</summary>
public sealed class DpapiUpdateProxyProtector : IUpdateProxyProtector
{
    private static readonly byte[] Entropy = "JWinTool.UpdateProxy.v1"u8.ToArray();

    public string Protect(string plaintext) =>
        Convert.ToBase64String(ProtectedData.Protect(
            Encoding.UTF8.GetBytes(plaintext),
            Entropy,
            DataProtectionScope.CurrentUser));

    public string Unprotect(string protectedValue) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(
            Convert.FromBase64String(protectedValue),
            Entropy,
            DataProtectionScope.CurrentUser));
}

/// <summary>
/// Reads and writes <c>%APPDATA%\JWinTool\update-proxy.json</c>.
/// </summary>
/// <remarks>
/// A separate file from <c>settings.json</c> for the same reason AI SSH keeps
/// its <c>update-proxy.toml</c> apart from the shared config: the daemon and
/// the tray read settings, but only the update check reads this, and a broken
/// value here must not be papered over with the settings fallback. Missing
/// file means "no proxy; connect directly". A file that exists but cannot be
/// read, parsed or decrypted is an error, never a silent direct connection.
/// </remarks>
public sealed class UpdateProxyStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly ProxyFileContext _context;
    private readonly IUpdateProxyProtector _protector;

    public UpdateProxyStore(ProxyFileContext context, IUpdateProxyProtector? protector = null)
    {
        _context = context;
        _protector = protector ?? new DpapiUpdateProxyProtector();
    }

    public string FilePath =>
        Path.Combine(
            _context.EnvironmentLookup("APPDATA") ?? _context.HomeDirectory,
            "JWinTool",
            "update-proxy.json");

    /// <summary>
    /// Returns the saved proxy, or <c>null</c> when no file exists. Any other
    /// failure throws <see cref="UpdateProxyException"/>.
    /// </summary>
    public UpdateProxy? Load()
    {
        var resolved = _context.ExpandPath(FilePath);
        string content;
        try
        {
            // Only a definite "not there" counts as no proxy. File.Exists returns
            // false for an unreadable path too, which would quietly turn a broken
            // file into a direct connection; opening it reports the real error.
            content = File.ReadAllText(resolved, Encoding.UTF8);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new UpdateProxyException($"The update proxy setting at {resolved} could not be read: {error.Message}", error);
        }

        StoredProxy? stored;
        try
        {
            stored = JsonSerializer.Deserialize<StoredProxy>(content, JsonOptions);
        }
        catch (JsonException error)
        {
            throw new UpdateProxyException($"The update proxy setting at {resolved} is not valid JSON: {error.Message}", error);
        }

        if (stored is null)
        {
            throw new UpdateProxyException($"The update proxy setting at {resolved} is empty.");
        }

        if (!UpdateProxy.Schemes.Contains(stored.Scheme, StringComparer.Ordinal)
            || string.IsNullOrEmpty(stored.Host)
            || stored.Port < 1
            || stored.Port > 65535)
        {
            throw new UpdateProxyException($"The update proxy setting at {resolved} is incomplete.");
        }

        var username = stored.Username ?? "";
        var password = "";
        if (username.Length > 0)
        {
            if (stored.ProtectedPassword is null)
            {
                throw new UpdateProxyException($"The update proxy setting at {resolved} has a username but no password.");
            }

            try
            {
                password = _protector.Unprotect(stored.ProtectedPassword);
            }
            catch (Exception error) when (error is CryptographicException or FormatException)
            {
                throw new UpdateProxyException($"The update proxy password at {resolved} could not be decrypted.", error);
            }
        }

        return new UpdateProxy(stored.Scheme, stored.Host, stored.Port, username, password);
    }

    /// <summary>
    /// Saves the proxy, or deletes the file when <paramref name="proxy"/> is
    /// <c>null</c> (the user cleared the address to connect directly).
    /// </summary>
    public void Save(UpdateProxy? proxy)
    {
        var resolved = _context.ExpandPath(FilePath);
        if (proxy is null)
        {
            try
            {
                if (File.Exists(resolved))
                {
                    File.Delete(resolved);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new UpdateProxyException($"The update proxy setting at {resolved} could not be removed: {error.Message}", error);
            }

            return;
        }

        string? protectedPassword = null;
        if (proxy.HasCredentials)
        {
            try
            {
                protectedPassword = _protector.Protect(proxy.Password);
            }
            catch (Exception error) when (error is CryptographicException or PlatformNotSupportedException)
            {
                throw new UpdateProxyException($"The update proxy password could not be protected: {error.Message}", error);
            }
        }

        var stored = new StoredProxy
        {
            Scheme = proxy.Scheme,
            Host = proxy.Host,
            Port = proxy.Port,
            Username = proxy.HasCredentials ? proxy.Username : null,
            ProtectedPassword = protectedPassword,
        };
        var content = JsonSerializer.Serialize(stored, JsonOptions) + "\n";
        try
        {
            _context.WriteTextFile(FilePath, content);
        }
        catch (ProxyEngineException error)
        {
            throw new UpdateProxyException($"The update proxy setting at {resolved} could not be saved: {error.Message}", error);
        }
    }

    private sealed class StoredProxy
    {
        [JsonPropertyName("scheme")]
        public string Scheme { get; set; } = "";

        [JsonPropertyName("host")]
        public string Host { get; set; } = "";

        [JsonPropertyName("port")]
        public int Port { get; set; }

        [JsonPropertyName("username")]
        public string? Username { get; set; }

        [JsonPropertyName("protectedPassword")]
        public string? ProtectedPassword { get; set; }
    }
}
