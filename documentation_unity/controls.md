# Controls and key bindings

The original game has fixed keys and assumes a mouse. This project reads every device through one
manager, keeps one table of **actions** and the key each is bound to, lets the player change the keys,
and decides in one place which part of the interface a key press belongs to.

## Contents

- [Devices](#devices)
- [Ground item labels](#ground-item-labels)
- [Actions and default keys](#actions-and-default-keys)
- [Changing a key](#changing-a-key)
- [Who gets a key press](#who-gets-a-key-press)
- [Adding an action](#adding-an-action)
- [Keys that are not in the table yet](#keys-that-are-not-in-the-table-yet)
- [Code map](#code-map)

## Devices

`GameInput` asks each device source for input once per frame and combines the results.
The sources cover mouse and keyboard, touch screens and the left gamepad trigger.

### Ground item labels

Hold **Alt** or the **left trigger (LT/L2)** to see names above items on the ground.
Release both to hide them. A pile shows each item separately. The labels let clicks
pass through, so click the item or pile itself to pick it up or open it.

The feature starts enabled. **Options → Ground item labels (Alt, LT)** saves the
choice with the character. Alt retains its combat targeting behavior. The trigger
only shows labels.

### Touch screens

A finger is the pointer. A touch that begins on the interface is a held primary button, so windows
drag and scroll with it. A touch that begins on the world is a **tap** — a primary click made as the
finger lifts — unless the finger slides away, which is no click at all. Nothing hovers.

A finger has one button, and the game's own way to attack is the mouse's (see
[The mouse in the world](#the-mouse-in-the-world)): switch combat mode on with the button of the
interface, then tap the creature. A shorter way can be chosen on
**Options → Controls → Touch attack**:

| Choice | How a creature is attacked |
|---|---|
| Long press (default) | Resting a finger on it for 0.3 s. Resting a finger anywhere else is the secondary button: the player stops, turns there and leaves combat mode |
| Combat mode | Only the game's own way: the combat-mode button, then a tap |
| Menu on tap | A tap on a creature stops the game and shows "Talk" and "Attack" over it. A tap elsewhere puts them away |
| Two-finger tap | Tapping with two fingers around it; anywhere else the two fingers are the secondary button |

The choice is kept per device (`ClientSettings`). The gestures are recognised by `TouchGestures`, a
plain class fed with the fingers once a frame; `TouchSource` reads them from the screen. Zooming and
panning the view have no gesture yet, and the interface's own right-click actions (using an item in
the inventory, removing a waypoint on a map) cannot be reached by touch.

### The mouse in the world

The buttons do what they do in the original game:

| Input | Out of combat mode | In combat mode |
|---|---|---|
| Left click on a creature | Speak to it — any living NPC, see below | Attack — whoever it is. A follower only with the left Alt held; Shift attacks from where the player stands |
| Left click on a dead creature | Loot | Nothing; loot with Alt held |
| Left click on a door, a container or scenery | Use or open | Use or open, or hold Alt to attack a breakable target |
| Left click on an item | Pick up | Pick up |
| Left click on the ground | Walk there | The same |
| Right click | The player stops and turns to the pointer | From a standstill the player leaves combat mode; otherwise it stops |
| Left click while aiming a spell | Casts it at what is clicked, if the spell takes it. The spell stays aimed and the next click casts it again; a click on nothing does nothing | The same |
| Right click while aiming a spell | Ends the aim | The same |
| The pointer resting on a thing | The message window describes it, and its examine script runs | The same; followers and the dead are passed through unless Alt is held |

Combat mode is switched by the button of the interface, by **R** and by the right click; it switches
itself on when the party is swung at or the player clicks a creature that is attacking the party,
and off for a conversation, a rest, the map, another map and death. It cannot be left while the
party is under attack. Nothing switches it off when a fight ends.

**Called shots.** Hold comma for the head, period for an arm or slash for a leg when starting the attack. The choice lasts through the approach and the weapon release. The cursor shows the intended body part. The arm and leg pictures correct a mix-up in the original interface.

**Speaking to followers.** Press Enter to open the speech editor or Shift+Enter during your turn. Enter sends the line and Escape discards it. Use a follower's name or `#` for the whole group. For example, `#stay close` calls nearby followers in and `Virgil wait` addresses one companion. A Walk or Attack order uses the cursor position at submission. The [follower system](followers.md) resolves command words from the installed language tables.

**Taking turns.** Tab switches between real time and turn-based play. The classic bar appears above the bottom panel during turns. Green lights show the points that would remain, orange lights show what the action would use and red lights show the shortfall. On another actor's turn three green lights move along the bar. Press Enter or click the arrow to pass when idle. You can rebind these keys in Controls.

**Extra combat HUD.** Enable this in Options for the current profile to see health bars, numeric action points, initiative and two extra combat buttons. Health bars cover fighters. The turn queue can also include peaceful bystanders.

**Speaking to a creature.** Every living NPC answers the click, dialog or no dialog. From under five
tiles the player speaks from where it stands; from further it walks up to the NPC first
(`PlayerUse.Reaches`, `PlayerUse.TalkRange`). `ArcanumSectorDemo.StartDialog` then
runs the NPC's dialog script, as the original does: a script that opens a conversation opens it, and
when the script leaves the default to run — or there is no script — the NPC turns to the player and
says its generic greeting over its head (`ArcanumSectorDemo.Greetings.cs`,
`DialogConversation.GenericGreeting`), or runs away if it had surrendered to the party. The rules are
in [`documentation/dialog.md`](../documentation/dialog.md#speaking-to-someone).

**Reading and choosing replies.** The HUD holds the speaker's words until the next reply. Temporary speech shares eight slots and uses the Text Duration slider in Options. Its range is zero to ten seconds with a six-second default. Hovering a reply turns it yellow. Press the left mouse button or use the numbered keys to select it. Long replies widen the list around its centre. The next node restores the usual width if its replies fit.

Dragging with the right (or the middle) button moves the view — that is this project's, not the
original's; only a right button released where it went down is a click.

Code: `PlayerPointer` (`Click`, `SecondaryClick`), `ArcanumSectorDemo.CombatMode.cs`,
`HoverController` (looking).

### The pointer's art

With a mouse the pointer is drawn with the original's art and tells the mode the interface is in —
never the thing under it. The rules are in
[`documentation/combat-and-characters.md`](../documentation/combat-and-characters.md#the-cursor).

| Mode | Pointer |
|---|---|
| The world, out of combat mode; any window, a conversation, the sleep interface, a journey on the map | the arrow (interface art 0) |
| The world, in combat mode | the combat pointer (353) |
| A spell or an item being aimed | the spell pointer (21), seven frames a 100 ms; a technological item: TechCur (620) |
| A skill of the bar or Repair being aimed | the skill pointer (352) |
| On a half of the message window, over the arrow or the combat pointer | the up / down arrow (498 / 499) |
| An item taken out of the pack to be thrown | its inventory picture under the mode's pointer |
| A skill or a spell dragged to the hotkey bar | its icon alone |
| A slide show | none |

`CursorArt` (`Runtime/UI/CursorArt.cs`) is the rule — plain code with no engine types, covered by
`PointerAndActionPointBarTests`. `GameCursor` (`Runtime/UI/GameCursor.cs`), a component the world
adds to itself, reads the state each frame, builds the picture from the art (palette entry 0 is
transparent) and hands it to the system with `Cursor.SetCursor` and the art's own hot spot. A
hardware pointer does not trail the mouse by a frame, which an interface image following the mouse
would. The original fills the screen at 800×600, so the picture is enlarged by whole pixels to the
interface's scale (`min(width / 800, height / 600)`, rounded, at least 1) without filtering; each
picture is built once per enlargement and kept. macOS takes the size of a pointer in points and not in
pixels, so there the scale is first divided by the pixels a point has (`MacWindow.PixelsPerPoint`: 2 on
a Retina display at its full resolution).

A finger and a controller have no pointer: `GameCursor` leaves the system's alone while one of them
is the pointing device. Called shots use art 818 for the head, 820 for an arm and 819 for a leg.


**Where the character stands.** The feet are at 220 of 600 parts of the height of the screen, counted from the top, as in the original with its normal interface. `ViewFrame` has the numbers. `IsoCameraController.Middle` is the point of the world the view is centred on, and `CentreOn` puts one there: use these and not the position of the camera, which is 80 of 600 lower. Zooming keeps that point in its place.

**Scrolling at the edge of the screen.** With the pointer against the edge of the window the view moves that way and the pointer turns into an arrow, as in the original: 20 pixels to the side or 10 up and down every 28 ms, and no farther from the character than Perception / 2 + 3 tiles. At the limit the arrow is crossed out. `ViewScroll` holds the rule, `ScreenEdge` finds the edge, `IsoCameraController` moves the view. It works in the world, while a target is picked and in a conversation, not under a window. When the character walks away from the middle of the view, the view returns to it.

In full screen the pointer stays inside the window, as on the original's own screen, so that a second display does not take it past the edge that scrolls (`GameCursor`). Windows and Linux keep it there for `Cursor.lockState`, macOS for `MacWindow.KeepPointer`. The edge is one pixel of the original's 800×600 in the size it has on the screen, and at least two. A macOS that cannot keep the pointer is helped by `PointerConfine`, which puts it back six pixels inside the window; the edge is eight pixels wide then. macOS also puts its own arrow in the place of the game's when the pointer comes down from the top of the full screen; `GameCursor` notices and sets its picture again. In a window the pointer is free on every system.

To add a cursor mode, add its state to `CursorArt.State`, map it in `CursorArt.OfMode` and set the state in `GameCursor.Wanted`. Check the hot spot and animation at each interface scale.

### The action-point bar

In a turn-based fight the bar above the bottom panel (`UI/TurnBar.cs`, built by
`InterfaceHudBuilder`) shows the player's points as the original does: green for what would be left,
orange for what the action under the pointer would take, red for what the pool is short of, and three
running lights on somebody else's turn. `CombatManager.RequiredActionPoints` is the cost last asked
about; `CanSpend` sets it on the asker's own turn and `TrySpend` leaves it. The pointer asks when it
comes to rest (`ArcanumSectorDemo.ActionPointPreview.cs`): on a thing, for what a click there would
begin; on bare ground, for the walk. `ActionPointLights` holds the split and the running lights as
plain code. `PointerAndActionPointBarTests` checks this calculation.

```csharp
[Inject] private GameInput _input;
// ...
if (_input.Down(PointerButton.Primary) && !PointerUi.IsOverUi(_input))
    WalkTo(camera.ScreenToWorldPoint(_input.PointerPosition));
```

`GameInput` and `InputMap` belong to the application and are the same in every scene. A component of the scene gets them by injection before its first `Start`; one that is added while the game runs has to come from a `ComponentFactory` ([services and scopes](services-and-scopes.md)).

| Question | Member | With a mouse and a keyboard |
|---|---|---|
| Where is the pointer? | `PointerPosition`, `PointerPresent` | the cursor, in screen pixels from the bottom-left corner |
| Was a button pressed, is it held, was it released? | `Down` / `Held` / `Up` (`PointerButton`) | `Primary` = left, `Secondary` = right, `Tertiary` = middle |
| Is the pointer over the interface? | `PointerUi.IsOverUi(input)` | what the UI event system reports |
| How far did the wheel turn? | `Scroll` | notches this frame; positive is away from the player |
| How many whole steps is that? | `ScrollSteps` | for what moves in steps (a zoom level, a row): one per notch of a wheel, and as many for a swipe on a trackpad, which arrives as small fractions over many frames |
| Was it a swipe or a wheel? | `IsSwipe` | true for the whole movement once something in it was not a whole notch; the world view zoom goes one level at a time then |
| Which way is the view being pushed? | `Pan` | the arrow keys and W A S D, each axis from -1 to 1 |
| A key that is not an action | `KeyDown` / `KeyHeld` / `KeyUp`, `KeyDownOrRepeat` | the key, named by `KeyCode` |
| What was typed? | `Text` | printable characters only; Backspace and Enter are keys |
| Did anything go down? | `AnyDown`, `TryGetKeyDown` | any key or button |

The buttons are named for what they mean, not for where they sit on a mouse: the primary one acts on
the thing pointed at, the secondary one is the other button of the original game (stop and stand
down in the world, use an item in the inventory, take a waypoint away on a map), the tertiary one
only drags the view.

Rules for new code:

- Do not use `UnityEngine.Input`, `Mouse.current` or `Keyboard.current` outside
  `Runtime/Controls/`. A hotkey goes through `InputMap` (below); everything else through `GameInput`.
- Do not use `EventSystem.IsPointerOverGameObject()`; use `PointerUi.IsOverUi()`.
- A pointer can be absent (`PointerPresent` is false): before the mouse has reported, after the window
  lost the focus, on a device without one. `PointerPosition` then holds the last place it was — do not
  let it scroll or hover anything.
- Whatever a hover or a secondary-button press does needs another way in on devices that have neither.

A source implements `IInputSource`: it writes the frame's pointer, buttons, wheel, pan and text into an
`InputFrame` and answers key questions. The pointer belongs to the source that used it last.
`MouseKeyboardSource` reads Unity's Input System; keys are matched by their position on the keyboard,
so a binding follows the key, not the letter another layout prints on it.

**The interface.** Buttons, toggles and lists are UGUI, driven by the Input System's UI module on the
scene's event system. `UiInput` sets two things on it: keys do not move a selection between controls or
press the selected one (Enter is the end-turn key, and with a mouse nothing shows what is selected), and
one notch of the wheel scrolls a list by exactly its `ScrollRect.scrollSensitivity` pixels.

## Actions and default keys

| Action | Default key | Name on the Controls page |
|---|---|---|
| `Cancel` | Esc | not listed — fixed |
| `OpenMap` | M | Map |
| `OpenLogbook` | J | Logbook |
| `OpenCrafting` | T | Schematics |
| `OpenSpellbook` | V | Spells |
| `OpenCharSheet` | C | Character |
| `CombatMode` | R | Combat mode |
| `ToggleCombatMode` | Tab | Turn-based mode |
| `EndTurn` | Enter (keypad Enter always works too) | End turn |
| `RecenterCamera` | Space | Centre on party |
| `ZoomIn` | = (keypad + also works) | Zoom in — one whole level; **Options → World view zoom**, on by default, switches it off with the wheel's |
| `ZoomOut` | - (keypad - also works) | Zoom out — one whole level, with the same option on |
| `QuickSave` | F7 | Quick save (the original's key) |
| `QuickLoad` | F9 | Quick load: back to the last save |
| `Rest` | S | Sleep / wait menu (the original's key) |
| `OpenSkills` | K | The skill bar (the original's key) |
| `OpenInventory` | I | The inventory, and shut again — it also shuts a chest, a body or a shop that is open (the original's key) |
| `OrderWalk` | F1 | Followers: walk to the tile under the cursor |
| `OrderAttack` | F2 | Followers: attack what is under the cursor |
| `OrderStayClose` | F3 | Followers: stay close |
| `OrderSpreadOut` | F4 | Followers: spread out |
| `OrderBackOff` | F5 | Followers: back off |
| `OrderFollow` | F6 | "Follow" — as in the original, the character only says the word |
| `ToggleWalkability` | Shift+1 | Debug: walkability |
| `ToggleQuestDebug` | Shift+2 | Debug: quests |
| `ToggleRenderStats` | Shift+3 | Debug: render stats |
| `ToggleFrameRate` | Shift+4 | Debug: frame rate |
| `SceneryDiagnostics` | Shift+6 | Debug: scenery |

F1–F6 are the original's group orders. The debug toggles answer only with Shift held; rebinding one
changes its key and keeps the Shift.

The defaults are the keys the game used before bindings existed, so a player who never opens the page
sees no difference. R is the original game's key for combat mode; the original's other keys differ
from ours (Space switches turn-based mode there, Home centres the view, E ends the turn).

## Changing a key

**Esc → Options → Controls** shows the list. Click the key of an action, then press the new key.

- Esc backs out without changing anything.
- A key that another action already has is refused, and the line under the list says which action
  holds it. Free that action's key first if you want to swap them.
- Only keyboard keys can be bound; Esc cannot be given to an action.
- **Defaults** restores every key.

Bindings are a setting of the installation, not of the save: they are stored in `PlayerPrefs` under
`arcanum.key.<Action>`. A binding that equals the default is not stored at all.

While the page waits for a key, the whole key table is muted — otherwise pressing F7 to bind it would
also save the game, and the Esc that backs out would also close the menu. The mute lasts until the
frame after the key press.

## Who gets a key press

Code asks the table instead of reading the keyboard:

```csharp
[Inject] private InputMap _keys;
// ...
if (_keys.Down(GameAction.OpenMap)) …                              // a gameplay hotkey
if (_keys.Down(GameAction.Cancel, InputContext.WindowModal)) …     // a window's own Esc
if (_keys.DownGlobal(GameAction.QuickSave)) …                      // works in any state
```

Every poll names a **context**: `Gameplay` (the default), `WindowModal`, `Dialog`, `Cutscene` or
`TextEntry`. Opening a window, a slideshow and so on pushes its context onto a stack, and a poll
succeeds only when its context is the one on top. That is why a gameplay key does nothing under a
menu or a dialog, and why Esc closes the top window instead of also opening the menu. `DownGlobal`
ignores the stack; it is for debug toggles and quick save.

A **conversation** pushes the `Dialog` context for as long as it is open (`InterfaceHud.ShowDialog` /
`HideDialog`). As in the original, the interface then answers to the replies alone: the window keys,
the hotkey digits, the follower orders and the HUD buttons do nothing, quick save and quick load do
nothing, and Esc opens the menu with Save Game and Load Game disabled. Clicking a slot of the hotkey
bar and scrolling the view still work.

The replies are numbered, and the keys `1`–`9` — on the main row and on the keypad — pick the reply
of that number (`InterfaceHud.PollReplyKeys`). The original has neither the numbers nor the keys: there
a reply is picked with the mouse alone. Never more than five replies are listed.

The keys of the **big windows** — inventory, character sheet, logbook, map, schematics, and rest — are
the exception, as in the original, where only one such window is up at a time: `InterfaceHud` also
polls them in the `WindowModal` layer while a big window is the topmost one (`UI/BigWindows.cs`). A
window's own key closes it; another's closes it and opens that one.

## Adding an action

1. Add a value to `GameAction` and its default key to `InputMap.Defaults`.
2. Add it to `ControlNames.Listed` (the order of the page) and give it a name in
   `ControlNames.ActionName`. `ControlNamesTests` fails until both are done.
3. Poll it through `InputMap` with the right context.

The page builds its rows from `ControlNames.Listed` at runtime, so the menu prefab does not have to be
regenerated.

## Keys that are not in the table yet

The map and note editor read some keys directly. Rebinding a global action to one of these keys can trigger both operations. Check global shortcuts with the map open and again while editing a note.

## Code map

| Piece | File |
|---|---|
| The device manager | `Assets/_Game/Scripts/Runtime/Controls/GameInput.cs` |
| What a source is, one frame of input, the pointer's buttons | `Assets/_Game/Scripts/Runtime/Controls/InputSource.cs` |
| Mouse and keyboard; the key name table | `MouseKeyboardSource.cs`, `KeyCodeMap.cs` (same folder) |
| Touch screen: the fingers, what they mean, the player's choice | `TouchSource.cs`, `TouchGestures.cs`, `TouchSecondary.cs` (same folder) |
| The menu a tap brings up over a thing | `Assets/_Game/Scripts/Runtime/UI/TouchActionMenu.cs`; built by `Assets/Editor/InterfaceHudBuilder.cs` (`AddTouchActions`) |
| Input routing to the interface | `UiInput.cs`, `PointerUi.cs` (same folder) |
| Actions, contexts, the table, persistence | `Assets/_Game/Scripts/Runtime/Controls/InputMap.cs` |
| What the page lists, action and key names, which keys may be bound | `Assets/_Game/Scripts/Runtime/Controls/ControlNames.cs` |
| The page: rows, waiting for a key, refusals, defaults | `Assets/_Game/Scripts/Runtime/UI/ControlsPage.cs` |
| Menu pages (main / options / controls) | `Assets/_Game/Scripts/Runtime/UI/MainMenuWindow.cs` |
| Prefab: the scrolled list, row template, buttons | `Assets/Editor/MainMenuBuilder.cs` (`BuildControlsPage`), menu **Arcanum/UI/Create Main Menu Prefab** |
| Tests | `GameInputTests`, `TouchGesturesTests`, `InputMapTests`, `ControlNamesTests` |
