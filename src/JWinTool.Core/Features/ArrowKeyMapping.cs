namespace JWinTool.Core.Features;

/// <summary>Virtual key codes this feature cares about.</summary>
public static class VirtualKeys
{
    public const int Left = 0x25;

    public const int Up = 0x26;

    public const int Right = 0x27;

    public const int Down = 0x28;

    public const int I = 0x49;

    public const int J = 0x4A;

    public const int K = 0x4B;

    public const int L = 0x4C;

    public const int M = 0x4D;

    public const int N = 0x4E;

    /// <summary>Generic Ctrl, as the keyboard state and applications report it.</summary>
    public const int Control = 0x11;

    public const int LeftControl = 0xA2;

    /// <summary>Keys usable as the remap's layer key — see <see cref="RemapLayerKey"/>.</summary>
    public const int CapsLock = 0x14;

    public const int ScrollLock = 0x91;

    public const int Menu = 0x5D;
}

/// <summary>
/// How one key press should be rewritten.
/// </summary>
/// <param name="TargetVirtualKey">The arrow key to deliver.</param>
/// <param name="AddControl">Whether to hold Ctrl for the arrow, i.e. a word-wise jump.</param>
public sealed record ArrowMapping(int TargetVirtualKey, bool AddControl);

/// <summary>Settings for the remap.</summary>
/// <param name="UseControlForWordJump">
/// The macOS build sent Option+Arrow for N/M, which is the word-wise jump on that
/// platform, and the Windows spelling of the same intent is Ctrl+Arrow. Set to false to
/// send a plain arrow instead, which moves by one character.
/// </param>
public sealed record ArrowKeyMappingOptions(bool UseControlForWordJump = true);

/// <summary>
/// The IJKL/NM remap table, ported from the macOS keymap.
/// </summary>
/// <remarks>
/// Pure and static so the decision can be tested without installing a hook.
/// Like the original, this matches on physical key codes rather than characters, so on
/// a non-QWERTY layout the letters move with their key positions. The chord is armed by
/// a layer key rather than by a modifier — see <see cref="RemapLayerKey"/> for why Alt,
/// the macOS build's Option key, is not one.
/// </remarks>
public static class ArrowKeyMapping
{
    public static ArrowMapping? Map(
        int virtualKey,
        bool layerDown,
        ArrowKeyMappingOptions? options = null)
    {
        if (!layerDown)
        {
            return null;
        }

        var useControl = (options ?? new ArrowKeyMappingOptions()).UseControlForWordJump;

        return virtualKey switch
        {
            VirtualKeys.I => new ArrowMapping(VirtualKeys.Up, AddControl: false),
            VirtualKeys.J => new ArrowMapping(VirtualKeys.Left, AddControl: false),
            VirtualKeys.K => new ArrowMapping(VirtualKeys.Down, AddControl: false),
            VirtualKeys.L => new ArrowMapping(VirtualKeys.Right, AddControl: false),
            VirtualKeys.N => new ArrowMapping(VirtualKeys.Left, AddControl: useControl),
            VirtualKeys.M => new ArrowMapping(VirtualKeys.Right, AddControl: useControl),
            _ => null,
        };
    }

    /// <summary>Human-readable description used by the tray tooltip.</summary>
    public static string Describe(RemapLayerKey layerKey, ArrowKeyMappingOptions? options = null)
    {
        var useControl = (options ?? new ArrowKeyMappingOptions()).UseControlForWordJump;
        var wordJump = useControl ? "Ctrl+Left/Right" : "a plain Left/Right";
        var name = layerKey.DisplayName;

        return $"{name}+I/J/K/L are arrow keys; {name}+N/M jump by word ({wordJump}).";
    }

    /// <summary>
    /// The remap's name as the tray menu shows it. One source, so a label can never
    /// disagree with the key it describes.
    /// </summary>
    public static string Label(RemapLayerKey layerKey) =>
        $"{layerKey.DisplayName}+IJKL → Arrow Keys";
}
