# Controls bindings

Stage 2 of the input redesign (issue 16). Every mod command, the settings menu chord and the vitals key included, can be
rebound on the controller and on the keyboard, cleared, or reset to its default. Stage 1 moved the chords into one
command table; stage 3 will redesign the keyboard defaults. The defaults here are unchanged from stage 1 except two:
the vitals key is a bare R (as before, now in the table) and the settings menu chord is the first row.

## Where it lives

- Pure files, no Unity, Rewired or BepInEx types (`LeAccess/Accessibility/Controls/`, namespace
  `LeAccess.Accessibility.Controls`; not `Input`, which would shadow `UnityEngine.Input`): `CommandBindings`
  (`ModCommand`, `PadInput`, `PadFrame`, `CommandTable.Default`, `ResolvePad` giving a `PadResolution`), `ModCommands`
  (`Bindable` page order, `Id` snake_case), `BindingText` (config grammar), `BindingSet` (store, load, assign,
  `LegacyBindings.Migrate`), `PadCapture` (which input a capture takes), `ChordNames` (speech names).
- Unity and BepInEx side: `ModBindings` (config entries, the live `ModBindings.Set`, parsed key codes) and
  `PadTemplateReader` (reads a pad's inputs, own mod button, trigger and button element ids).
- Menu side: `ModMenu/BindingItem.cs` (`BindingItem`, `ControlsPages`); capture state lives in `ModMenu`.

## Config

`LeAccess.cfg` has `[Controller bindings]` and `[Keyboard bindings]`, one string per command named by the enum
(`ModMenu`, `Vitals`, `Lock`, `Gold`, `RepeatEntry`, `TraceLock`, `Minions`, `Status`, `CategoryPrevious`,
`CategoryNext`, `EntryPrevious`, `EntryNext`). A value is `default`, `none`, a pad position (`FaceSouth`,
`RightStickUp`, ...; names by position, not vendor label) or a key chord (`Ctrl+B`, `R`, `Ctrl+Shift+Keypad5`; Unity
`KeyCode` names, modifiers Ctrl, Shift, Alt in that order, matched exactly). Parsing is case-insensitive. Capturing
always writes the explicit chord; Triangle writes `default`, so entries left alone follow future default changes.

Bad values are fixed at load only and never written back: an unparsable value counts as default and is logged once; a
pad value naming an excluded input (below) counts as unbound and is logged once; two commands on one device with the
same chord resolve explicit over default-derived, then table order, and the loser is unbound at run time (logged). The
keyboard `ModMenu` entry that ends up none is reset to its default.

## Rules

- Assigning a chord that another command holds on the same device moves it: the previous holder gets `none` and the
  item speaks `controls.moved`.
- The menu's last way in: the keyboard `ModMenu` binding can be changed but never cleared to none, and no other
  command can take its chord (`BindingOutcome.Refused`, speech `controls.refused_last`). The controller one may be none.
- Pad inputs that are the mod button on some pad cannot be bound, whichever pad is being captured: Back never, L3
  (`LeftStickPress`) unless `ModButton` is `Back`. Pressing one during capture cancels, as the mod button does. This
  keeps a binding from ever sitting on the pad's own modifier (`PadCapture.IsExcluded`). Start is allowed; R3 is allowed
  though no default uses it.
- The settings menu chord uses the same modifier as every other chord: the pad's mod button, held or latched.
- Changing `ModButton` applies at once: `ModBindings` re-resolves the bindings on `SettingChanged`, so a stored L3
  binding goes inactive (without being erased) when L3 becomes a mod button and returns when it stops being one.
- After a capture ends (bound, cancelled or timed out) the menu ignores its commands until the keys and pad inputs it
  reads are released, for at most two seconds (`MenuReleaseGate`), so the bound D-pad direction or arrow does not move
  the cursor and cut off the confirmation.
- A pad's own mod button is never reported as a command press (`ExplorationInput` clears it from the frame).
- Right-stick directions need `Exploration/ControllerScanner` on, as the scanner did.
- While the mod button's layer is on, the game's own buttons are held back on every connected pad: every button element
  and both trigger axes. One controller can be listed as two joysticks (Steam Input), and the second would still cast.
  A trigger whose element the template does not give cannot be held back; a command on it says `controls.unavailable`
  with its label instead of running, once per press, also when that press drops the latch
  (`ModifierLayer.Resolve`), with one warning per pad in the log.
- The settings menu chord's button is also held back while a mod button is down, even outside gameplay
  (`MenuChordGuard`); a right-stick direction there cannot be held back.

## The mod button

`[Controller bindings] ModButton` is `default` (Create on PlayStation pads, L3 on the others), `Back` (Create or View on
every pad) or `LeftStickPress` (L3 on every pad); unreadable text counts as `default`. `LatchModButton` is off by
default. Both apply live. The Controller page starts with `Exploration/ModifierMenu` ("Controller commands"), then
these two. The retired `Exploration/LeftStickOnOtherPads` migrates once:
true keeps `default`, false writes `Back` unless a choice was already made (`ModButtons`, `ModBindings`).

### Freeing its game action

`ModifierHold` is the one place that switches controller map bindings off. While gameplay owns input and
`Exploration/ModifierMenu` is on, every binding of each pad's mod button element is off before any press. The element
comes from the template button's source, never from an action id, so in-game rebinds are respected; an unknown element
is left alone and logged once. View on a pad other than PlayStation is never freed: it is the only way to the game's
controller menu wheel. The layer still holds it back like every other button, but when gameplay ends it comes back at
once, even while still down (`HoldRequest.AtOnce`). In game menus the mod button keeps its normal job.

- `ControllerMapsManager.SetRewiredMap` rewrites `ActionElementMap.enabled` at every controller map change, so held
  bindings are switched off again every frame, and the maps are walked afresh when pads, maps, the game's current map,
  `IsControllerActive` or the request change.
- A binding is released once its element is physically up, found again by identity (pad, category, layout, element,
  axis, action, pole) because the game replaces map objects. Errors, cleanup, quitting and pad loss release at once. A
  binding whose map is absent then goes back through the object last seen, and stays tracked while its pad is connected
  in case the map returns as a copy that is still off.
- After a release `ControllerMapsManager.ForceUpdateDefaultActionElementMapsStatus` puts the game's own rules back.
  Verified by disassembly (build 27123061): despite its name it calls
  `SetRewiredMap(ControllerManager.CurrentMap)`, so it applies the rules of whatever map is current, a panel's included,
  and is right to call whichever map that is. `SetRewiredMap` picks the rules by the map's `InputBypass` and writes only
  one Rewired map of `EpochInputManager.ActiveController` (its name was not decoded); another pad's bindings come back as
  they were when switched off. The call does nothing while `IsControllerActive` is false, and `SetMap` does nothing when the map has not
  changed, so `ModifierHold` repeats the call once the controller is active again.
- Rewired saves `enabled` with the joystick maps, so `HeldBindingSavePatch` releases everything before
  `UserDataStore_PlayerPrefs.OnControllerPreDisconnect`. Verified in the installed game data: the
  `Rewired Input Manager` object in `PermaLoad.bundle` carries that store, enabled, with the key `RewiredSaveData`, and
  the game's registry preferences hold a `RewiredSaveData` value. Verified by disassembly: that method saves the pad's
  data when a joystick disconnects. `UserDataStore_KeyValue` and `UserDataStore_File` are in `LE.dll` too, but that
  object does not carry them, so they are not patched. Unverified live: a disconnect with a binding held off.

### Hold and latch

`ModifierLayer` (pure) decides whether the layer is on. A held layer is what it always was. The pad whose mod button
went down first owns it: only its buttons form chords, while every pad's buttons are held back.

- With the latch on, releasing within 0.3 s, with no other input on that pad and the left stick under 0.3, latches.
- A latched layer behaves as held. It drops 5 s after entry or the last bound pad command (keyboard commands do not
  count), on release of the next mod button press (chords work during it), when the left stick reaches 0.3, on a button
  or trigger with no command (a button the template does not name included), and on leaving gameplay, the mod menu
  opening, a pad, map, binding or setting change, or an error. After any drop the mod button must come up before it
  counts again, and each held-back button stays off until it is up.
- The layer starting plays the mod button click; ending plays it an octave lower when the latch is on or was latched.
  The clicks have their own output (`BeaconAudio.Click`), never below 50 percent of the beacon volume scale, so pings,
  `Exploration/Enabled` off and beacon volume 0 do not silence them; the master volume still applies.

Unverified live: whether clicking L3 tilts the stick past 0.3 and blocks the latch (`ModifierLayer.StickLimit`), and
the login and landing screens, which read the pad through Unity's own input, so a mod button press can act there.

## Capture

Cross (or Enter, Space) on a binding says `controls.press_button` or `controls.press_key` and waits up to 5 seconds.
Pad capture takes the first pressed input in the order face buttons (south, east, west, north), L1, R1, L2, R2, D-pad,
right-stick directions, R3, L3, Start, Back; it sweeps every pad's template inside the menu's own path while the game's
maps are off (templates read hardware regardless of maps, see [mod-menu.md](mod-menu.md)). Key capture takes any key
below the mouse buttons with the held Ctrl, Shift and Alt, except Escape, the modifier keys, Insert and CapsLock.
Escape, a mod button press or the timeout cancels (`menu.capture_cancelled`). While capturing, the open/close chord is
ignored. Square or P clears, Triangle or Delete restores the default.

## Speech

A binding item reads the command label and its chord or "unbound". Pad names follow the first connected pad's family:
PlayStation (Cross, L1, Create, Options, L3) or Xbox (A, Left Shoulder, View, Menu, Left Stick Button); no pad means
PlayStation names. Keys read as "Ctrl + Numpad 5" (`controls.key.*`). Speech elsewhere that used to name fixed buttons
(`exploration.scanner.no_selection`, the beacon trace guidance description) is worded neutrally.

## Migration

The old `[Vitals] ReportKey` and `ReportWithControllerView` and `[Mod menu] ControllerShortcut` and `OpenKey` options
are bound once, copied into the new entries only where those are still `default` (a ReportKey other than R becomes the
keyboard Vitals key, None means none; an OpenKey other than F1 becomes Ctrl plus that key, and None keeps the default
because the keyboard menu key cannot be none; a false controller flag makes that pad binding none), then removed from
the file (`ModBindings.Migrate`; they remain in `ModMenuCatalog.Retired` for the catalog audit).

## Tests

`tests/LeAccess.ExplorationInput.Tests` (table, resolution, text grammar, `BindingSet`, migration, `PadCapture`,
`ModButtons`, `ModifierLayer`, `ElementLedger`),
`tests/LeAccess.ModMenu.Tests` (pages, item speech, capture replies, text keys), `tests/LeAccess.VitalsInput.Tests`.
Unverified live: pad capture on each pad family, trigger bindings on a pad without a trigger element, and the chord guard
on a trigger.
