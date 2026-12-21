using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using LeAccess.Accessibility.Controls;
using Rewired;
using UnityEngine;
using static LeAccess.Accessibility.Navigation.NavigationObjectLifetime;

namespace LeAccess.Accessibility.Exploration;

// One command per frame from the mod button (held, or latched by a tap) plus a bound pad input, or from the keyboard.
// The bindings are the live ModBindings set. ModifierHold switches off the mod button's own game binding while gameplay
// owns input, and every button and both triggers of every pad while the layer is on.
internal static class ExplorationInput
{
    private sealed class Reading
    {
        internal readonly List<LayerPad> Pads = new();
        internal readonly Dictionary<int, PadFrame> Frames = new();
        internal readonly HashSet<PadElement> Triggers = new();
        internal readonly HashSet<PadElement> ModButtonElements = new();
        // Mod buttons whose game action is not freed.
        internal readonly HashSet<PadElement> UnfreedElements = new();
        internal string Signature = "";
    }

    private static ConfigEntry<bool> _scanner;
    private static ConfigEntry<bool> _modifierMenu;
    private static readonly ModifierLayer Layer = new();
    private static bool _minionLogged;
    private static string _pads;
    private static (int Maps, int Bindings, bool Latch, bool Scanner, bool Modifier) _setup;
    // Each pad's own element behind the template's L2 and R2 (-1 when unknown), by joystick id; logged when it changes.
    private static readonly Dictionary<(int, PadInput), int> TriggerElements = new();
    private static readonly HashSet<(int, PadInput)> MissingModButtons = new();
    private static string _controllerFailure, _lookupFailure, _keyboardFailure;

    internal static ModCommand Command { get; private set; }
    // The command whose bound trigger fired on a pad that cannot hold that trigger's game binding back.
    internal static ModCommand Unguarded { get; private set; }
    // The layer is on: held or latched.
    internal static bool MenuHeld { get; private set; }
    internal static bool LayerEntered { get; private set; }
    internal static bool LayerLeftCue { get; private set; }
    // The pad whose layer is latched, or -1.
    internal static int LatchedPad { get; private set; } = -1;

    internal static void Initialize(ConfigFile config)
    {
        _scanner = config.Bind("Exploration", "ControllerScanner", true,
            "Read the controller right stick as scanner commands while the mod button is held during gameplay (by default up/down change category, left/right change entry). Without the mod button the right stick stays with the game (minion commands).");
        _modifierMenu = config.Bind("Exploration", "ModifierMenu", true,
            "Hold the mod button (see [Controller bindings] ModButton) to use the controller commands: the scanner, the beacon, route tracing and the status readouts. Each command's button is set in [Controller bindings], or in the mod menu under Controls. The game button bindings are paused while the mod button is held.");
        _pads = null;
        _controllerFailure = _lookupFailure = _keyboardFailure = null;
        TriggerElements.Clear();
        MissingModButtons.Clear();
    }

