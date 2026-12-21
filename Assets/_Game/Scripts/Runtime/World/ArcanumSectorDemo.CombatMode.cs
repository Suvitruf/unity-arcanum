using Arcanum.Formats.Text;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The player's combat mode — the engine's <c>OCF_COMBAT_MODE_ACTIVE</c> on the PC, and what turns
    /// it on and off (combat.c / ui/intgame.c; documentation/combat-and-characters.md, "Combat mode"). It is the state the left
    /// button of the mouse reads: with it off a click on a creature talks, with it on the click attacks.
    /// The player switches it with the HUD button, the R key or a right click; the game switches it on
    /// when the party is swung at and off for a conversation, a rest, the world map, another map and
    /// death. Nothing switches it off when a fight ends — the player stands down.
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        // object_list_vicinity: a rectangle the size of the game's window (800x600) around the critter.
        private const float VicinityHalfWidth = 400f, VicinityHalfHeight = 300f;

        private const int CannotExitCombatLine = 24;    // intgame.mes: "You cannot exit combat-mode when under attack."
        private const int CannotRestInCombatLine = 9;   // sleepui.mes
        private const int CannotTravelInCombatLine = 600; // WorldMap.mes

        private MesFile _intgameMes, _sleepUiMes;

        /// <summary>The player is in combat mode: weapon drawn, and a left click on a creature attacks it.</summary>
        public bool CombatEngaged { get; private set; }

        // combat_ui.c accepts a manual pass only from the idle player on their own turn.
        public bool TryEndPlayerTurn()
        {
            if (Combat == null || !Combat.TurnBasedActive || LocalCritter == null || Combat.Current != LocalCritter
                || IsUiOpen || !_playerCtrl || !_playerCtrl.IsIdle || IsWeaponActionPending(Player) || IsThrowPending(Player) || IsCastingSpell(LocalCritter))
                return false;
            Combat.EndTurn();
            return true;
        }

        /// <summary>The HUD button, the R key and an idle right click — <c>intgame_combat_mode_toggle</c>
        /// (0x54EBF0): into combat mode, or out of it unless the party is under attack, which the
        /// message window says.</summary>
        public void ToggleCombatMode()
        {
            if (LocalCritter == null || CombatStats.IsDead(LocalCritter)) return;
            // The interface hears nothing while it is somebody else's turn (intgame.c:1865).
            if (!Combat.IsTurn(LocalCritter)) return;
            if (!CombatEngaged) EnterCombatMode();
            else if (CanExitCombatMode()) ExitCombatMode();
            else ShowHudMessage(UI.UiMessageKind.Feedback, InterfaceLine(CannotExitCombatLine)); // intgame.c:3208
        }

        /// <summary><c>combat_can_exit_combat_mode</c> (0x4B3D90): not while the player is attacking, and
        /// not while a creature near by is fighting the player or a follower.</summary>
        public bool CanExitCombatMode()
        {
            if (!CombatEngaged) return true;
            Critter pc = LocalCritter;
            if (pc == null || !CombatStats.IsActive(pc)) return true; // !critter_is_active
            if (_playerCtrl && _playerCtrl.IsAttacking) return false;
            if (_worldState == null) return true;
            System.Collections.Generic.IReadOnlyList<WorldObject> objects = _worldState.Objects;
            for (int i = 0; i < objects.Count; i++)
            {
                WorldObject body = objects[i];
                if (!body || body.Type != Formats.Objects.ObjectType.Npc) continue;
                if ((body.NpcFlags & CombatScriptCallbacks.FightingFlag) == 0 || !InVicinity(body)) continue;
                if (IsFightingParty(body) && CombatStats.IsActive(body.EnsureCritter())) return false;
            }
            return true;
        }

        /// <summary><c>combat_critter_activate_combat_mode</c> for the player. False when it cannot be
        /// entered (dead, stunned, paralysed, stoned).</summary>
        public bool EnterCombatMode() => EnterCombatMode(null);

        private bool EnterCombatMode(Critter openingActor)
        {
            if (CombatEngaged) return true;
            if (!CombatStats.IsActive(LocalCritter)) return false;
            CombatEngaged = true;
            if (_playerObject) _playerObject.CritterFlags |= CombatScriptCallbacks.CombatModeFlag;
            // combat.c:1364 → sub_4AA580: the PC drawing its weapon lets every follower fight again —
            // the one thing, with the Attack order, that lifts a Back Off (or a script's "stop attacking").
            foreach (WorldObject follower in AllFollowersOf(_playerObject)) AllowAttacking(follower);
            Combat.EnterPlayerMode(LocalCritter, openingActor);
            // combat_ui.c:194 (sub_56ECE0): entering puts the map away.
            if (_windows != null)
            {
                if (_windows.TryGetOpenWindow(out UI.WorldMapWindow world)) world.Close();
                if (_windows.TryGetOpenWindow(out UI.LocalMapWindow town)) town.Close();
            }
            Debug.Log("Combat mode engaged.");
            return true;
        }

        /// <summary><c>combat_critter_deactivate_combat_mode</c> for the player, with no question asked
        /// (<see cref="CanExitCombatMode"/> is the caller's): the weapon is put away and a fight that is
        /// still listed is over.</summary>
        public void ExitCombatMode()
        {
            if (!CombatEngaged) return;
            // combat.c:1259: a stoned, paralysed or stunned critter stays as it is (the dead do not).
            Critter pc = LocalCritter;
            if (pc != null && !CombatStats.IsDead(pc) && IsHeldFast(pc)) return;
            CombatEngaged = false;
            if (_playerCtrl) _playerCtrl.DropCombatTarget(); // ai_target_unlock
            Combat.LeavePlayerMode();
            EndCombatIfNoEnemies();
            if (_playerObject) _playerObject.CritterFlags &= ~CombatScriptCallbacks.CombatModeFlag;
            Debug.Log("Combat mode disengaged.");
        }

        // Death and another map take the player out of combat mode without asking (critter.c:679,
        // teleport.c:505).
        private void DropCombatMode()
        {
            CombatEngaged = false;
            Combat.LeavePlayerMode();
            if (_party != null)
                foreach (Critter member in new System.Collections.Generic.List<Critter>(_party.Members))
                    if (member.Body && member.Body.IsFollower && member.Body.ActiveCombatant)
                        member.Body.ActiveCombatant.StopFighting();
            Combat.EndCombat();
            if (_playerObject) _playerObject.CritterFlags &= ~CombatScriptCallbacks.CombatModeFlag;
        }

        /// <summary>What starts a conversation, a rest or a look at the map does first
        /// (dialog_ui.c:140, sleep_ui.c:297, wmap_ui.c:1182): the player leaves combat mode. False when
        /// the party is under attack and may not.</summary>
        public bool LeaveCombatModeFor()
        {
            if (!CombatEngaged) return true;
            if (!CanExitCombatMode()) return false;
            ExitCombatMode();
            return true;
        }

        /// <summary>The line the rest panel shows when the party is under attack.</summary>
        public string CannotRestInCombatText => MesLine(ref _sleepUiMes, "mes/sleepui.mes", CannotRestInCombatLine);

        /// <summary>The line the map shows when the party is under attack.</summary>
        public string CannotTravelInCombatText
            => WorldMapText != null && WorldMapText.TryGet(CannotTravelInCombatLine, out string line) ? line : "";

        /// <summary>A swing begins (anim.c <c>sub_42B9C0</c>, step 5 of the attack): the one swinging is in
        /// combat mode, and so is the player when the swing is at the player or at a follower.</summary>
        public void NotifySwing(WorldObject attacker, WorldObject target)
        {
            if (!attacker || !target) return;
            if (_playerObject && (attacker == _playerObject || target == _playerObject || CombatPcLeader(target) == _playerObject)) EnterCombatMode();
        }

        /// <summary><c>anim_is_attacking</c> (0x44E940) as the click handler asks it: this creature is
        /// attacking the player or one of the followers right now.</summary>
        public bool IsAttackingParty(WorldObject npc) => npc && !npc.IsDead && IsFightingParty(npc);

        // An NPC whose combat focus is the player or a follower, and that fights (ai_is_fighting: not
        // fleeing, not surrendered).
        private bool IsFightingParty(WorldObject npc)
        {
            if ((npc.NpcFlags & CombatScriptCallbacks.FightingFlag) == 0) return false;
            var brain = npc.GetComponent<NpcCombatant>();
            if (!brain || !brain.enabled) return false;
            WorldObject focus = brain.CurrentTarget;
            return focus && (focus == _playerObject || focus.IsFollower);
        }

        // OSF_STONED, OCF_PARALYZED / OCF_STUNNED, or a stun still being counted down.
        private static bool IsHeldFast(Critter critter)
            => critter.Status.IsStunned
                || (critter.Body && ((critter.Body.SpellFlags & 0x10000) != 0 || (critter.Body.CritterFlags & 0x60) != 0));

        // The main picker always excludes walls. Alt lifts the party/corpse filter only.
        private System.Func<WorldObject, bool> _combatFilter;
        private static readonly System.Func<WorldObject, bool> WallFilter = obj => obj.Type == Formats.Objects.ObjectType.Wall;

        internal WorldObject MainPointerTarget(Vector3 point, bool alt)
        {
            System.Func<WorldObject, bool> filter = CombatEngaged && !alt ? (_combatFilter ??= SkipCombatTarget) : WallFilter;
            return SleeperFor(_worldState.ObjectUnder(point, filter));
        }

        private bool SkipCombatTarget(WorldObject obj) => WallFilter(obj) || obj.Type == Formats.Objects.ObjectType.Npc
            && (obj.IsDead || CombatPcLeader(obj) == _playerObject);

        private bool InVicinity(WorldObject other)
        {
            if (!_playerObject) return false;
            Vector3 delta = (other.transform.position - _playerObject.transform.position) * PixelsPerUnit;
            return Mathf.Abs(delta.x) <= VicinityHalfWidth && Mathf.Abs(delta.y) <= VicinityHalfHeight;
        }

        private string MesLine(ref MesFile file, string path, int line)
        {
            file ??= LoadMesIfExists(path);
            return file != null && file.TryGet(line, out string text) ? text : "";
        }
    }
}
