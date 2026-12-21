using System;
using System.Collections.Generic;
using Rewired;
using static LeAccess.Accessibility.Navigation.NavigationObjectLifetime;

namespace LeAccess.Accessibility.Controls;

// The one owner of the controller map bindings the mod switches off: the mod button's while gameplay owns input, every
// pad's buttons and triggers while the layer is on, and the settings menu chord's button. See
// reference/controls-bindings.md.
internal static class ModifierHold
{
    // A trigger still pulled this far keeps its binding off.
    internal const float TriggerHeld = 0.2f;

    private sealed class Element : IHeldElement
    {
        private readonly ActionElementMap _map;
        internal Element(ActionElementMap map, ElementIdentity id) { _map = map; Id = id; }
        public ElementIdentity Id { get; }
        public bool Enabled
        {
            get => !_map.WasCollected && _map.enabled;
            set { if (!_map.WasCollected) _map.enabled = value; }
        }
    }

    // What each source asks for; replaced by its owner every frame.
    internal static readonly HashSet<PadElement> ModButtonElements = new();
    internal static readonly HashSet<PadElement> ChordElements = new();
    // Mod buttons whose game action is not freed (View): outside gameplay they come back even while still down.
    internal static readonly HashSet<PadElement> ReturnAtOnce = new();
    // The layer is on: every pad's buttons are off, and these triggers.
    internal static bool LayerOn;
    internal static readonly HashSet<PadElement> LayerTriggers = new();

    private static readonly ElementLedger Ledger = new();
    private static readonly HoldRequest Request = new();
    private static readonly Dictionary<int, Joystick> Pads = new();
    private static int _stamp, _logged;
    private static bool _rulesPending;
    private static string _failure;

    // Changes when pads, their controller maps, the game's current map or the input mode change.
    internal static int HardwareStamp(Player player)
    {
        var stamp = new HashCode();
        stamp.Add(EpochInputManager.IsControllerActive);
        var manager = ControllerManager.instance;
        var current = IsAlive(manager) ? manager._CurrentMap_k__BackingField : null;
        stamp.Add(current is null || current.WasCollected ? IntPtr.Zero : current.Pointer);
        foreach (var joystick in Joysticks(player))
        {
            stamp.Add(joystick.id);
            foreach (var map in Maps(player, joystick))
            {
                stamp.Add(map.Pointer);
                stamp.Add(map.elementMapCount);
            }
        }
        return stamp.ToHashCode();
    }

    // Once a frame, after every source has said what it wants. hardware is this frame's HardwareStamp.
    internal static void Apply(Player player, int hardware)
    {
        if (player is null) return;
        try
        {
            Request.Elements.Clear();
            Request.Elements.UnionWith(ModButtonElements);
            Request.Elements.UnionWith(ChordElements);
            Request.AtOnce.Clear();
            Request.AtOnce.UnionWith(ReturnAtOnce);
            Request.AllButtons = LayerOn;
            if (LayerOn) Request.Elements.UnionWith(LayerTriggers);
            if (_rulesPending && EpochInputManager.IsControllerActive) ApplyGameRules();
            if (Request.IsEmpty && Ledger.Count == 0) { _stamp = 0; return; }

            ReadPads(player);
            // Order-independent: the request is a set.
            int wanted = Request.AllButtons ? 1 : 0;
            foreach (var element in Request.Elements) wanted ^= element.GetHashCode();
            int stamp = HashCode.Combine(hardware, wanted, Request.Elements.Count);
            int restored;
            if (stamp != _stamp)
            {
                restored = Ledger.Reconcile(Walk(player), Request.Wants, StillDown, Pads.ContainsKey);
                _stamp = stamp;
            }
            else restored = Ledger.Assert(Request.Wants, StillDown);
            if (restored > 0)
            {
                ApplyGameRules();
                Ledger.Assert(Request.Wants, StillDown);
            }
            if (Ledger.Count == _logged) return;
            _logged = Ledger.Count;
            Plugin.Log.LogInfo($"[Controls] game bindings held off: {_logged}");
        }
        catch (Exception ex)
        {
            Report("hold", ex);
            ReleaseAll("hold error");
        }
    }

