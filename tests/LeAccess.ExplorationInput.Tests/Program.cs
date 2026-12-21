using LeAccess.Accessibility.Controls;
using LeAccess.Accessibility.Exploration;

int checks = 0;
void Check(bool condition, string label) { checks++; if (!condition) throw new Exception(label); }
void Is(FlickDirection expected, float x, float y, float px, float py, string label) =>
    Check(StickFlick.Detect(x, y, px, py) == expected, $"{label}: expected {expected}, got {StickFlick.Detect(x, y, px, py)}");

Is(FlickDirection.Up, 0, 1, 0, 0, "up");
Is(FlickDirection.Down, 0, -1, 0, 0, "down");
Is(FlickDirection.Left, -1, 0, 0, 0, "left");
Is(FlickDirection.Right, 1, 0, 0, 0, "right");
Is(FlickDirection.Up, 0, 0.5f, 0, 0, "threshold is inclusive");
Is(FlickDirection.None, 0, 0.49f, 0, 0, "below threshold");
Is(FlickDirection.None, 0.2f, -0.3f, 0, 0, "drift");
Is(FlickDirection.Right, 0.9f, 0.6f, 0, 0, "horizontal dominant");
Is(FlickDirection.Down, 0.6f, -0.9f, 0, 0, "vertical dominant down");
Is(FlickDirection.Up, 0.7f, 0.7f, 0, 0, "exact diagonal prefers vertical");
Is(FlickDirection.None, 0, 1, 0, 1, "held stick does not repeat");
Is(FlickDirection.None, 1, 0, 0, 1, "rotating a held stick needs neutral");
Is(FlickDirection.None, 0, 1, 0.5f, 0, "previous at threshold is not neutral");
Is(FlickDirection.Up, 0, 1, 0.49f, 0.49f, "previous just under threshold is neutral");
Is(FlickDirection.None, float.NaN, 1, 0, 0, "NaN rejected");
Is(FlickDirection.None, 0, 1, 0, float.PositiveInfinity, "infinity rejected");

// One command per flick: simulate a frame sequence of one push, hold, release, second push.
var frames = new (float x, float y)[] { (0, 0), (0.3f, 0.1f), (0, 0.9f), (0, 1), (0.1f, 0.8f), (0, 0.2f), (0, 0), (-1, 0.1f), (-1, 0) };
float px = 0, py = 0; var fired = new List<FlickDirection>();
foreach (var (x, y) in frames)
{
    var command = StickFlick.Detect(x, y, px, py);
    if (command != FlickDirection.None) fired.Add(command);
    px = x; py = y;
}
Check(fired.Count == 2 && fired[0] == FlickDirection.Up && fired[1] == FlickDirection.Left,
    "A held push yields one command and the next flick another");

// The mod button per pad type and choice.
Check(ModButtons.For(ModifierChoice.Automatic, true) == PadInput.Back, "automatic is Create on PlayStation pads");
Check(ModButtons.For(ModifierChoice.Automatic, false) == PadInput.LeftStickPress, "automatic is L3 on other pads");
foreach (bool playStation in new[] { true, false })
{
    Check(ModButtons.For(ModifierChoice.Back, playStation) == PadInput.Back, "Back is Create or View on every pad");
    Check(ModButtons.For(ModifierChoice.LeftStickPress, playStation) == PadInput.LeftStickPress, "L3 on every pad");
    Check(ModButtons.Frees(PadInput.LeftStickPress, playStation), "L3's game action is freed");
}
Check(ModButtons.Frees(PadInput.Back, true) && !ModButtons.Frees(PadInput.Back, false), "View on another pad is never freed");

// The config text, and the option it replaced.
Check(ModButtons.Values.Select(ModButtons.Parse).SequenceEqual(new[] { ModifierChoice.Automatic, ModifierChoice.Back, ModifierChoice.LeftStickPress }),
    "the menu's values parse to the three choices");
Check(ModButtons.Parse("back") == ModifierChoice.Back && ModButtons.Parse(" leftstickpress ") == ModifierChoice.LeftStickPress, "parsing ignores case");
Check(ModButtons.Parse("junk") == ModifierChoice.Automatic && ModButtons.Parse(null) == ModifierChoice.Automatic, "junk is the default");
Check(ModButtons.Migrate(true, "default") == "default", "true migrates to default");
Check(ModButtons.Migrate(false, "default") == "Back", "false migrates to Back");
// The retired entry is removed after the first run, so a second run reads it at its default, true.
Check(ModButtons.Migrate(true, ModButtons.Migrate(false, "default")) == "Back", "a second run changes nothing");
Check(ModButtons.Migrate(false, "LeftStickPress") == "LeftStickPress", "a choice already made is kept");