    internal static void Update(bool gameplay)
    {
        Clear();
        if (_scanner is null) return;
        try
        {
            bool scanner = _scanner.Value, modifier = _modifierMenu.Value, latch = ModBindings.LatchModButton;
            var player = CurrentPlayer();
            var table = ModBindings.Set?.Current;
            var reading = Read(player, table, scanner, modifier);

            var setup = (ModifierHold.HardwareStamp(player), ModBindings.Set?.Version ?? 0, latch, scanner, modifier);
            bool padsChanged = _pads != reading.Signature, changed = _setup != setup;
            _pads = reading.Signature;
            _setup = setup;
            var layer = Layer.Step(new LayerFrame(Time.unscaledTimeAsDouble, modifier, gameplay, ModMenu.ModMenu.IsOpen,
                latch, padsChanged, changed, reading.Pads));

            var request = ModifierHold.ModButtonElements;
            request.Clear();
            if (gameplay && modifier) request.UnionWith(reading.ModButtonElements);
            ModifierHold.ReturnAtOnce.Clear();
            if (!gameplay) ModifierHold.ReturnAtOnce.UnionWith(reading.UnfreedElements);
            ModifierHold.LayerOn = layer.Active;
            ModifierHold.LayerTriggers.Clear();
            ModifierHold.LayerTriggers.UnionWith(reading.Triggers);
            ModifierHold.Apply(player, setup.Item1);

            MenuHeld = layer.Active;
            LayerEntered = layer.Entered;
            LayerLeftCue = layer.LeaveCue;
            LatchedPad = layer.Latched ? layer.Owner : -1;
            if (layer.Active) BlockMinionCommand();
            else _minionLogged = false;
            if (!gameplay) return;

            var command = KeyboardCommand();
            if (command == ModCommand.None && table != null)
            {
                var resolution = ModifierLayer.Resolve(table, layer, reading.Frames);
                command = resolution.Command;
                Unguarded = resolution.Unguarded;
            }
            Command = command;
        }
        catch (Exception ex)
        {
            Clear();
            Layer.Reset();
            ReportFailure("Exploration input", ex, ref _controllerFailure);
            ModifierHold.ReleaseAll("input error");
        }
    }

    private static void Clear()
    {
        Command = ModCommand.None;
        Unguarded = ModCommand.None;
        MenuHeld = false;
        LayerEntered = false;
        LayerLeftCue = false;
        LatchedPad = -1;
    }

    internal static void Cleanup()
    {
        Clear();
        Layer.Reset();
        ModifierHold.ReleaseAll("cleanup");
        TriggerElements.Clear();
        MissingModButtons.Clear();
    }

    private static Reading Read(Player player, CommandTable table, bool stick, bool modifier)
    {
        var reading = new Reading();
        if (!stick && !modifier) return reading;
        var joysticks = player?.controllers?.Joysticks;
        if (joysticks is null || joysticks.WasCollected) return reading;
        var collection = joysticks.TryCast<Il2CppSystem.Collections.Generic.ICollection<Joystick>>();
        if (collection is null || collection.WasCollected) return reading;
        for (int index = 0; index < collection.Count; index++)
        {
            var joystick = joysticks[index];
            if (joystick is null || joystick.WasCollected) continue;
            reading.Signature += $"{joystick.id};";
            var template = joystick.GetTemplate<IGamepadTemplate>();
            if (template is null || template.WasCollected || !modifier || table is null) continue;
            var own = PadTemplateReader.Modifier(joystick);
            HoldModButton(reading, joystick, template, own);
            var frame = new PadFrame();
            PadTemplateReader.Pressed(template, ref frame, stick);
            // The pad's own mod button never counts as a command press.
            frame.Clear(own);
            var modButton = PadTemplateReader.Button(template, own);
            bool modPressed = modButton is not null && !modButton.WasCollected && modButton.justPressed;
            int left = TriggerElement(joystick, PadInput.LeftTrigger, refresh: modPressed);
            int right = TriggerElement(joystick, PadInput.RightTrigger, refresh: modPressed);
            if (left < 0) frame.Demote(PadInput.LeftTrigger);
            if (right < 0) frame.Demote(PadInput.RightTrigger);
            var (bound, unbound) = ModifierLayer.Classify(frame, table);
            bool otherDown = PadTemplateReader.AnyOtherDown(template, own, ModifierHold.TriggerHeld);
            // A button the template does not name, such as the touchpad. A trigger starting to move can report a button too.
            if (!otherDown && !modPressed && frame.Pressed == 0 && frame.Unguarded == 0 && joystick.GetAnyButtonDown() &&
                PadTemplateReader.TriggersAtRest(template))
                unbound = true;
            reading.Pads.Add(new LayerPad(joystick.id, PadTemplateReader.Down(template, own),
                otherDown || frame.Pressed != 0 || frame.Unguarded != 0 || unbound, bound, unbound,
                PadTemplateReader.LeftStickPush(template)));
            reading.Frames[joystick.id] = frame;
            if (left >= 0) reading.Triggers.Add(new PadElement(joystick.id, left, true));
            if (right >= 0) reading.Triggers.Add(new PadElement(joystick.id, right, true));
        }
        return reading;
    }

