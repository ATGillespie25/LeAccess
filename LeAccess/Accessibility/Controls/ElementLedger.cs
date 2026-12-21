using System;
using System.Collections.Generic;

namespace LeAccess.Accessibility.Controls;

// A physical button or axis of one pad.
internal readonly record struct PadElement(int Joystick, int Element, bool Axis);

// One binding of a physical element in a controller map. It survives the game replacing the map object.
internal readonly record struct ElementIdentity(int Joystick, int Category, int Layout, int Element, bool Axis, int Action, int Pole)
{
    internal PadElement Physical => new(Joystick, Element, Axis);
}

internal interface IHeldElement
{
    ElementIdentity Id { get; }
    bool Enabled { get; set; }
}

// What should be off now: single elements, and every button of every pad while AllButtons is set. One controller can
// be listed as two joysticks (Steam Input), so the buttons of all pads go together.
internal sealed class HoldRequest
{
    internal readonly HashSet<PadElement> Elements = new();
    // Elements that come back as soon as they are not wanted, even while still down.
    internal readonly HashSet<PadElement> AtOnce = new();
    internal bool AllButtons { get; set; }

    internal bool IsEmpty => Elements.Count == 0 && !AllButtons;

    internal bool Wants(PadElement element) => AllButtons && !element.Axis || Elements.Contains(element);

    internal bool WaitsForRelease(PadElement element) => !AtOnce.Contains(element);
}

// The bindings held off, by identity. A held binding stays off while it is wanted or its element is physically down;
// only one this ledger switched off is ever switched on again. See reference/controls-bindings.md.
internal sealed class ElementLedger
{
    // Ours: the ledger switched it off, so releasing switches it on. Last: the object last seen for it.
    private readonly record struct Held(bool Ours, IHeldElement Last);

    private readonly Dictionary<ElementIdentity, Held> _held = new();
    private List<IHeldElement> _cache = new();

    internal int Count => _held.Count;

    // After pads, maps or the request changed: elements is every binding of the connected pads that is wanted or held.
    // A held binding not among them waits while its pad is connected. Returns how many were switched on.
    internal int Reconcile(IReadOnlyList<IHeldElement> elements, Func<PadElement, bool> wanted, Func<PadElement, bool> down,
        Func<int, bool> connected)
    {
        int restored = 0;
        // A pad that left: give its bindings back through the objects last seen.
        var lost = new List<ElementIdentity>();
        foreach (var (id, held) in _held)
        {
            if (connected(id.Joystick)) continue;
            if (held.Ours && Set(held.Last, true)) restored++;
            lost.Add(id);
        }
        foreach (var id in lost) _held.Remove(id);
        _cache = new List<IHeldElement>(elements);
        return restored + Assert(wanted, down);
    }

    // Gives every held binding back now, wanted or down. One whose map is absent goes back through the object last seen,
    // and stays tracked while its pad is connected, because its map may return as a copy that is still off.
    internal int ReleaseAll(IReadOnlyList<IHeldElement> elements, Func<int, bool> connected)
    {
        int restored = 0;
        var done = new HashSet<ElementIdentity>();
        foreach (var element in elements)
        {
            if (!_held.TryGetValue(element.Id, out var held)) continue;
            if (held.Ours && Set(element, true)) restored++;
            done.Add(element.Id);
        }
        foreach (var (id, held) in _held)
        {
            if (done.Contains(id)) continue;
            if (held.Ours && Set(held.Last, true)) restored++;
            if (!connected(id.Joystick)) done.Add(id);
        }
        foreach (var id in done) _held.Remove(id);
        _cache = new List<IHeldElement>();
        return restored;
    }

    // Every frame between changes: the game rewrites the enabled flags, so held bindings are switched off again.
    internal int Assert(Func<PadElement, bool> wanted, Func<PadElement, bool> down)
    {
        int restored = 0;
        var released = new List<ElementIdentity>();
        for (int i = _cache.Count - 1; i >= 0; i--)
        {
            var element = _cache[i];
            var id = element.Id;
            bool known = _held.TryGetValue(id, out var held);
            if (wanted(id.Physical) || known && down(id.Physical))
            {
                bool switchedOff = TryIsEnabled(element) && Set(element, false);
                _held[id] = new Held(held.Ours || switchedOff, element);
                continue;
            }
            if (known)
            {
                if (held.Ours && Set(element, true)) restored++;
                released.Add(id);
            }
            _cache.RemoveAt(i);
        }
        foreach (var id in released) _held.Remove(id);
        return restored;
    }

    private static bool TryIsEnabled(IHeldElement element)
    {
        try { return element.Enabled; }
        catch { return false; }
    }

    // A collected map object has nothing left to change.
    private static bool Set(IHeldElement element, bool enabled)
    {
        try { element.Enabled = enabled; return true; }
        catch { return false; }
    }
}