// The element ledger with fakes.
{
    var connected = new HashSet<int> { 1, 2 };
    var down = new HashSet<PadElement>();
    var request = new HoldRequest();
    var ledger = new ElementLedger();
    var a = new FakeElement(1, 10); var b = new FakeElement(1, 11); var off = new FakeElement(1, 12) { Enabled = false };
    var other = new FakeElement(2, 10); var axis = new FakeElement(1, 3, axis: true);
    var all = new List<IHeldElement> { a, b, off, other, axis };
    bool StillDown(PadElement element) => request.WaitsForRelease(element) && down.Contains(element);
    int Walk() => ledger.Reconcile(all, request.Wants, StillDown, connected.Contains);
    int Tick() => ledger.Assert(request.Wants, StillDown);

    // One controller can be listed as two joysticks, so the layer holds back every pad.
    request.AllButtons = true;
    var otherTrigger = new FakeElement(2, 3, axis: true);
    all.Add(otherTrigger);
    request.Elements.Add(new PadElement(2, 3, true));
    Walk();
    Check(!a.Enabled && !b.Enabled && !other.Enabled && axis.Enabled, "every pad's buttons are held off; an axis nobody asked for is not");
    Check(!otherTrigger.Enabled, "a second pad's trigger is held off too");
    request.Elements.Clear();
    Tick();
    Check(otherTrigger.Enabled, "and comes back");
    all.Remove(otherTrigger);
    a.Enabled = true;
    Tick();
    Check(!a.Enabled, "a binding the game switched on again is switched off again");
    down.Add(new PadElement(1, 11, false));
    request.AllButtons = false;
    Check(Walk() == 2 && a.Enabled && other.Enabled && !b.Enabled && !off.Enabled, "a held button is not restored until it is up; one the ledger did not switch off stays off");
    Check(Tick() == 0 && !b.Enabled, "still down, still off");
    down.Clear();
    Check(Tick() == 1 && b.Enabled && ledger.Count == 0, "restored once up");

    // View as the mod button: held back like any button in gameplay, back at once when gameplay ends.
    request.AllButtons = true;
    down.Add(new PadElement(1, 10, false));
    down.Add(new PadElement(1, 11, false));
    Walk();
    request.AllButtons = false;
    Check(Walk() == 1 && !a.Enabled && !b.Enabled, "in gameplay an unfreed mod button waits until it is up");
    request.AtOnce.Add(new PadElement(1, 10, false));
    Check(Tick() == 1 && a.Enabled && !b.Enabled, "when gameplay ends it comes back while still down; the other buttons wait");
    Check(Tick() == 0 && a.Enabled, "and stays on");
    request.AtOnce.Clear();
    down.Clear();
    Tick();
    Check(b.Enabled && ledger.Count == 0, "the others come back once up");

    // The game replaced the map object: the binding is found again by identity.
    request.Elements.Add(new PadElement(1, 10, false));
    Walk();
    var replaced = new FakeElement(1, 10) { Enabled = false };
    all[0] = replaced;
    request.Elements.Clear();
    Check(Walk() == 1 && replaced.Enabled, "release goes to the binding with the same identity");

    // A map that is gone for a while keeps its binding waiting.
    request.Elements.Add(new PadElement(1, 11, false));
    Walk();
    all.Remove(b);
    request.Elements.Clear();
    Walk();
    Check(ledger.Count == 1 && !b.Enabled, "a binding whose map is absent waits");
    all.Add(b);
    Check(Walk() == 1 && b.Enabled && ledger.Count == 0, "and is restored when it returns");

    // A pad that leaves gets its bindings back at once, held or not.
    request.Elements.Add(new PadElement(2, 10, false));
    Walk();
    down.Add(new PadElement(2, 10, false));
    connected.Remove(2);
    all.Remove(other);
    Check(Walk() == 1 && other.Enabled && ledger.Count == 0, "pad loss releases at once");
    connected.Add(2);
    down.Clear();
    request.Elements.Clear();

    // Releasing everything while a held binding's map is absent.
    request.Elements.Add(new PadElement(1, 10, false));
    request.Elements.Add(new PadElement(1, 11, false));
    down.Add(new PadElement(1, 10, false));
    Walk();
    all.Remove(b);
    Walk();
    Check(ledger.ReleaseAll(all, connected.Contains) == 2 && replaced.Enabled && b.Enabled,
        "a release reaches a held button, and an absent map's binding through the object last seen");
    down.Clear();
    request.Elements.Clear();
    Walk();
    Check(ledger.Count == 1, "the absent binding stays tracked");
    var copy = new FakeElement(1, 11) { Enabled = false };
    all.Add(copy);
    Check(Walk() == 1 && copy.Enabled && ledger.Count == 0, "and is switched on when its map returns as a copy that is off");

    // The same, with the pad gone before the map returned.
    request.Elements.Add(new PadElement(1, 11, false));
    Walk();
    all.Remove(copy);
    Walk();
    connected.Remove(1);
    Check(Walk() == 1 && copy.Enabled && ledger.Count == 0, "pad loss also reaches a binding whose map was absent");
}

// The command table.
var table = CommandTable.Default;
var rows = new (ModCommand cmd, PadInput pad, string key, KeyMods mods)[]
{
    (ModCommand.ModMenu, PadInput.LeftShoulder, "F1", KeyMods.Ctrl),
    (ModCommand.Vitals, PadInput.FaceWest, "R", KeyMods.None),
    (ModCommand.Lock, PadInput.FaceSouth, "B", KeyMods.Ctrl),
    (ModCommand.Gold, PadInput.FaceNorth, "G", KeyMods.Ctrl),
    (ModCommand.RepeatEntry, PadInput.FaceEast, "Keypad5", KeyMods.Ctrl),
    (ModCommand.TraceLock, PadInput.RightTrigger, "Keypad0", KeyMods.Ctrl),
    (ModCommand.Minions, PadInput.RightShoulder, "M", KeyMods.Ctrl),
    (ModCommand.Status, PadInput.None, "L", KeyMods.Ctrl),
    (ModCommand.CategoryPrevious, PadInput.RightStickUp, "Keypad8", KeyMods.Ctrl),
    (ModCommand.CategoryNext, PadInput.RightStickDown, "Keypad2", KeyMods.Ctrl),
    (ModCommand.EntryPrevious, PadInput.RightStickLeft, "Keypad4", KeyMods.Ctrl),
    (ModCommand.EntryNext, PadInput.RightStickRight, "Keypad6", KeyMods.Ctrl),
};
Check(table.Bindings.Count == rows.Length, "Default has exactly the expected rows");
for (int i = 0; i < rows.Length; i++)
{
    var b = table.Bindings[i]; var r = rows[i];
    Check(b.Command == r.cmd && b.Pad == new PadChord(r.pad) && b.Key == new KeyChord(r.key, r.mods), $"Default row {i} ({r.cmd}) matches");
}
Check(table.Bindings[0].Command == ModCommand.ModMenu, "the menu chord comes first");
Check(table.For(ModCommand.Vitals).Key == new KeyChord("R", KeyMods.None), "Vitals is a bare R on the keyboard");
Check(table.For(ModCommand.None).Pad.Input == PadInput.None && table.For(ModCommand.None).Key.Key == null, "an unknown command is unbound");
Check(table.Bindings.Select(b => b.Command).Distinct().Count() == table.Bindings.Count, "no command is bound twice");
Check(table.Bindings.Where(b => b.Pad.Input != PadInput.None).Select(b => b.Pad).Distinct().Count()
    == table.Bindings.Count(b => b.Pad.Input != PadInput.None), "no duplicate pad chord");
