using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.Text;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The skill bar's four buttons (engine <c>skill_ui.c</c>) and the "Follower Skills" option
    /// (<c>skill_pick_best_follower</c>, 0x4C9050).
    /// <para>Disarm Traps: the button starts a targeting, a click on an object spends four action points
    /// and rolls at once — no walk, no range — and the mode stays on for the next trap.</para>
    /// <para>Repair: the button opens the inventory and aims at an item in it; the click on an item
    /// rolls at once — no action points, no follower in the player's place — and ends the aim, and the
    /// inventory closes with the aim, whatever ended it.</para>
    /// <para>Pick Pocket: ArcanumSectorDemo.PickPocket.cs. Prowling: ArcanumSectorDemo.Prowling.cs.</para>
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        public const int SkillButtonCount = 4;            // Prowling, Pick Pocket, Disarm Traps, Repair

        private const int SkillButtonDisarm = 2, SkillButtonRepair = 3;
        private const int SkillDisarmTraps = 15;          // SKILL_DISARM_TRAPS = 12 + TECH_SKILL_DISARM_TRAPS
        private const int SkillButtonNameLine = 100;      // skill_ui.mes 100–103
        private const int DisarmedLine = 560, DisarmFailedLine = 561; // skill_ui.mes
        private const int SucceedLine = 500, FailLine = 501, NoRepairLine = 505; // skill_ui.mes
        private const int LetMeHandleRange = 4700;        // dialog_copy_npc_let_me_handle_msg: "I will handle that."
        private const int SkillActionPoints = 4;          // skill_ui.c:292
        private const int BasicRailroadSpike = 6047, BasicMetalClamp = 15101;

        // trap.c dword_5B5F80: what an Expert takes out of a trap disarmed with a critical success, by
        // trap script 30000…30006 (magical: nothing).
        private static readonly int[] TrapParts = { 0, 6047, 7038, 7039, 7041, 7040, 10065 };

        private static readonly Color SkillFailedColor = new Color(1f, 0.25f, 0.25f);

        private MesFile _skillUiMes;
        private int _aimedSkillButton = -1;
        private bool _isRepairAimed;

        /// <summary>A skill of the bar waits for its target (the interface's skill mode).</summary>
        public bool IsTargetingSkill
        {
            get
            {
                // The interface has one mode: a spell or a throw aimed since has taken this one's place.
                if (_aimedSkillButton >= 0 && (IsTargetingSpell || IsTargetingThrow)) _aimedSkillButton = -1;
                return _aimedSkillButton >= 0;
            }
        }

        /// <summary>The caption of a button of the skill bar.</summary>
        public string SkillButtonName(int index)
            => index >= 0 && index < SkillButtonCount ? MesLine(ref _skillUiMes, "mes/skill_ui.mes", SkillButtonNameLine + index) : "";

        /// <summary>Repair waits for an item of the inventory window to be clicked. It is the skill mode
        /// as well, but its target is in a window, so it lives through <see cref="IsUiOpen"/>; the
        /// inventory closes when it ends (<c>intgame_mode_set</c> leaves the skill mode in two steps,
        /// retail 0x551A80).</summary>
        public bool IsAimingRepair
        {
            get
            {
                if (_isRepairAimed && (IsTargetingSpell || IsTargetingThrow)) _isRepairAimed = false;
                return _isRepairAimed;
            }
        }

        /// <summary>The right button, or anything that takes the interface elsewhere, ends the targeting
        /// (<c>skill_ui_cancel</c>).</summary>
        public void CancelSkillTargeting()
        {
            _aimedSkillButton = -1;
            _isRepairAimed = false;
        }

        /// <summary>A button of the skill bar (<c>sub_579FA0</c> → <c>skill_ui_preprocess</c>): nothing
        /// for a dead or unconscious PC; a skill already being aimed is dropped first.</summary>
        public void PressSkillButton(int index)
        {
            Critter pc = LocalCritter;
            if (pc == null || index < 0 || index >= SkillButtonCount) return;
            if (CombatStats.IsDead(pc) || CombatStats.IsUnconscious(pc)) return;
            // intgame.c:1865: in a turn-based fight the bar answers only on the player's own turn.
            if (Combat.TurnBasedActive && !Combat.IsTurn(pc)) return;
            if (index == SkillButtonRepair)
            {
                // A second press while the aim is on only gives it up (and the inventory goes with it).
                bool wasAimed = _isRepairAimed;
                CancelSkillTargeting();
                if (!wasAimed) AimRepair();
                return;
            }

            if (IsTargetingSkill || _isRepairAimed) CancelSkillTargeting();
            if (index == SkillButtonProwling)
            {
                ToggleProwling();
                return;
            }

            CancelSpellTargeting();
            CancelFollowerOrder();
            CancelItemTargeting();
            // The target is in the world: the interface goes back to its main mode first (0x57A03A),
            // which closes whatever window is up — the inventory, the book, the sheet, the map.
            UI.BigWindows.CloseAll(_windows);
            _aimedSkillButton = index; // Disarm: TGT_TILE | TGT_OBJECT; Pick Pocket: a creature, not an animal
        }

        // skill_ui_preprocess, case 3 (retail 0x57A11F): the plain inventory is opened unless an inventory
        // window is up already, and the skill mode is put over it with items as its targets.
        private void AimRepair()
        {
            if (_windows == null) return;
            if (!_windows.TryGetOpenWindow(out UI.InventoryWindow inventory) || !inventory.TakesRepairAim)
            {
                inventory = _windows.OpenWindow<UI.InventoryWindow>();
                if (!inventory) return;
                inventory.OpenInventory();
            }

            CancelSpellTargeting();
            CancelFollowerOrder();
            CancelItemTargeting();
            _isRepairAimed = true;
        }

        /// <summary>The click on an item while Repair is aimed (<c>skill_ui_apply</c> →
        /// <c>skill_ui_activate</c>, retail 0x57A43B): the player rolls on the spot — no action points,
        /// no walk, and no follower takes its place — and the aim always ends.</summary>
        public void ApplyRepairTo(WorldObject item)
        {
            if (!_isRepairAimed) return;
            CancelSkillTargeting();
            Critter pc = LocalCritter;
            if (!item || pc == null || CombatStats.IsDead(pc) || CombatStats.IsUnconscious(pc)) return;
            SkillActions.Invoke(pc, item, null, SkillRepair, 0, CreateSkillEnvironment(), _skillRandom);
            RefreshSkillItem(item);
        }

        // skill_ui_repair / skill_ui_no_repair / skill_ui_steal_item (0x57AA90, 0x57AB10, skill_ui.c:412):
        // said to the local player only.
        private void PlayerSkillFeedback(Critter source, int line, bool success)
        {
            if (source?.Body && source.Body == _playerObject) SkillFeedback(source, line, success);
        }

        /// <summary>The primary button in the world while a skill is aimed (<c>skill_ui_apply</c> →
        /// <c>skill_ui_activate</c>). The target is the object under the pointer, else an object on the
        /// tile there (a trap need not be drawn); a bare tile is ignored. Returns whether an object was
        /// taken.</summary>
        public bool ApplySkillAt(WorldObject target, Vector2Int tile, bool controlHeld)
        {
            Critter pc = LocalCritter;
            if (!IsTargetingSkill || pc == null || CombatStats.IsDead(pc) || CombatStats.IsUnconscious(pc)) return false;
            if (_aimedSkillButton == SkillButtonPickPocket) return ApplyPickPocketAt(target, tile);
            if (_aimedSkillButton != SkillButtonDisarm) return false;
            if (!target) target = FirstObjectOn(tile);
            if (!target) return false;
            if (!Combat.TrySpend(pc, SkillActionPoints)) return false;

            // sub_57A620: unless Ctrl is held, the best of the party does it — on the spot, like the PC.
            Critter source = pc;
            if (Gameplay.FollowerSkills && !controlHeld) source = PickSkillUser(pc, target, null, SkillDisarmTraps);
            SkillActions.Invoke(source, target, null, SkillDisarmTraps, 0, CreateSkillEnvironment(), _skillRandom, disarm: true);
            return true; // the mode stays: the next trap can be clicked at once
        }

        /// <summary>For the developer console: puts a built-in trap (script 30000–30006, with the damage
        /// the shipped traps use left at nothing) on the nearest chest or door and marks it as spotted by
        /// the party, so that there is something to disarm. Returns the object.</summary>
        public WorldObject ArmNearestForTest(int trapScript)
        {
            if (_worldState == null || !_playerObject || trapScript < MagicTrap || trapScript > PoisonTrap) return null;
            WorldObject nearest = null;
            int best = int.MaxValue;
            foreach (WorldObject obj in _worldState.Objects)
            {
                if (!obj || obj.Off || obj.ParentOid != null || obj.UseScriptNum > 0) continue;
                if (obj.Type != ObjectType.Container && obj.Type != ObjectType.Portal) continue;
                int distance = TileDistance(PlayerTile, LiveTileOf(obj));
                if (distance >= best) continue;
                best = distance;
                nearest = obj;
            }

            if (!nearest) return null;
            SetScriptSlot(nearest, Sap.Use, trapScript);
            WriteSpellObjectFlags(nearest, "obj_f_flags", nearest.ObjectFlags | SpottedTrapFlag);
            ShowTrapMarker(nearest);
            return nearest;
        }

        // target.c:325: with nothing under the pixel, the first object standing on the tile.
        private WorldObject FirstObjectOn(Vector2Int tile)
        {
            List<WorldObject> objects = _worldState?.ObjectsAt(tile);
            if (objects == null) return null;
            WorldObject first = null;
            for (int i = 0; i < objects.Count; i++)
            {
                WorldObject obj = objects[i];
                if (!obj || obj.Off || obj == _playerObject) continue;
                if (obj.Type == ObjectType.Trap) return obj;
                if (!first) first = obj;
            }

            return first;
        }

        /// <summary><c>skill_pick_best_follower</c> (skill.c:2663, retail 0x4C9050), with the option on:
        /// the PC or the follower — any in its chain, wherever and however it is — whose effectiveness
        /// less the difficulty of this very use is strictly the highest; ties stay with the PC, then with
        /// the earlier follower. A follower that takes over says so (lines 4700–4799).</summary>
        private Critter PickSkillUser(Critter pc, WorldObject target, WorldObject item, int skill)
        {
            var followers = new List<Critter>();
            foreach (WorldObject follower in AllFollowersOf(_playerObject))
            {
                Critter critter = follower ? follower.EnsureCritter() : null;
                if (critter != null) followers.Add(critter);
            }

            Critter best = SkillActions.PickBestFollower(pc, followers, target, item, skill, CreateSkillEnvironment());
            if (best != pc && best.Body) FloatFollowerLine(best.Body, LetMeHandleRange, mustBeActive: false);
            return best;
        }

        // trap_handle_disarm (trap.c:473, 0x4BC7B0).
        private void HandleTrapDisarm(Critter source, WorldObject trap, ref bool success, ref bool critical)
        {
            ScriptFile file = trap && trap.UseScriptNum > 0 ? GetScript(trap.UseScriptNum) : null;
            bool isTrap = file != null && (file.Flags & TrapScriptFlags) != 0; // trap_type != TRAP_TYPE_INVALID
            if (!isTrap || source?.Body == null || !KnowsTrap(UsesPartyTrapKnowledge(source.Body), trap.ObjectFlags))
            {
                success = critical = false; // not a trap, or one nobody of the party has spotted
                return;
            }

            if (!success)
            {
                if (critical) RunAttachedScript(source.Body, trap, Sap.Use); // the trap goes off on the one disarming it
                return;
            }

            if (critical && SkillActions.Training(source, SkillDisarmTraps) >= SkillTraining.Expert)
            {
                int part = TrapPart(trap);
                WorldObject salvaged = part > 0 ? CreateItemFromBasicPrototype(part) : null;
                if (salvaged) InsertCreatedItem(salvaged, source.Body);
            }

            // trap_remove_internal: a trap object goes; anything else keeps standing without its trap.
            if (trap.Type == ObjectType.Trap)
            {
                DestroyObject(trap);
                return;
            }

            trap.StopSpottedTrapEffect?.Invoke();
            trap.StopSpottedTrapEffect = null;
            ClearScriptSlot(trap, Sap.Use);
        }

        // get_disarm_item_name: a trap the player set gives back its clamp (a spell in the script's
        // fourth counter) or its spike; a built-in trap its part.
        private int TrapPart(WorldObject trap)
        {
            int number = trap.UseScriptNum;
            if (number < MagicTrap || number > PoisonTrap) return 0;
            if ((trap.ObjectFlags & PlayerTrapFlag) != 0)
                return (trap.ScriptSlot((int)Sap.Use).Counters >> 24) != 0 ? BasicMetalClamp : BasicRailroadSpike;
            return TrapParts[number - MagicTrap];
        }

        // skill_ui_disarm_trap (0x57AA10) and its like: the outcome in the message window and over the
        // head of whoever did it — for the PC and for a follower acting for it.
        private void SkillFeedback(Critter source, int line, bool success)
        {
            WorldObject body = source?.Body;
            if (!body || (body != _playerObject && FollowerRules.PcLeader(body, FindNpcLeader) != _playerObject)) return;
            string text = MesLine(ref _skillUiMes, "mes/skill_ui.mes", line);
            if (string.IsNullOrEmpty(text)) return;
            ShowHudMessage(UI.UiMessageKind.Feedback, text); // skill_ui.c:403-620
            UI.FloatingText.Spawn(body.transform.position + Vector3.up * FloatTextHeight, text, success ? Color.white : SkillFailedColor);
        }
    }
}
