namespace SpamDrafter.Core.Overlay;

/// <summary>Raccourci clavier global, écrit « Ctrl+Alt+S ». Il faut Ctrl ou Alt, sauf pour les touches F1 à F24.</summary>
public readonly record struct HotKey(bool Ctrl, bool Alt, bool Shift, string Key)
{
    public const string Default = "Ctrl+Alt+S";

    /// <summary>Code Windows de la touche.</summary>
    public int VirtualKey => Key.Length == 1 ? Key[0] : 0x70 + int.Parse(Key.AsSpan(1)) - 1;

    /// <summary>Touches acceptées : A à Z, 0 à 9, F1 à F24.</summary>
    private static bool IsKey(string k) =>
        k.Length == 1 ? k[0] is >= 'A' and <= 'Z' or >= '0' and <= '9'
        : k.Length is 2 or 3 && k[0] == 'F' && int.TryParse(k.AsSpan(1), out var n) && n is >= 1 and <= 24;

    public bool IsValid => Key is { Length: > 0 } && IsKey(Key) && (Ctrl || Alt || Key.Length > 1);

    public static bool TryParse(string? text, out HotKey hotKey)
    {
        bool ctrl = false, alt = false, shift = false;
        var key = "";
        foreach (var part in (text ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            switch (part.ToUpperInvariant())
            {
                case "CTRL": ctrl = true; break;
                case "ALT": alt = true; break;
                case "MAJ" or "SHIFT": shift = true; break;
                case var k when key.Length == 0: key = k; break;
                default: hotKey = default; return false;
            }
        hotKey = new HotKey(ctrl, alt, shift, key);
        return hotKey.IsValid;
    }

    public override string ToString() => (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Maj+" : "") + Key;
}
