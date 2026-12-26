using System.Text;

using JWinTool.Core.Features;

namespace JWinTool.Core.Cli;

/// <summary>
/// How the <c>keys</c> probe writes down what it saw. Pure, so the reading of a keyboard's
/// output can be tested without a keyboard.
/// </summary>
internal static class KeyProbeReport
{
    /// <summary>One event, as the probe prints it while it happens.</summary>
    public static string Describe(KeyboardHookEvent hookEvent)
    {
        var direction = hookEvent.IsKeyDown ? "down" : "up  ";
        var flags = new List<string>();
        if (hookEvent.AltDown)
        {
            flags.Add("alt");
        }

        if (hookEvent.Extended)
        {
            flags.Add("ext");
        }

        if (hookEvent.Injected)
        {
            flags.Add("injected");
        }

        var flagText = flags.Count == 0 ? "-" : string.Join(",", flags);

        return $"  {direction} vk=0x{hookEvent.VirtualKey:X2} scan=0x{hookEvent.ScanCode:X2} "
            + $"flags={flagText}  {Name(hookEvent.VirtualKey)}";
    }

    /// <summary>
    /// What the events add up to: which keys were seen, and — the reason this command
    /// exists — which of them the keyboard reported a press for without ever reporting a
    /// release, which is what an Fn key usually looks like from here.
    /// </summary>
    public static string Summarise(IReadOnlyList<KeyboardHookEvent> events)
    {
        var summary = new StringBuilder();
        summary.AppendLine();
        summary.AppendLine("Summary");

        if (events.Count == 0)
        {
            summary.AppendLine("  No key events were seen at all.");
            summary.AppendLine("  A key that produces nothing here is handled inside the keyboard itself,");
            summary.AppendLine("  so no program on this machine can bind it.");
            return summary.ToString();
        }

        var keys = events
            .GroupBy(hookEvent => (hookEvent.VirtualKey, hookEvent.ScanCode))
            .OrderBy(group => group.Key.VirtualKey)
            .ThenBy(group => group.Key.ScanCode)
            .ToList();

        summary.AppendLine($"  {events.Count} events, {keys.Count} distinct keys");

        foreach (var key in keys)
        {
            var downs = key.Count(hookEvent => hookEvent.IsKeyDown);
            var ups = key.Count(hookEvent => !hookEvent.IsKeyDown);
            summary.AppendLine($"    {Label(key.Key.VirtualKey, key.Key.ScanCode)} down {downs}, up {ups}");
        }

        var neverReleased = keys
            .Where(key => key.Count(hookEvent => hookEvent.IsKeyDown) > key.Count(hookEvent => !hookEvent.IsKeyDown))
            .Select(key => Label(key.Key.VirtualKey, key.Key.ScanCode))
            .ToList();

        if (neverReleased.Count > 0)
        {
            summary.AppendLine($"  Pressed but never released: {string.Join(", ", neverReleased)}");
            summary.AppendLine("  A key that shows this after being pressed and released is handled inside the");
            summary.AppendLine("  keyboard: it cannot stay down for a whole chord, so a remap drops it after the");
            summary.AppendLine("  first key it arms. (One held down when the run ended has no release either.)");
        }

        return summary.ToString();
    }

    private static string Label(int virtualKey, int scanCode) =>
        $"{Name(virtualKey)} (vk=0x{virtualKey:X2} scan=0x{scanCode:X2})";

    /// <summary>Names the keys worth recognising by eye; anything else stays numeric.</summary>
    public static string Name(int virtualKey)
    {
        if (virtualKey is >= 0x41 and <= 0x5A)
        {
            return ((char)virtualKey).ToString();
        }

        if (virtualKey is >= 0x30 and <= 0x39)
        {
            return ((char)virtualKey).ToString();
        }

        if (virtualKey is >= 0x70 and <= 0x87)
        {
            return $"F{virtualKey - 0x6F}";
        }

        return virtualKey switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x10 => "Shift",
            0x11 => "Ctrl",
            0x12 => "Alt",
            0x14 => "CapsLock",
            0x1B => "Esc",
            0x20 => "Space",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x5B => "LeftWin",
            0x5C => "RightWin",
            0x5D => "Menu",
            0x90 => "NumLock",
            0x91 => "ScrollLock",
            0xA0 => "LeftShift",
            0xA1 => "RightShift",
            0xA2 => "LeftCtrl",
            0xA3 => "RightCtrl",
            0xA4 => "LeftAlt",
            0xA5 => "RightAlt",
            0xFF => "unassigned (where a vendor key lands, an Fn key most of all)",
            _ => $"vk 0x{virtualKey:X2}",
        };
    }
}
