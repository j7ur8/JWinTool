namespace JWinTool.Core.Features;

/// <summary>
/// The key that arms the arrow-key remap: held down, I/J/K/L/N/M become arrows.
/// </summary>
/// <param name="Name">The token this key is configured by, in the settings file.</param>
/// <param name="VirtualKey">The key code the low-level hook reports for it.</param>
/// <param name="ScanCode">
/// Zero when the virtual key identifies the key on its own, which is the usual case.
/// Some keyboards report a key — an Fn key above all — under a code it shares with
/// others, and only the scan code tells them apart.
/// </param>
/// <param name="DisplayName">How the key is named to the user.</param>
/// <param name="HasNativeFunction">
/// Whether the key does something on its own that a plain tap has to give back: the
/// remap swallows it while it is held, so CapsLock would otherwise stop toggling the
/// caps state, and ScrollLock stop toggling scroll lock.
/// </param>
/// <param name="ReportsKeyUp">
/// Whether the keyboard reports the key's release. A key held only in firmware
/// sometimes reports the press alone, in which case it cannot stay down for a whole
/// chord — it arms one key and is dropped again as soon as that key is seen — and it is
/// never replayed as a tap either, because there is no moment that would be the end of it.
/// </param>
public sealed record RemapLayerKey(
    string Name,
    int VirtualKey,
    int ScanCode,
    string DisplayName,
    bool HasNativeFunction,
    bool ReportsKeyUp)
{
    /// <summary>
    /// Whether the system's own keyboard state can be asked about this key.
    /// </summary>
    /// <remarks>
    /// 0xFF is where every key a keyboard has no standard code for lands, and the system
    /// does not follow it: asking whether it is down always answers "no". A layer key like
    /// that has to be trusted from its own events instead, or the layer would be dropped
    /// the moment a chord is pressed — measured with a keyboard that sends an Fn key,
    /// which is <c>vk=0xFF</c> and reports its press and release faithfully.
    /// </remarks>
    public bool StateIsPollable => VirtualKey is > 0 and < 0xFF;

    /// <summary>
    /// Whether one physical key event is this key. The scan code is consulted only for
    /// the keys that need it, so a preset that identifies itself by virtual key alone
    /// matches whatever scan code the keyboard happens to send.
    /// </summary>
    public bool Matches(int virtualKey, int scanCode) =>
        virtualKey == VirtualKey && (ScanCode == 0 || scanCode == ScanCode);

    public bool Matches(KeyboardHookEvent hookEvent) =>
        Matches(hookEvent.VirtualKey, hookEvent.ScanCode);
}

/// <summary>
/// The layer keys the remap can be armed by, and the parsing of the configured name.
/// </summary>
/// <remarks>
/// Only keys that do nothing while they are held are offered. A modifier cannot be one:
/// its whole function is what it does while it is down, so a remap that swallowed it
/// could not give that back on release — Ctrl would simply stop being Ctrl. The keys
/// below are all discrete, and the ones that toggle something get their toggle back
/// from a plain tap.
/// </remarks>
public static class RemapLayerKeys
{
    public const string CapsLockName = "capslock";

    public const string ScrollLockName = "scrolllock";

    public const string MenuName = "menu";

    public const string FnName = "fn";

    /// <summary>
    /// The Fn key, as a keyboard that sends one reports it, or zero when it reports
    /// nothing — which is the usual case, because an Fn key is normally handled inside
    /// the keyboard and never reaches Windows. Measured with <c>JWinTool.Cli keys</c>:
    /// such a keyboard sends <c>vk=0xFF scan=0x78 flags=ext</c>, press and release both.
    /// </summary>
    public const int FnVirtualKey = 0xFF;

    /// <summary>
    /// The scan code that goes with <see cref="FnVirtualKey"/>, pinned because 0xFF is
    /// where every key a keyboard has no standard code for lands: the code alone does not
    /// say which key it was.
    /// </summary>
    public const int FnScanCode = 0x78;

    /// <summary>Whether the keyboard says when the Fn key is let go, as measured.</summary>
    public const bool FnReportsKeyUp = true;

    /// <summary>
    /// An Fn key can be bound only if the keyboard actually sends one, so the name is
    /// offered only once it has been seen.
    /// </summary>
    public static bool IsFnAvailable => FnVirtualKey != 0;

    public static RemapLayerKey CapsLock { get; } = new(
        CapsLockName,
        VirtualKeys.CapsLock,
        ScanCode: 0,
        "CapsLock",
        HasNativeFunction: true,
        ReportsKeyUp: true);

    public static RemapLayerKey ScrollLock { get; } = new(
        ScrollLockName,
        VirtualKeys.ScrollLock,
        ScanCode: 0,
        "ScrollLock",
        HasNativeFunction: true,
        ReportsKeyUp: true);

    public static RemapLayerKey Menu { get; } = new(
        MenuName,
        VirtualKeys.Menu,
        ScanCode: 0,
        "Menu",
        HasNativeFunction: true,
        ReportsKeyUp: true);

    public static RemapLayerKey Fn { get; } = new(
        FnName,
        FnVirtualKey,
        FnScanCode,
        "Fn",
        HasNativeFunction: false,
        ReportsKeyUp: FnReportsKeyUp);

    /// <summary>
    /// The layer key in use when the settings file does not say (or says something
    /// unrecognised): the Fn key itself where the keyboard sends one, CapsLock otherwise.
    /// </summary>
    public static RemapLayerKey Default => IsFnAvailable ? Fn : CapsLock;

    public static string DefaultName => Default.Name;

    public static IReadOnlyList<RemapLayerKey> Known { get; } =
        IsFnAvailable ? [Fn, CapsLock, ScrollLock, Menu] : [CapsLock, ScrollLock, Menu];

    /// <summary>
    /// Reads a configured layer key: one of the names in <see cref="Known"/>, or a key
    /// code of the user's own as <c>&lt;virtual-key&gt;</c> or
    /// <c>&lt;virtual-key&gt;:&lt;scan-code&gt;</c>, in hexadecimal or decimal.
    /// </summary>
    /// <remarks>
    /// The numeric form exists because a keyboard can send an Fn key under a code this
    /// build has never heard of, and finding it is what <c>JWinTool.Cli keys</c> is for.
    /// A key written that way is assumed to report its release and to have no function of
    /// its own: the first is reconciled against the keyboard state anyway, and the second
    /// only means a tap is passed straight through.
    /// </remarks>
    public static bool TryParse(string? value, out RemapLayerKey layerKey)
    {
        layerKey = Default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var token = value.Trim();

        foreach (var known in Known)
        {
            if (string.Equals(known.Name, token, StringComparison.OrdinalIgnoreCase))
            {
                layerKey = known;
                return true;
            }
        }

        var parts = token.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length > 2
            || !TryParseKeyCode(parts[0], out var virtualKey)
            || virtualKey is <= 0 or > 0xFF)
        {
            return false;
        }

        var scanCode = 0;
        if (parts.Length == 2 && !TryParseKeyCode(parts[1], out scanCode))
        {
            return false;
        }

        layerKey = new RemapLayerKey(
            token,
            virtualKey,
            scanCode,
            $"0x{virtualKey:X2}",
            HasNativeFunction: false,
            ReportsKeyUp: true);

        return true;
    }

    private static bool TryParseKeyCode(string text, out int value) =>
        int.TryParse(text, out value)
        || int.TryParse(
            text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text,
            System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture,
            out value);
}