Check(table.Bindings.Where(b => b.Key.Key != null).Select(b => b.Key).Distinct().Count()
    == table.Bindings.Count(b => b.Key.Key != null), "no duplicate key chord");
Check(ModCommands.Bindable.Length == 12 && ModCommands.Bindable.OrderBy(c => c).SequenceEqual(table.Bindings.Select(b => b.Command).OrderBy(c => c)),
    "every command is bindable once");
Check(ModCommands.Bindable[0] == ModCommand.ModMenu && ModCommands.Id(ModCommand.CategoryPrevious) == "category_previous" && ModCommands.Id(ModCommand.ModMenu) == "mod_menu",
    "ids are snake_case");

PadFrame Frame(params PadInput[] pressed) { var f = new PadFrame(); foreach (var p in pressed) f.Press(p); return f; }
ModCommand Pad(PadFrame f, bool layer = true) => table.ResolvePad(f, layer).Command;
foreach (var r in rows.Where(r => r.pad != PadInput.None))
    Check(Pad(Frame(r.pad)) == r.cmd, $"{r.pad} gives {r.cmd}");
Check(Pad(Frame()) == ModCommand.None, "no input, no command");
Check(Pad(Frame(PadInput.Back, PadInput.LeftTrigger)) == ModCommand.None, "unbound inputs give nothing");

// Precedence follows the table: the menu chord first, then Vitals > Lock > Gold > Repeat > TraceLock > Minions > flick.
var chain = new[] { PadInput.LeftShoulder, PadInput.FaceWest, PadInput.FaceSouth, PadInput.FaceNorth, PadInput.FaceEast, PadInput.RightTrigger };
var chainCommands = new[] { ModCommand.ModMenu, ModCommand.Vitals, ModCommand.Lock, ModCommand.Gold, ModCommand.RepeatEntry, ModCommand.TraceLock };
for (int i = 0; i < chain.Length; i++)
    Check(Pad(Frame(chain.Skip(i).Append(PadInput.RightShoulder).Append(PadInput.RightStickUp).ToArray())) == chainCommands[i],
        $"{chainCommands[i]} beats everything after it");
foreach (var trigger in new[] { PadInput.RightTrigger, PadInput.LeftTrigger })
{
    var custom = new CommandTable(new[] { new CommandBinding(ModCommand.Lock, new PadChord(trigger), default) });
    var unguarded = new PadFrame(); unguarded.PressUnguarded(trigger);
    Check(custom.ResolvePad(unguarded, true) == new PadResolution(ModCommand.None, ModCommand.Lock), $"an unguarded {trigger} fills Unguarded and no command");
    Check(custom.ResolvePad(unguarded, false) == default, $"an unguarded {trigger} is dropped while the layer is inactive");
    var guarded = Frame(trigger);
    Check(custom.ResolvePad(guarded, true) == new PadResolution(ModCommand.Lock, ModCommand.None), $"a guarded {trigger} gives the command");
    var demoted = Frame(trigger); demoted.Demote(trigger);
    Check(!demoted.Has(trigger) && demoted.HasUnguarded(trigger), "Demote moves a press to the unguarded set");
}
var unguardedR2 = new PadFrame(); unguardedR2.PressUnguarded(PadInput.RightTrigger);
Check(table.ResolvePad(unguardedR2, true) == new PadResolution(ModCommand.None, ModCommand.TraceLock), "the default R2 binding reports the trace lock as unguarded");
var withButton = unguardedR2; withButton.Press(PadInput.FaceSouth);
Check(table.ResolvePad(withButton, true).Command == ModCommand.Lock, "an earlier row's guarded press beats a later unguarded one");
var cleared = Frame(PadInput.Back, PadInput.FaceSouth); cleared.Clear(PadInput.Back);
Check(!cleared.Has(PadInput.Back) && cleared.Has(PadInput.FaceSouth), "Clear removes one input");
Check(Pad(Frame(PadInput.RightShoulder, PadInput.RightStickDown)) == ModCommand.Minions, "Minions beats a flick");
Check(Pad(Frame(PadInput.RightStickUp, PadInput.RightStickLeft)) == ModCommand.CategoryPrevious, "a flick resolves in table order");

// The layer gates every pad chord, the keyboard needs no layer.
foreach (var r in rows.Where(r => r.pad != PadInput.None))
    Check(Pad(Frame(r.pad), false) == ModCommand.None, $"{r.pad} is dropped while the layer is inactive");

// Keyboard: exact modifiers, table order.
ModCommand Key(string name, KeyMods held) =>
    table.ResolveKeyboard(i => table.Bindings[i].Key.Key == name, held);
foreach (var r in rows.Where(r => r.key != null))
    Check(Key(r.key, r.mods) == r.cmd, $"{BindingText.FormatKey(new KeyChord(r.key, r.mods))} gives {r.cmd}");
Check(Key("B", KeyMods.Ctrl | KeyMods.Shift) == ModCommand.None, "Ctrl+Shift+B gives nothing");
Check(Key("B", KeyMods.Ctrl | KeyMods.Alt) == ModCommand.None, "Ctrl+Alt+B gives nothing");
Check(Key("B", KeyMods.None) == ModCommand.None, "a bare B gives nothing");
Check(Key("B", KeyMods.Shift) == ModCommand.None, "Shift+B gives nothing");
Check(Key("R", KeyMods.Ctrl) == ModCommand.None && Key("R", KeyMods.Shift) == ModCommand.None, "Vitals needs a bare R");
Check(Key("F1", KeyMods.Ctrl | KeyMods.Shift) == ModCommand.None, "the menu key is exact like every chord");
Check(Key("Q", KeyMods.Ctrl) == ModCommand.None, "an unbound key gives nothing");
Check(table.ResolveKeyboard(_ => true, KeyMods.Ctrl) == ModCommand.ModMenu, "same-frame ties resolve in table order");
Check(table.ResolveKeyboard(_ => true, KeyMods.None) == ModCommand.Vitals, "no modifiers gives the bare-key command");
Check(new KeyChord("B", KeyMods.Ctrl).Matches(KeyMods.Ctrl) && !new KeyChord("B", KeyMods.Ctrl).Matches(KeyMods.Ctrl | KeyMods.Shift), "KeyChord matches exactly");

