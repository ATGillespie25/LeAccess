using System.Collections.Generic;

namespace LeAccess.Accessibility.Controls;

// One pad in one frame. OtherDown: any input besides the mod button is down or fired. BoundPressed and UnboundPressed:
// a bound input, or a button or trigger with no command, went down. Stick is the left stick's distance from rest.
internal readonly record struct LayerPad(int Id, bool ModDown, bool OtherDown, bool BoundPressed, bool UnboundPressed, float Stick);

// PadsChanged: a pad arrived or left. Changed: controller maps, bindings or a setting changed.
internal readonly record struct LayerFrame(double Now, bool Enabled, bool Gameplay, bool MenuOpen, bool LatchOn,
    bool PadsChanged, bool Changed, IReadOnlyList<LayerPad> Pads);

// Owner is the pad whose buttons form chords (-1 when the layer is off). Latched: on with the mod button up.
// LeaveCue: the end of the layer should be heard. DroppedBy: the pad whose button or trigger ended the latch this frame
// (-1 for none).
internal readonly record struct LayerState(bool Active, bool Entered, bool Left, bool LeaveCue, int Owner, bool Latched,
    int DroppedBy);

// Whether the mod button's layer is on: held, or latched by a tap. Every doubt drops the latch.
// See reference/controls-bindings.md.
internal sealed class ModifierLayer
{
    internal const double TapSeconds = 0.3;
    internal const double LatchSeconds = 5;
    internal const float StickLimit = 0.3f;

    // Closing: the mod button is down again after a latch; its release ends the layer.
    private enum Phase { Off, Held, Latched, Closing }

    private readonly HashSet<int> _down = new();
    private Phase _phase;
    private int _owner = -1, _droppedBy = -1;
    private double _since;
    private bool _spoiled;

    // A press or release that sets which commands a fired input counts for. Right stick directions with no command are
    // neither: they are not buttons. A trigger whose game binding cannot be held back counts as unbound.
    internal static (bool Bound, bool Unbound) Classify(PadFrame frame, CommandTable table)
    {
        bool bound = false, unbound = false;
        for (var input = PadInput.FaceSouth; input <= PadInput.RightStickRight; input++)
        {
            if (frame.HasUnguarded(input)) unbound = true;
            if (!frame.Has(input)) continue;
            if (IsBound(table, input)) bound = true;
            else if (input < PadInput.RightStickUp) unbound = true;
        }
        return (bound, unbound);
    }

    private static bool IsBound(CommandTable table, PadInput input)
    {
        foreach (var binding in table.Bindings)
            if (binding.Pad.Input == input) return true;
        return false;
    }

    // The command of the owning pad's press. A trigger that cannot be held back drops the latch, but its command is
    // still named as unguarded in that frame.
    internal static PadResolution Resolve(CommandTable table, LayerState state, IReadOnlyDictionary<int, PadFrame> frames)
    {
        if (!frames.TryGetValue(state.Active ? state.Owner : state.DroppedBy, out var frame)) return default;
        if (!state.Active) frame.Pressed = 0;
        return table.ResolvePad(frame, true);
    }

    internal LayerState Step(in LayerFrame frame)
    {
        var before = _phase;
        _droppedBy = -1;
        bool entered = false;
        if (before == Phase.Off) entered = TryEnter(frame);
        else Advance(frame);
        _down.Clear();
        foreach (var pad in frame.Pads)
            if (pad.ModDown) _down.Add(pad.Id);
        bool left = before != Phase.Off && _phase == Phase.Off;
        bool cue = left && (frame.LatchOn || before is Phase.Latched or Phase.Closing);
        return new LayerState(_phase != Phase.Off, entered, left, cue, _owner, _phase == Phase.Latched, _droppedBy);
    }

    // After an error: off, and a mod button still down does not count until it has come up.
    internal void Reset() => End();

    private bool TryEnter(in LayerFrame frame)
    {
        if (!frame.Enabled || !frame.Gameplay) return false;
        foreach (var pad in frame.Pads)
        {
            if (!pad.ModDown || _down.Contains(pad.Id)) continue;
            _phase = Phase.Held;
            _owner = pad.Id;
            _since = frame.Now;
            _spoiled = Spoils(pad);
            return true;
        }
        return false;
    }

    private void Advance(in LayerFrame frame)
    {
        LayerPad? owner = null;
        foreach (var pad in frame.Pads)
            if (pad.Id == _owner) owner = pad;
        bool forced = !frame.Enabled || !frame.Gameplay || frame.PadsChanged || owner is null;
        if (_phase != Phase.Held) forced |= frame.MenuOpen || frame.Changed || !frame.LatchOn;
        if (forced) { End(); return; }
        var own = owner.Value;
        switch (_phase)
        {
            case Phase.Held:
                _spoiled |= Spoils(own);
                if (own.ModDown) return;
                if (!frame.LatchOn || frame.MenuOpen || _spoiled || frame.Now - _since > TapSeconds) { End(); return; }
                _phase = Phase.Latched;
                _since = frame.Now;
                return;
            case Phase.Latched:
                if (own.ModDown && !_down.Contains(own.Id)) _phase = Phase.Closing;
                else if (own.Stick >= StickLimit || own.UnboundPressed || frame.Now - _since >= LatchSeconds)
                {
                    if (own.UnboundPressed) _droppedBy = own.Id;
                    End();
                }
                else if (own.BoundPressed) _since = frame.Now;
                return;
            case Phase.Closing:
                if (!own.ModDown) End();
                return;
        }
    }

    private static bool Spoils(LayerPad pad) =>
        pad.OtherDown || pad.BoundPressed || pad.UnboundPressed || pad.Stick >= StickLimit;

    private void End()
    {
        _phase = Phase.Off;
        _owner = -1;
    }
}
