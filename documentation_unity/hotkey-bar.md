# The hotkey bar

The rules are the original's — see [`documentation/hotkey-bar.md`](../documentation/hotkey-bar.md).
This page says where they live in the Unity project.

## The pieces

| Part | Type / member | File |
|---|---|---|
| What the slots hold and what a press does | `ArcanumSectorDemo` (`PutItemOnHotkey`, `PutSkillOnHotkey`, `PutSpellOnHotkey`, `MoveHotkey`, `ClearHotkey`, `ActivateHotkey`, `SyncHotkeys`) | `Runtime/World/ArcanumSectorDemo.Hotkeys.cs` |
| The bar on the screen: icons, counts, the digit keys | `HotkeyBar` | `Runtime/UI/HotkeyBar.cs` |
| One slot under the pointer: click, drop, carry | `HotkeySlotView` | `Runtime/UI/HotkeySlotView.cs` |
| A skill button or a spell slot that can be carried to the bar | `HotkeyDragSource` | `Runtime/UI/HotkeyDragSource.cs` |
| The prefab | `InterfaceHudBuilder.AddHotkeyBar` (menu *Arcanum → UI → Create Main Interface HUD Prefab*) | `Assets/Editor/InterfaceHudBuilder.cs` |
| The save | `WorldSaveData.Hotkeys` | `Runtime/Saves/WorldSaveData.cs` |

## How an item sits on the bar

As in the original, the item is not referenced: its `InvLocation` becomes `2000 + slot`
(`ArcanumSectorDemo.FirstHotkeyLocation`). It stays in the player's inventory list, so weight, saving
and every "does the player have this" test see it as before; the inventory window leaves such items
out of the pack's grid.

`SyncHotkeys` keeps the slots true to that: an item that is gone, is somebody else's, or is no longer
at its slot's location empties the slot; an item found at a hotkey location with no slot — after a
load — is given it back. The view calls it five times a second, and every press calls it first. This
is why only skill and spell slots are written to the save.

## Input

- The digits are read in `HotkeyBar.PollKeys` when the key is let go. They are fixed keys — not on the
  Controls page — and are ignored while a conversation, a cutscene or a text field has the keyboard.
- Shift+1…6 are the developer's chords (`InputMap`), so those six slots do not answer with Shift
  held; for them "use on oneself" is a click with Shift.
- Skills and spells are carried with the right button; on a touch screen, with the finger.

## Differs from the original

- A skill or a spell carried off the bar is removed (the original only hides it until the next load).
- An item carried off the bar goes back to the pack; the original keeps it on the cursor.
- Not there: the two "recent action" buttons, the description of a slot under the pointer, slots for
  the spells of a wielded item.

## Testing

Assign an item, a skill and a spell to separate slots. Use each by key and by clicking its slot. Load the save and check the item identity and remaining stack count.