// BindingText.
foreach (PadInput input in Enum.GetValues(typeof(PadInput)))
{
    Check(BindingText.TryParsePad(BindingText.FormatPad(input), out var parsed) && parsed == input, $"{input} round-trips");
    Check(BindingText.TryParsePad(BindingText.FormatPad(input).ToUpperInvariant(), out parsed) && parsed == input, $"{input} parses case-insensitively");
}
Check(BindingText.FormatPad(PadInput.None) == "none" && BindingText.FormatPad(PadInput.RightStickUp) == "RightStickUp", "pad names are the position names");
foreach (var junk in new[] { "", " ", null, "Cross", "FaceSouth+FaceEast", "12", "default" })
    Check(!BindingText.TryParsePad(junk, out _), $"pad junk '{junk}' is rejected");
foreach (var chord in rows.Where(r => r.key != null).Select(r => new KeyChord(r.key, r.mods))
    .Concat(new[] { new KeyChord("Keypad5", KeyMods.Ctrl | KeyMods.Shift), new KeyChord("F12", KeyMods.Ctrl | KeyMods.Shift | KeyMods.Alt),
        new KeyChord("LeftArrow", KeyMods.Alt), new KeyChord(null, KeyMods.None) }))
    Check(BindingText.TryParseKey(BindingText.FormatKey(chord), out var back) && back == chord, $"{BindingText.FormatKey(chord)} round-trips");
Check(BindingText.FormatKey(new KeyChord("Keypad5", KeyMods.Alt | KeyMods.Ctrl | KeyMods.Shift)) == "Ctrl+Shift+Alt+Keypad5", "modifier order is Ctrl, Shift, Alt");
Check(BindingText.FormatKey(new KeyChord("Keypad5", KeyMods.Ctrl | KeyMods.Shift)) == "Ctrl+Shift+Keypad5", "Ctrl+Shift+Keypad5");
Check(BindingText.TryParseKey("ctrl+shift+keypad5", out var lower) && lower == new KeyChord("Keypad5", KeyMods.Ctrl | KeyMods.Shift), "key parsing is case-insensitive");
Check(BindingText.TryParseKey("b", out lower) && lower == new KeyChord("B", KeyMods.None), "a letter is upper-cased");
Check(BindingText.TryParseKey("NONE", out lower) && lower.Key == null, "none parses to an unbound chord");
foreach (var junk in new[] { "", "  ", null, "Ctrl+", "+B", "Ctrl+Ctrl+B", "Ctrl", "Foo+B", "B C", "Ctrl++B", "B-" })
    Check(!BindingText.TryParseKey(junk, out _), $"key junk '{junk}' is rejected");

