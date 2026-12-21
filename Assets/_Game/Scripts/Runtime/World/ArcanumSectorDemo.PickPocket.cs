using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Pick Pocket from the skill bar (engine <c>skill_ui.c</c> 0x57A320, <c>inven_ui.c</c>'s steal mode,
    /// <c>skill.c</c> 0x4C7160): the button aims at a creature; the click opens the steal window on one
    /// the player can see; dragging an item across the window — or a secondary click on it — sends the
    /// player to the creature to take the item or to leave it, and closes the window. The roll is made
    /// beside the creature, once for the item, and costs four action points there.
    /// <para>The player always does it: no follower takes its place, whatever the option says.</para>
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        private const int SkillButtonPickPocket = 1;
        private const int SkillPickPocket = 5;                 // SKILL_PICK_POCKET
        private const int CannotPickPocketLine = 525;          // skill_ui.mes
        private const int NothingToLootLine = 2000;            // intgame.mes
        private const int PickPocketedLine = 7;                // inven_ui.mes
        private const int PickPocketAnim = 12;                 // TIG_ART_ANIM_PICK_POCKET
        private const uint OcfMechanical = 0x20000000u;        // OCF_MECHANICAL
        private const uint Ocf2ItemStolen = 0x1u, Ocf2NoPickPocket = 0x80u;
        private const uint OsfPolymorphed = 0x20000u;
        private const int OifNoDisplay = 0x10;                 // OIF_NO_DISPLAY

        // target.c:463: TGT_OBJECT | TGT_OBJ_T_CRITTER | TGT_OBJ_NO_ST_CRITTER_ANIMAL — a creature that is
        // not an animal. The dead, followers and the player itself pass the filter.
        private bool IsPickPocketTarget(WorldObject target)
            => target && !target.Off && (target.Type == ObjectType.Pc || target.Type == ObjectType.Npc)
               && ((uint)target.CritterFlags & OcfAnimal) == 0;

        // The click while Pick Pocket is aimed (skill_ui_activate, retail 0x57A4AC). A click on anything
        // but such a creature is ignored and the aim stays; an accepted click always ends the aim.
        private bool ApplyPickPocketAt(WorldObject target, Vector2Int tile)
        {
            if (!IsPickPocketTarget(target))
            {
                target = null;
                List<WorldObject> objects = _worldState?.ObjectsAt(tile);
                for (int i = 0; objects != null && i < objects.Count && !target; i++)
                    if (IsPickPocketTarget(objects[i])) target = objects[i];
            }

            if (!target) return false;
            CancelSkillTargeting();
            if ((target.SpellFlags & OsfStoned) != 0) return true;

            // sub_57A5E0: a familiar and a machine have no pockets. Said over the player's head only.
            if ((target.CritterFlags2 & Ocf2NoPickPocket) != 0 || ((uint)target.CritterFlags & OcfMechanical) != 0)
            {
                string text = MesLine(ref _skillUiMes, "mes/skill_ui.mes", CannotPickPocketLine);
                if (!string.IsNullOrEmpty(text) && _playerObject)
                    UI.FloatingText.Spawn(_playerObject.transform.position + Vector3.up * FloatTextHeight, text, Color.white);
                return true;
            }

            if (target.IsDead)
            {
                // A body is looted from where the player stands, if its use script lets it be.
                if (!RunAttachedScript(_playerObject, target, Sap.Use, _playerObject) || !target || !_playerObject) return true;
                if ((_playerObject.SpellFlags & OsfPolymorphed) != 0 || !PlayerSeesForInventory(target)) return true;
                if (target.Inventory == null || target.Inventory.Count == 0)
                    ShowHudMessage(UI.UiMessageKind.Feedback, InterfaceLine(NothingToLootLine));
                else OpenLoot(target);
                return true;
            }

            if (target == _playerObject) return true;
            OpenStealWindow(target);
            return true;
        }

        /// <summary><c>inven_ui_open(pc, target, INVEN_UI_MODE_STEAL)</c> behind its gate
        /// (<c>sub_572370</c>, inven_ui.c:520): the player turns to the creature, and must see it.</summary>
        public bool OpenStealWindow(WorldObject target)
        {
            if (!target || !_playerObject || _windows == null || target.EnsureCritter() == null) return false;
            if (!PlayerSeesForInventory(target)) return false;

            // A creature's money is an object in its pockets like any other (and is stolen as one).
            Critter victim = target.Critter;
            if (victim.Gold > 0 || target.GoldPurse) EnsureGoldPurse(victim);
            if (target.Inventory != null)
                foreach (WorldObject item in target.Inventory)
                    if (item) EnsureInventoryIcon(item);
            ArmRestock(target); // sub_4640C0: looking into a stock arms its restock, as in barter

            UI.InventoryWindow window = _windows.OpenWindow<UI.InventoryWindow>();
            if (!window) return false;
            window.OpenSteal(target);
            return true;
        }

        // sub_572370: the player — alive — is turned to face the target (retail leaves it turned), and
        // ai_can_see(pc, target) must find nothing in the way.
        private bool PlayerSeesForInventory(WorldObject target)
        {
            Critter pc = LocalCritter;
            if (pc == null || !_playerObject || CombatStats.IsDead(pc)) return false;
            Vector2Int there = LiveTileOf(target);
            if (_playerCtrl && there != PlayerTile) _playerCtrl.FaceTile(there);
            return AiKos.SeeShortfall(_playerObject, target, this) == 0;
        }

        /// <summary>Whether an item of the creature shows in the steal window (inven_ui.c:3540): nothing
        /// that is switched off, and nothing marked as not displayed — but money and ammunition always.</summary>
        public static bool ShowsInStealWindow(WorldObject item)
            => item && !item.Off && (item.Type == ObjectType.Gold || item.Type == ObjectType.Ammo
                || (item.ItemFlags & OifNoDisplay) == 0);

        /// <summary>An item was dragged across the steal window, or clicked with the secondary button
        /// (<c>sub_575180</c> / <c>sub_575100</c>, retail 0x575180 / 0x575100): the use-skill goal is
        /// given. Returns whether it was taken — the window closes then; it is not taken outside the
        /// player's turn or by a player that cannot act (<c>sub_4348E0</c>).</summary>
        public bool BeginTheft(WorldObject target, WorldObject item, bool plant)
        {
            Critter pc = LocalCritter;
            if (pc == null || !target || !item || !_playerCtrl || !_playerObject) return false;
            if (!CombatStats.CanAct(pc) || (Combat.TurnBasedActive && !Combat.IsTurn(pc))) return false;
            _playerCtrl.ApproachThen(target, () => AttemptTheft(target, item, plant));
            return true;
        }

        // sub_42A2A0, beside the creature: four action points, then the roll on the item itself. The
        // pick-pocket animation is played only by a thief whose roll failed (goal table 0x5B01D0).
        private void AttemptTheft(WorldObject target, WorldObject item, bool plant)
        {
            Critter pc = LocalCritter;
            if (pc == null || !target || target.Off || !item || (item.ObjectFlags & 1u) != 0 || target.EnsureCritter() == null) return;
            if (!Combat.TrySpend(pc, SkillActionPoints)) return;
            if (_playerCtrl) _playerCtrl.FaceTile(LiveTileOf(target));
            EnsureInventoryIcon(item); // the difficulty goes by the size of the item's picture
            SkillActionResult result = SkillActions.Invoke(pc, target, item, SkillPickPocket, 0,
                CreateSkillEnvironment(), _skillRandom, plant: plant);
            if (result.Processed && !result.Success && _playerCtrl) _playerCtrl.PlayAction(PickPocketAnim);
        }

        /// <summary>inven_ui_create (inven_ui.c:1086): a player who has been robbed learns of it the next
        /// time an inventory window opens.</summary>
        public void NoticePickedPocket()
        {
            if (!_playerObject || (_playerObject.CritterFlags2 & Ocf2ItemStolen) == 0) return;
            _playerObject.CritterFlags2 &= ~Ocf2ItemStolen;
            ShowHudWarning(MesLine(ref _invenUiMes, "mes/inven_ui.mes", PickPocketedLine)); // inven_ui.c:1094
        }

        // Caught (skill.c:1689, retail 0x4C76B4): the thief's own script hears of it, then the victim's
        // — which may take the matter into its hands — and unless the victim follows the thief, it is
        // attacked as far as the engine is concerned: ai_attack(thief, victim, LOUDNESS_NORMAL).
        private void NotifyCaughtStealing(Critter thief, Critter victim, WorldObject item)
        {
            if (thief == null || victim == null || !thief.Body || !victim.Body) return;
            RunAttachedScript(victim.Body, thief.Body, Sap.CaughtThief, item);
            if (!thief.Body || !victim.Body || !RunAttachedScript(thief.Body, victim.Body, Sap.CatchingThiefPc, item)) return;
            if (!thief.Body || !victim.Body) return;
            if (victim.Body.Type == ObjectType.Npc && FindNpcLeader(victim.Body) == thief.Body) return;

            // What the victim thinks of the thief afterwards is ai_attack's business (ai.c:1027-1035,
            // RespondToAttack): the thief goes on its enemy list, and only what still shows above the
            // figure at which its kind attacks is taken away.

            RespondToAttack(thief.Body, victim.Body, 8);
        }
    }
}