    // Found through the template, never by action, so in-game rebinds are respected. Unknown: the game is left alone.
    private static void HoldModButton(Reading reading, Joystick joystick, IGamepadTemplate template, PadInput own)
    {
        bool frees = ModButtons.Frees(own, PadTemplateReader.IsPlayStation(joystick));
        int element = PadTemplateReader.ButtonElement(template, own);
        if (element >= 0)
            (frees ? reading.ModButtonElements : reading.UnfreedElements).Add(new PadElement(joystick.id, element, false));
        else if (MissingModButtons.Add((joystick.id, own)))
            Plugin.Log.LogWarning($"[Exploration input] {own} element unknown on pad={joystick.id}; its game action " +
                (frees ? "stays on" : "waits for the button's release after gameplay ends"));
    }

    private static Player CurrentPlayer()
    {
        var manager = EpochInputManager.instance;
        var player = IsAlive(manager) ? manager.rewiredPlayer : null;
        return player is null || player.WasCollected ? null : player;
    }

    // The pad's own element behind a trigger: looked up afresh when the mod button goes down (refresh), else the last
    // lookup for the pad. Logged per pad when it changes; a pad with none gets a warning, as that trigger cannot be held
    // back there.
    private static int TriggerElement(Joystick joystick, PadInput trigger, bool refresh)
    {
        var key = (joystick.id, trigger);
        if (!refresh && TriggerElements.TryGetValue(key, out int known)) return known;
        int element = LookUpTrigger(joystick, trigger, out string reason);
        if (TriggerElements.TryGetValue(key, out int previous) && previous == element) return element;
        TriggerElements[key] = element;
        if (element >= 0)
            Plugin.Log.LogInfo($"[Exploration input] {trigger} element pad={joystick.id} element={element}");
        else
            Plugin.Log.LogWarning($"[Exploration input] {trigger} unavailable on pad={joystick.id}: {reason}; its ability cannot be held back, so a command bound to it does nothing under the mod button there");
        return element;
    }

    private static int LookUpTrigger(Joystick joystick, PadInput trigger, out string reason)
    {
        reason = null;
        try { return PadTemplateReader.TriggerElement(joystick.GetTemplate<IGamepadTemplate>(), trigger, out reason); }
        catch (Exception ex)
        {
            ReportFailure("Exploration trigger lookup", ex, ref _lookupFailure);
            reason = $"lookup failed: {ex.GetType().Name}";
            return -1;
        }
    }

    // The game fires a minion command when the right stick leaves rest; keeping its flag down gives the stick to the scanner.
    private static void BlockMinionCommand()
    {
        var manager = EpochInputManager.instance;
        if (!IsAlive(manager)) return;
        if (manager.canControllerMinionCommand && !_minionLogged)
            Plugin.Log.LogInfo("[Exploration input] game minion command held back while the mod button is on");
        _minionLogged = manager.canControllerMinionCommand || _minionLogged;
        manager.canControllerMinionCommand = false;
    }

    private static ModCommand KeyboardCommand()
    {
        try { return ModBindings.KeyboardCommand(); }
        catch (Exception ex) { ReportFailure("Exploration keyboard", ex, ref _keyboardFailure); }
        return ModCommand.None;
    }

    private static void ReportFailure(string source, Exception exception, ref string previous)
    {
        string failure = $"{exception.GetType().Name}: {exception.Message}";
        if (previous == failure) return;
        previous = failure;
        Plugin.Log.LogWarning($"{source} unavailable: {failure}");
    }
}