// BindingSet.
(BindingSet set, MemoryStore store, List<string> log) NewSet()
{
    var store = new MemoryStore(); var log = new List<string>();
    var set = new BindingSet(store, CommandTable.Default, log.Add);
    set.Load();
    return (set, store, log);
}
PadInput PadOf(BindingSet set, ModCommand c) => set.Current.For(c).Pad.Input;
KeyChord KeyOf(BindingSet set, ModCommand c) => set.Current.For(c).Key;
{
    var (set, store, log) = NewSet();
    Check(set.Version == 1, "Load counts as a version");
    Check(PadOf(set, ModCommand.Lock) == PadInput.FaceSouth && KeyOf(set, ModCommand.Lock) == new KeyChord("B", KeyMods.Ctrl), "an empty store gives the defaults");
    var result = set.Assign(ModCommand.Lock, BindingDevice.Pad, "FaceEast");
    Check(result.Outcome == BindingOutcome.Changed && result.Displaced == ModCommand.RepeatEntry, "taking another command's button reports it displaced");
    Check(PadOf(set, ModCommand.Lock) == PadInput.FaceEast && PadOf(set, ModCommand.RepeatEntry) == PadInput.None, "the chord moves; the old holder is unbound");
    Check(store.Values[(ModCommand.RepeatEntry, BindingDevice.Pad)] == "none" && store.Values[(ModCommand.Lock, BindingDevice.Pad)] == "FaceEast", "the displaced command stores none, the capture an explicit position");
    Check(set.Version == 2, "Assign bumps the version");
    Check(set.Assign(ModCommand.Lock, BindingDevice.Pad, "FaceEast").Outcome == BindingOutcome.Unchanged && set.Version == 2, "the same chord again is unchanged");
    result = set.Assign(ModCommand.Lock, BindingDevice.Pad, "default");
    Check(result.Outcome == BindingOutcome.Changed && result.Displaced == ModCommand.None && PadOf(set, ModCommand.Lock) == PadInput.FaceSouth, "default restores the table chord");
    Check(store.Values[(ModCommand.Lock, BindingDevice.Pad)] == "default", "default is stored as the word");
    result = set.Assign(ModCommand.Gold, BindingDevice.Pad, "none");
    Check(result.Outcome == BindingOutcome.Changed && PadOf(set, ModCommand.Gold) == PadInput.None, "none clears");
    result = set.Assign(ModCommand.Gold, BindingDevice.Keyboard, "ctrl+shift+keypad9");
    Check(KeyOf(set, ModCommand.Gold) == new KeyChord("Keypad9", KeyMods.Ctrl | KeyMods.Shift) && store.Values[(ModCommand.Gold, BindingDevice.Keyboard)] == "Ctrl+Shift+Keypad9", "a key chord is stored canonically");
    result = set.Assign(ModCommand.Lock, BindingDevice.Keyboard, "Ctrl+G");
    Check(result.Displaced == ModCommand.Gold || KeyOf(set, ModCommand.Gold).Key == "Keypad9", "Gold had moved off Ctrl+G, so nobody is displaced");
    Check(set.Assign(ModCommand.Lock, BindingDevice.Keyboard, "Ctrl+Keypad9").Outcome == BindingOutcome.Changed, "a free chord binds");
    Check(set.Assign(ModCommand.Lock, BindingDevice.Pad, "Nonsense").Outcome == BindingOutcome.Refused, "a junk chord is refused");
    Check(set.Assign(ModCommand.None, BindingDevice.Pad, "FaceEast").Outcome == BindingOutcome.Refused, "no command, no binding");
    Check(set.Assign(ModCommand.Lock, BindingDevice.Pad, "Back").Outcome == BindingOutcome.Refused, "Back is never bindable");
    Check(set.Assign(ModCommand.Lock, BindingDevice.Pad, "LeftStickPress").Outcome == BindingOutcome.Refused, "L3 is not bindable while it is a pad's mod button");
    set.PadExcluded = input => PadCapture.IsExcluded(input, ModifierChoice.Back);
    Check(set.Assign(ModCommand.Lock, BindingDevice.Pad, "LeftStickPress").Outcome == BindingOutcome.Changed, "L3 is bindable when Back is the mod button everywhere");
    Check(set.Assign(ModCommand.Lock, BindingDevice.Pad, "Back").Outcome == BindingOutcome.Refused, "Back stays excluded");
}
{
    // The way into the menu from the keyboard.
    var (set, store, _) = NewSet();
    Check(set.Assign(ModCommand.ModMenu, BindingDevice.Keyboard, "none").Outcome == BindingOutcome.Refused, "the keyboard menu shortcut cannot be cleared");
    Check(set.Assign(ModCommand.Lock, BindingDevice.Keyboard, "Ctrl+F1").Outcome == BindingOutcome.Refused && KeyOf(set, ModCommand.ModMenu).Key == "F1", "another command cannot take it");
    Check(set.Assign(ModCommand.ModMenu, BindingDevice.Keyboard, "Ctrl+F2").Outcome == BindingOutcome.Changed && KeyOf(set, ModCommand.ModMenu).Key == "F2", "it can change");
    Check(set.Assign(ModCommand.ModMenu, BindingDevice.Pad, "none").Outcome == BindingOutcome.Changed && PadOf(set, ModCommand.ModMenu) == PadInput.None, "the pad shortcut can be none");
    Check(set.Assign(ModCommand.ModMenu, BindingDevice.Keyboard, "default").Outcome == BindingOutcome.Changed && KeyOf(set, ModCommand.ModMenu).Key == "F1", "and back to default");
    var result = set.Assign(ModCommand.Lock, BindingDevice.Keyboard, "Ctrl+G");
    Check(result.Displaced == ModCommand.Gold && KeyOf(set, ModCommand.Gold).Key == null, "keyboard chords displace too");
}
{
    // Load: hand-edited values.
    var store = new MemoryStore(); var log = new List<string>();
    store.Values[(ModCommand.ModMenu, BindingDevice.Keyboard)] = "none";
    store.Values[(ModCommand.Lock, BindingDevice.Pad)] = "garbage";
    store.Values[(ModCommand.Gold, BindingDevice.Pad)] = "FaceSouth";
    store.Values[(ModCommand.Minions, BindingDevice.Pad)] = "Back";
    store.Values[(ModCommand.Status, BindingDevice.Keyboard)] = "Ctrl+B";
    store.Values[(ModCommand.Vitals, BindingDevice.Pad)] = "RightStickUp";
    var set = new BindingSet(store, CommandTable.Default, log.Add);
    set.Load(); set.Load();
    Check(KeyOf(set, ModCommand.ModMenu) == new KeyChord("F1", KeyMods.Ctrl), "a keyboard menu shortcut of none loads as the default");
    Check(PadOf(set, ModCommand.Gold) == PadInput.FaceSouth && PadOf(set, ModCommand.Lock) == PadInput.None, "an explicit chord beats a default-derived one, and the loser is unbound");
    Check(PadOf(set, ModCommand.Minions) == PadInput.None, "a stored excluded input loads as unbound");
    Check(KeyOf(set, ModCommand.Status) == new KeyChord("B", KeyMods.Ctrl) && KeyOf(set, ModCommand.Lock).Key == null, "an explicit key beats the default holder");
    Check(PadOf(set, ModCommand.Vitals) == PadInput.RightStickUp && PadOf(set, ModCommand.CategoryPrevious) == PadInput.None, "explicit beats default-derived in either order");
    Check(store.Values[(ModCommand.Lock, BindingDevice.Pad)] == "garbage" && store.Values[(ModCommand.ModMenu, BindingDevice.Keyboard)] == "none", "load never writes back");
    Check(log.Count(line => line.Contains("garbage")) == 1, "a bad value is logged once across loads");
    Check(set.Version == 2, "each Load bumps the version");
    // Explicit pair clashes: table order decides.
    var tie = new MemoryStore();
    tie.Values[(ModCommand.Gold, BindingDevice.Pad)] = "FaceEast"; tie.Values[(ModCommand.Lock, BindingDevice.Pad)] = "FaceEast";
    var tieSet = new BindingSet(tie, CommandTable.Default, _ => { }); tieSet.Load();
    Check(PadOf(tieSet, ModCommand.Lock) == PadInput.FaceEast && PadOf(tieSet, ModCommand.Gold) == PadInput.None, "two explicit holders: the first in table order keeps it");
}
{
    // Migration.
    var (set, store, _) = NewSet();
    LegacyBindings.Migrate(set, "R", true, "F1", true);
    Check(store.Values.Count == 0, "all-default legacy values change nothing");
    LegacyBindings.Migrate(set, "X", false, "F5", false);
    Check(KeyOf(set, ModCommand.Vitals) == new KeyChord("X", KeyMods.None) && PadOf(set, ModCommand.Vitals) == PadInput.None, "ReportKey and ReportWithControllerView carry over");
    Check(KeyOf(set, ModCommand.ModMenu) == new KeyChord("F5", KeyMods.Ctrl) && PadOf(set, ModCommand.ModMenu) == PadInput.None, "OpenKey and ControllerShortcut carry over");
    var (none, _, noneLog) = NewSet();
    LegacyBindings.Migrate(none, "None", true, "None", true);
    Check(KeyOf(none, ModCommand.Vitals).Key == null, "a ReportKey of None unbinds the vitals key");
    Check(KeyOf(none, ModCommand.ModMenu) == new KeyChord("F1", KeyMods.Ctrl) && noneLog.Any(l => l.Contains("cannot be cleared")), "an OpenKey of None keeps the default and says why");
    var (kept, keptStore, _) = NewSet();
    keptStore.Values[(ModCommand.Vitals, BindingDevice.Keyboard)] = "Ctrl+V";
    keptStore.Values[(ModCommand.Vitals, BindingDevice.Pad)] = "FaceEast";
    keptStore.Values[(ModCommand.ModMenu, BindingDevice.Keyboard)] = "Ctrl+F9";
    keptStore.Values[(ModCommand.ModMenu, BindingDevice.Pad)] = "RightShoulder";
    kept.Load();
    LegacyBindings.Migrate(kept, "X", false, "F5", false);
    Check(keptStore.Values[(ModCommand.Vitals, BindingDevice.Keyboard)] == "Ctrl+V" && keptStore.Values[(ModCommand.Vitals, BindingDevice.Pad)] == "FaceEast" &&
        keptStore.Values[(ModCommand.ModMenu, BindingDevice.Keyboard)] == "Ctrl+F9" && keptStore.Values[(ModCommand.ModMenu, BindingDevice.Pad)] == "RightShoulder",
        "a value the player already set is never overwritten");
}

