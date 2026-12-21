using System;

namespace LeAccess.Accessibility.Controls;

// The player's mod button choice. Automatic is Create on PlayStation pads and L3 on the others.
internal enum ModifierChoice { Automatic, Back, LeftStickPress }

// What the choice means for a pad and for the config text. See reference/controls-bindings.md.
internal static class ModButtons
{
    // The [Controller bindings] ModButton values, in the order the menu steps through them.
    internal static readonly string[] Values = { BindingText.Default, nameof(PadInput.Back), nameof(PadInput.LeftStickPress) };

    internal static PadInput For(ModifierChoice choice, bool playStation) => choice switch
    {
        ModifierChoice.Back => PadInput.Back,
        ModifierChoice.LeftStickPress => PadInput.LeftStickPress,
        _ => playStation ? PadInput.Back : PadInput.LeftStickPress
    };

    // Whether the mod button's game action may be switched off. View on a pad other than PlayStation is the only way
    // to the game's controller menu wheel, so it never is.
    internal static bool Frees(PadInput modifier, bool playStation) => modifier != PadInput.Back || playStation;

    // Unreadable text counts as the default.
    internal static ModifierChoice Parse(string text)
    {
        text = text?.Trim();
        if (string.Equals(text, nameof(PadInput.Back), StringComparison.OrdinalIgnoreCase)) return ModifierChoice.Back;
        return string.Equals(text, nameof(PadInput.LeftStickPress), StringComparison.OrdinalIgnoreCase)
            ? ModifierChoice.LeftStickPress : ModifierChoice.Automatic;
    }

    // The retired Exploration/LeftStickOnOtherPads option: off meant Back or View on every pad. A ModButton the player
    // already set is kept.
    internal static string Migrate(bool leftStickOnOtherPads, string current) =>
        !leftStickOnOtherPads && Parse(current) == ModifierChoice.Automatic ? nameof(PadInput.Back) : current;
}