    // Gives everything back at once, held buttons included. What is still wanted is held again on the next Apply.
    internal static void ReleaseAll(string reason)
    {
        _stamp = 0;
        if (Ledger.Count == 0) return;
        int restored = 0;
        try
        {
            var player = ModMenu.ModMenuInput.CurrentPlayer();
            ReadPads(player);
            restored = Ledger.ReleaseAll(Walk(player), Pads.ContainsKey);
        }
        catch (Exception ex)
        {
            Report("release", ex);
            restored = Ledger.ReleaseAll(Array.Empty<IHeldElement>(), _ => false);
        }
        ApplyGameRules();
        _logged = Ledger.Count;
        Plugin.Log.LogInfo($"[Controls] game bindings restored ({reason}): {restored}");
    }

    // The game decides which bindings are on for the screen that is open: despite its name the call applies the rules of
    // ControllerManager.CurrentMap. It does nothing while the controller is not the active device, so it waits for that.
    private static void ApplyGameRules()
    {
        try
        {
            _rulesPending = !EpochInputManager.IsControllerActive;
            if (!_rulesPending) ControllerMapsManager.ForceUpdateDefaultActionElementMapsStatus();
        }
        catch (Exception ex) { Report("game rules", ex); }
    }

    private static void ReadPads(Player player)
    {
        Pads.Clear();
        foreach (var joystick in Joysticks(player)) Pads[joystick.id] = joystick;
    }

    private static bool StillDown(PadElement element) =>
        Request.WaitsForRelease(element) && Pads.TryGetValue(element.Joystick, out var joystick) && !joystick.WasCollected && (element.Axis
            ? Math.Abs(joystick.GetAxisById(element.Element)) > TriggerHeld
            : joystick.GetButtonById(element.Element));

    // Every button and axis binding of the connected pads; the ledger keeps the ones it wants or holds.
    private static List<IHeldElement> Walk(Player player)
    {
        var found = new List<IHeldElement>();
        foreach (var joystick in Joysticks(player))
        {
            foreach (var map in Maps(player, joystick))
            {
                var elements = map.AllMaps;
                int count = elements?.TryCast<Il2CppSystem.Collections.Generic.ICollection<ActionElementMap>>()?.Count ?? 0;
                for (int e = 0; e < count; e++)
                {
                    var item = elements[e];
                    if (item is null || item.WasCollected) continue;
                    var type = item.elementType;
                    if (type != ControllerElementType.Button && type != ControllerElementType.Axis) continue;
                    var id = new ElementIdentity(joystick.id, map.categoryId, map.layoutId, item.elementIdentifierId,
                        type == ControllerElementType.Axis, item.actionId, (int)item.axisContribution);
                    found.Add(new Element(item, id));
                }
            }
        }
        return found;
    }

    private static IEnumerable<Joystick> Joysticks(Player player)
    {
        var joysticks = player?.controllers?.Joysticks;
        var collection = joysticks?.TryCast<Il2CppSystem.Collections.Generic.ICollection<Joystick>>();
        if (collection is null || collection.WasCollected) yield break;
        for (int index = 0; index < collection.Count; index++)
        {
            var joystick = joysticks[index];
            if (joystick is not null && !joystick.WasCollected) yield return joystick;
        }
    }

    private static IEnumerable<ControllerMap> Maps(Player player, Joystick joystick)
    {
        var maps = player.controllers.maps.GetMaps(ControllerType.Joystick, joystick.id);
        int count = maps?.TryCast<Il2CppSystem.Collections.Generic.ICollection<ControllerMap>>()?.Count ?? 0;
        for (int index = 0; index < count; index++)
        {
            var map = maps[index];
            if (map is not null && !map.WasCollected) yield return map;
        }
    }

    private static void Report(string stage, Exception ex)
    {
        string failure = $"{stage}: {ex.GetType().Name}: {ex.Message}";
        if (_failure == failure) return;
        _failure = failure;
        Plugin.Log.LogWarning($"Controller binding hold unavailable ({failure})");
    }
}