// PadCapture.
var choices = new[] { ModifierChoice.Automatic, ModifierChoice.Back, ModifierChoice.LeftStickPress };
foreach (var choice in choices)
{
    Check(PadCapture.Decide(Frame(), choice) == (CaptureStep.Wait, PadInput.None), "nothing pressed waits");
    Check(PadCapture.Decide(Frame(PadInput.Back), choice).Step == CaptureStep.Cancel, "Back (Create) always cancels");
    Check(PadCapture.Decide(Frame(PadInput.Back, PadInput.FaceSouth), choice).Step == CaptureStep.Cancel, "a mod button beats a bindable press");
    Check(PadCapture.IsExcluded(PadInput.Back, choice), "Back is never bindable");
    foreach (var input in new[] { PadInput.FaceSouth, PadInput.FaceEast, PadInput.FaceWest, PadInput.FaceNorth, PadInput.LeftShoulder, PadInput.RightShoulder,
        PadInput.LeftTrigger, PadInput.RightTrigger, PadInput.DPadUp, PadInput.DPadDown, PadInput.DPadLeft, PadInput.DPadRight, PadInput.RightStickUp,
        PadInput.RightStickDown, PadInput.RightStickLeft, PadInput.RightStickRight, PadInput.RightStickPress, PadInput.Start })
        Check(PadCapture.Decide(Frame(input), choice) == (CaptureStep.Bind, input), $"{input} binds");
}
Check(PadCapture.Decide(Frame(PadInput.LeftStickPress), ModifierChoice.Automatic).Step == CaptureStep.Cancel &&
    PadCapture.Decide(Frame(PadInput.LeftStickPress), ModifierChoice.LeftStickPress).Step == CaptureStep.Cancel, "L3 cancels while it is a mod button");
Check(PadCapture.Decide(Frame(PadInput.LeftStickPress), ModifierChoice.Back) == (CaptureStep.Bind, PadInput.LeftStickPress), "L3 binds when Back is the mod button everywhere");
Check(PadCapture.IsExcluded(PadInput.LeftStickPress, ModifierChoice.Automatic) && PadCapture.IsExcluded(PadInput.LeftStickPress, ModifierChoice.LeftStickPress)
    && !PadCapture.IsExcluded(PadInput.LeftStickPress, ModifierChoice.Back), "L3 exclusion per choice");
var order = new[] { PadInput.FaceSouth, PadInput.FaceEast, PadInput.FaceWest, PadInput.FaceNorth, PadInput.LeftShoulder, PadInput.RightShoulder, PadInput.LeftTrigger, PadInput.RightTrigger,
    PadInput.DPadUp, PadInput.DPadDown, PadInput.DPadLeft, PadInput.DPadRight, PadInput.RightStickUp, PadInput.RightStickDown, PadInput.RightStickLeft, PadInput.RightStickRight,
    PadInput.RightStickPress, PadInput.LeftStickPress, PadInput.Start };
for (int i = 0; i < order.Length; i++)
    Check(PadCapture.Decide(Frame(order.Skip(i).ToArray()), ModifierChoice.Back) == (CaptureStep.Bind, order[i]), $"{order[i]} wins over everything after it");

