# Barter

How this reimplementation runs a trade with an NPC, and how faithfully it tracks the original engine.
For the original game's rules and formulas, see [`documentation/barter.md`](../documentation/barter.md).

## Flow

1. **A dialog option starts it.** A `.dlg` option written as the `b:` token renders as a "let's trade"
   line pulled from the generated-dialog tables (`gd_pc2m/f.mes`, keys 300–399 — or 1600–1699 for a party
   follower), exactly like the original. Picking it ends the conversation and opens the trade window,
   as in the original: the option sets the post-action `DialogPostAction.Barter`, and
   `InterfaceHud.RunPostAction` opens the window once the dialog is down. Closing the window returns to
   the world.
2. **The trade window is the inventory window.** `InventoryWindow.OpenBarter(npc)` reuses the
   dual-panel layout: the merchant's goods on the left (where loot shows a chest), the PC's grid on the
   right, plus barter-only readouts — the merchant's name, the PC's gold, and a status line for the
   merchant's replies.
3. **Every drop is a transaction.** There is no offer table, matching the original: dragging an item
   across the divide buys or sells it on the spot (`InventoryWindow.TryTrade`), at the price the
   merchant last quoted for it (`InventoryWindow.Quote`). A price of 0 is a refusal and the item snaps
   back. Ammunition goes by the count: "how many" is asked and the count times the price of one is
   paid (`MoveAcross`, `SplitAcross`). Trading with a party follower moves items freely with no gold
   involved.

## What the merchant sells

Merchants trade from their **substitute inventory** — a store container referenced by the NPC's
`OBJ_F_NPC_SUBSTITUTE_INVENTORY` field — when that container is loaded and within 20 tiles
(`ArcanumSectorDemo.SubstituteInventoryOf`); otherwise from their own pack, minus anything they wear.
When the window opens, gold piles on the merchant's side collapse into its purse (`Critter.Gold` — this
implementation keeps money as a counter on the character rather than as pile objects).

## Pricing

`BarterPricing` (in `Arcanum.Runtime`) is a line-for-line port of the engine's `item_cost`; the two
functions that also need the world — the NPC's script and its buy list — are
`Trade.SellPrice` and `BuyPrice` (`Runtime/World/Trade.cs`).

- **Worth**: 300 for an item that is not identified, else `OBJ_F_ITEM_WORTH`, floored at 2.
- **Selling**: the merchant pays `worth × (haggle/2 + 50) / 100` — from 50% of worth with no skill up to
  100% at maximum haggle. High-markup merchants pay on a reduced worth. A broke merchant still takes the
  item but pays only what's left in its purse.
- **Buying**: the PC pays `worth + worth × markup × (100 − haggle) / 10000`, scaled by the reaction
  multiplier (80% at reaction 100 up to 200% when hostile), never at or below worth.
- **Haggle effectiveness**: `4 × level + 10` (the level is 0–20, four to a skill point), plus 10 with
  Intelligence 20+, at most 95 — `SkillActions.Effectiveness`.

**Who buys what** (`BarterPricing.CheckSell`, the engine's `item_check_sell`): nothing worthless or
broken; below Expert training only what the NPC's script allows and its buy list names
(`Trade.IsWanted`, read from `rules/InvenSourceBuy.mes` by `InvenSourceTable.ReadBuyLists`);
stolen goods only to a fence. **What is sold** (`CheckBuy`): below Master training nothing flagged
`OIF_WONT_SELL` and nothing the NPC wears. An item sold to a merchant becomes identified. An
Apprentice is shown the markup, "(N%)", after the merchant's price.

Run `BarterPricingTests` and `InvenSourceTableTests` in EditMode. For a live check, buy and sell an item at the junk dealer in Shrouded Hills. Compare both offers, the final purses and the item's identification state.

## Merchant chatter and the sale veto

Resting the pointer on an item of either side makes the merchant quote: "I'll give you N for that",
"That will cost you N", or a refusal (`InventoryWindow.OnItemHovered` → `Quote`), as in the original;
a right click on the item trades it at once. Lines
come from `NpcBarterLines` — the engine's chatter source: the `gd_npc_*` generated table matching the
NPC's and PC's genders, overridden per-NPC by lines 12007+ of its `SAP_DIALOG_OVERRIDE` dialog. Each
line is a printf template whose `%d` receives the price.

The merchant's **`SAP_BUY_OBJECT` script** is a per-NPC veto over what it buys — run through the script
VM with the item as triggerer and the PC as the extra object. A merchant that cannot speak (asleep,
stunned, mute) says nothing, as in the original.

## Playing for an item

Drag merchandise onto the gambling box. The icon changes on entry, and the dealer states the price or reason for refusal. The stake is the price of the item even when the dealer would not sell it (`Trade.WagerPrice`). `BarterPricing.WagerLine` checks the opponent's Gambling points, the player's maximum stake, gold and training. `SkillActions.Invoke` consumes the pre-drawn roll stored on `CharacterStory`. The player save retains the next roll across a reload. Fate can override the result.

For ammunition and gold the quantity prompt comes after the roll. Cancelling leaves the goods and purses intact and consumes the roll. A loss transfers the stake to the merchant. A win transfers the requested items to the player free of charge and changes the dealer's reaction according to their worth. Goods the player cannot carry are laid at the player's feet. If a script forbids the transfer, the goods stay with the dealer and the reaction does not change (`Packs.DeliverWinnings`).

Ordinary purchases and sales also use `Trade.NoteDeal`. An Apprentice haggler sees the price markup on the merchant's quote.