// R2: the trace lock.
const GuidanceMode B = GuidanceMode.Beacon, T = GuidanceMode.Trace;
Check(TraceGuide.Decide(null, null, B) == TraceAction.Empty, "R2 with nothing selected and no lock is empty");
Check(TraceGuide.Decide(null, "a", T) == TraceAction.Empty && TraceGuide.Decide(null, "a", B) == TraceAction.Empty, "R2 with nothing selected is empty even when locked");
Check(TraceGuide.Decide("a", null, B) == TraceAction.Start, "R2 on an entry with no lock starts");
Check(TraceGuide.Decide("a", "b", B) == TraceAction.Retarget && TraceGuide.Decide("a", "b", T) == TraceAction.Retarget, "R2 on another entry retargets in either mode");
Check(TraceGuide.Decide("a", "a", B) == TraceAction.SwitchToTrace, "R2 on the beacon-mode lock switches to trace");
Check(TraceGuide.Decide("a", "a", T) == TraceAction.Cancel, "R2 on the trace-mode lock cancels");
// Circle: the stretch while trace speech is active, else the entry.
Check(TraceGuide.Repeat(false, T, true) == RepeatChoice.Entry, "Circle without a lock repeats the entry");
Check(TraceGuide.Repeat(true, T, false) == RepeatChoice.Stretch, "Circle in trace mode repeats the stretch");
Check(TraceGuide.Repeat(true, B, true) == RepeatChoice.Stretch, "Circle in beacon mode with TraceBeaconGuidance repeats the stretch");
Check(TraceGuide.Repeat(true, B, false) == RepeatChoice.Entry, "Circle in beacon mode without tracing repeats the entry");

// A stored L3 binding follows the mod button choice without being erased.
{
    var onL3 = new MemoryStore();
    onL3.Values[(ModCommand.ModMenu, BindingDevice.Pad)] = "LeftStickPress";
    var choice = ModifierChoice.Back;
    var bound = new BindingSet(onL3, CommandTable.Default, _ => { });
    bound.PadExcluded = input => PadCapture.IsExcluded(input, choice);
    bound.Load();
    Check(bound.Current.For(ModCommand.ModMenu).Pad.Input == PadInput.LeftStickPress, "L3 binds when the choice is Back");
    choice = ModifierChoice.Automatic;
    bound.Load();
    Check(bound.Current.For(ModCommand.ModMenu).Pad.Input == PadInput.None && onL3.Values[(ModCommand.ModMenu, BindingDevice.Pad)] == "LeftStickPress",
        "another choice unbinds it and keeps the stored text");
    choice = ModifierChoice.Back;
    bound.Load();
    Check(bound.Current.For(ModCommand.ModMenu).Pad.Input == PadInput.LeftStickPress, "and it returns");
}

// What counts as a bound or unbound press for the latch.
{
    var table2 = CommandTable.Default;
    Check(ModifierLayer.Classify(Frame(PadInput.FaceSouth), table2) == (true, false), "a bound button");
    Check(ModifierLayer.Classify(Frame(PadInput.Start), table2) == (false, true), "an unbound button");
    Check(ModifierLayer.Classify(Frame(PadInput.LeftTrigger), table2) == (false, true), "an unbound trigger");
    Check(ModifierLayer.Classify(Frame(PadInput.RightStickUp), table2) == (true, false), "a bound flick");
    var bare = new CommandTable(Array.Empty<CommandBinding>());
    Check(ModifierLayer.Classify(Frame(PadInput.RightStickUp), bare) == (false, false), "an unbound flick is not a button");
    var unguarded = new PadFrame(); unguarded.PressUnguarded(PadInput.RightTrigger);
    Check(ModifierLayer.Classify(unguarded, table2) == (false, true), "a trigger that cannot be held back counts as unbound");
}

// The layer: held, latched by a tap, dropped on every doubt.
{
    var layer = new ModifierLayer();
    LayerPad Up(int id = 1) => new(id, false, false, false, false, 0);
    LayerPad Down(int id = 1) => new(id, true, false, false, false, 0);
    LayerState At(double now, params LayerPad[] pads) => layer.Step(new LayerFrame(now, true, true, false, true, false, false, pads));
    void Fresh() { layer = new ModifierLayer(); At(0, Up()); }
    LayerState Tap(double at = 1, double length = 0.1) { At(at, Down()); return At(at + length, Up()); }

    Fresh();
    var state = At(1, Down());
    Check(state.Active && state.Entered && state.Owner == 1 && !state.Latched, "the layer is on from the press");
    state = At(1.1, Up());
    Check(state.Active && state.Latched && !state.Left, "a tap latches");
    Fresh();
    state = Tap(length: 0.31);
    Check(!state.Active && state.Left && state.LeaveCue, "0.31 seconds is a hold, not a tap");
    Fresh();
    Check(Tap(length: 0.29).Latched, "just under 0.3 seconds latches");
    Fresh();
    At(1, Down()); At(1.05, Down() with { BoundPressed = true, OtherDown = true });
    Check(!At(1.1, Up()).Active, "a tap with a chord does not latch");
    Fresh();
    At(1, Down() with { OtherDown = true });
    Check(!At(1.1, Up()).Active, "a tap while another button is down does not latch");
    Fresh();
    At(1, Down()); At(1.05, Down() with { Stick = 0.3f });
    Check(!At(1.1, Up()).Active, "a tap while moving does not latch");
    Fresh();
    At(1, Down() with { Stick = 0.8f });
    Check(!At(1.1, Up()).Active, "nor one that began while moving");
    Fresh();
    LayerState Off(double now, params LayerPad[] pads) => layer.Step(new LayerFrame(now, true, true, false, false, false, false, pads));
    Off(1, Down());
    state = Off(1.1, Up());
    Check(!state.Active && state.Left && !state.LeaveCue, "with the latch off a tap never latches, and leaving makes no sound");

    // From latched.
    Fresh(); Tap();
    state = At(2, Down());
    Check(state.Active && !state.Entered && !state.Latched, "pressing again keeps the layer on while held");
    state = At(2.1, Up());
    Check(!state.Active && state.Left && state.LeaveCue, "the second tap drops the latch");
    Fresh(); Tap();
    At(2, Down());
    Check(At(8, Down() with { BoundPressed = true, Stick = 1 }).Active, "while held again it behaves as held");
    Check(!At(8.1, Up()).Active, "hold and chord from latched drops on release");

    Fresh(); Tap();
    Check(At(5.9, Up() with { BoundPressed = true }).Latched, "a bound command keeps the latch");
    Check(At(10.8, Up()).Latched, "and extends it");
    Check(!At(10.9, Up()).Active, "5 seconds after the last command it drops");
    Fresh(); Tap();
    Check(At(6.05, Up()).Latched, "still latched before 5 seconds");
    Check(!At(6.1, Up()).Active, "5 seconds after entry it drops");
    Fresh(); Tap();
    state = At(2, Up() with { UnboundPressed = true, OtherDown = true });
    Check(!state.Active && state.LeaveCue, "an unbound button drops it");
    Fresh(); Tap();
    Check(At(2, Up() with { Stick = 0.29f, OtherDown = true }).Latched && !At(2.1, Up() with { Stick = 0.3f }).Active, "the left stick drops it at 0.3");

    // A command on a trigger that cannot be held back: the latch drops and the command is still named, once.
    {
        var trigger = new PadFrame(); trigger.PressUnguarded(PadInput.RightTrigger);
        var pulled = new Dictionary<int, PadFrame> { [1] = trigger };
        var quiet = new Dictionary<int, PadFrame> { [1] = new PadFrame() };
        var (isBound, isUnbound) = ModifierLayer.Classify(trigger, CommandTable.Default);
        Fresh(); Tap();
        state = At(2, Up() with { BoundPressed = isBound, UnboundPressed = isUnbound, OtherDown = true });
        Check(!state.Active && state.LeaveCue, "a command on a trigger that cannot be held back drops the latch");
        Check(ModifierLayer.Resolve(CommandTable.Default, state, pulled) == new PadResolution(ModCommand.None, ModCommand.TraceLock),
            "and is named as unavailable, not run");
        Check(ModifierLayer.Resolve(CommandTable.Default, At(2.01, Up()), quiet) == default &&
            ModifierLayer.Resolve(CommandTable.Default, At(2.02, Up()), pulled) == default, "only in the frame it dropped");
        Fresh(); Tap();
        state = At(2, Up() with { UnboundPressed = true });
        var guarded = new Dictionary<int, PadFrame> { [1] = Frame(PadInput.FaceSouth) };
        Check(ModifierLayer.Resolve(CommandTable.Default, state, guarded) == default, "a press that ends the latch runs no command");
        Fresh();
        Check(ModifierLayer.Resolve(CommandTable.Default, At(1, Down()), guarded).Command == ModCommand.Lock, "a held layer resolves commands");
        Fresh();
        Check(ModifierLayer.Resolve(CommandTable.Default, At(1, Up()), pulled) == default, "no layer, no command");
    }

    // Each forced drop, then the mod button must come up before it counts again.
    var normal = new LayerFrame(2, true, true, false, true, false, false, new[] { Up() });
    var forced = new (string Name, LayerFrame Frame)[]
    {
        ("gameplay ending", normal with { Gameplay = false }),
        ("the mod menu opening", normal with { MenuOpen = true }),
        ("a pad change", normal with { PadsChanged = true }),
        ("a map, binding or setting change", normal with { Changed = true }),
        ("the latch switched off", normal with { LatchOn = false }),
        ("the modifier menu switched off", normal with { Enabled = false }),
        ("the owner pad gone", normal with { Pads = Array.Empty<LayerPad>() }),
    };
    foreach (var (name, frame) in forced)
    {
        Fresh(); Tap();
        var dropped = layer.Step(frame);
        Check(!dropped.Active && dropped.Left && dropped.LeaveCue, $"{name} drops the latch");
        Fresh(); Tap();
        var held = frame.Pads.Count == 0 ? frame : frame with { Pads = new[] { Down() } };
        Check(!layer.Step(held).Active, $"{name} drops it with the mod button down");
        if (frame.Pads.Count != 0) Check(!At(2.1, Down()).Active, $"after {name} a button still down does not count");
        At(2.2, Up());
        Check(At(2.3, Down()).Entered, $"after {name} a fresh press counts");
    }
    Fresh(); Tap(); layer.Reset();
    Check(!At(2, Up()).Active, "an error drops it");
    Fresh(); At(1, Down()); layer.Reset();
    Check(!At(1.1, Down()).Active, "after an error the button must come up first");

    Fresh();
    At(1, Down());
    state = layer.Step(new LayerFrame(1.1, true, true, true, true, false, false, new[] { Down() }));
    Check(state.Active, "a held layer stays on over the mod menu");
    Check(!layer.Step(new LayerFrame(1.2, true, true, true, true, false, false, new[] { Up() })).Active, "but does not latch there");
    Fresh();
    At(1, Down());
    Check(At(1.1, Down()).Active && layer.Step(new LayerFrame(1.2, true, false, false, true, false, false, new[] { Down() })).Left,
        "leaving gameplay ends a held layer");
    Check(!At(1.3, Down()).Active, "and it stays off while the button stays down");

    // A second pad is ignored.
    Fresh();
    At(1, Down(1), Up(2));
    Check(At(1.05, Down(1), Down(2)).Owner == 1, "the pad that went down first owns the layer");
    At(1.1, Up(1), Down(2));
    state = At(1.5, Up(1), Down(2) with { UnboundPressed = true, BoundPressed = true, Stick = 1 });
    Check(state.Latched && state.Owner == 1, "another pad's buttons and stick do not touch the latch");
    At(1.6, Up(1), Up(2));
    Check(At(1.7, Up(1), Down(2)).Latched, "another pad's mod button does not end it");
    Check(At(6.2, Up(1), Down(2) with { BoundPressed = true }).Active == false, "nor extend it");
}

Console.WriteLine($"Exploration input tests passed: {checks} checks.");

sealed class FakeElement : IHeldElement
{
    internal FakeElement(int joystick, int element, bool axis = false) => Id = new ElementIdentity(joystick, 0, 0, element, axis, element, 0);
    public ElementIdentity Id { get; }
    public bool Enabled { get; set; } = true;
}

sealed class MemoryStore : IBindingStore
{
    internal readonly Dictionary<(ModCommand, BindingDevice), string> Values = new();
    public string Read(ModCommand command, BindingDevice device) => Values.GetValueOrDefault((command, device));
    public void Write(ModCommand command, BindingDevice device, string text) => Values[(command, device)] = text;
}
