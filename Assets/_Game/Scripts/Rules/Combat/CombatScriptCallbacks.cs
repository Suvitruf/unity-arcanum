using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>Native combat script attachment points, independent of the world script loader.</summary>
    public static class CombatScriptCallbacks
    {
        public const int FightingFlag = 0x1;
        public const int CombatModeFlag = 0x40000;
        public static Func<WorldObject, WorldObject, Sap, WorldObject, bool> Execute;
        public static Action<WorldObject> ProcessAi;
        public static Func<WorldObject, bool> IsLocalPlayer;

        /// <summary>A critter's health just fell below a fifth (combat.c:1774: the ratio was at least 20 %
        /// before the damage and is under it now) — a follower of a PC says so.</summary>
        public static Action<WorldObject> NearDeath;
        public static Func<WorldObject, WorldObject, bool> WeaponHitVisual;
        public static Action<WorldObject, WorldObject, Weapon> ItemHit;
        public static Action<WorldObject, WorldObject, uint> EquipmentEvent;
        public const uint ParentStunned = 0x04000000, ParentGoingUnconscious = 0x08000000;
        public const uint TargetGoingUnconscious = 0x00080000, ParentDying = 0x00100000, ParentAttacking = 0x00400000;

        /// <summary>An attack by a PC was a critical hit (false) or a critical miss (true) on the target
        /// (combat_process_taunts, 0x4B6B90) — one of the PC's followers may comment.</summary>
        public static Action<WorldObject, WorldObject, bool> PcCritical;

        /// <summary>An NPC that was neither fleeing nor surrendered has just started to flee from the
        /// second object (ai.c:1661) — it cries out.</summary>
        public static Action<WorldObject, WorldObject> StartedFleeing;

        public const int NearDeathPercent = 20; // combat.c:1785
        private static bool _takingDamage;

        public static bool Run(WorldObject triggerer, WorldObject attachee, Sap sap, WorldObject extra = null)
            => !attachee || Execute == null || Execute(triggerer, attachee, sap, extra);

        /// <summary>combat.c:1420: one process-wide guard suppresses recursive damage scripts, while
        /// the nested damage itself still happens. A skipped default vetoes the outer damage only.</summary>
        public static bool BeforeDamage(WorldObject attacker, WorldObject target)
        {
            if (_takingDamage || !target) return true;
            _takingDamage = true;
            try { return Run(attacker, target, Sap.TakingDamage); }
            finally { _takingDamage = false; }
        }

        /// <summary>combat.c:1510: worn armor receives critical damage notification with its wearer
        /// as EXTRA_OBJECT; armor-script return values do not cancel the wearer's damage.</summary>
        public static void CriticalArmorDamage(WorldObject attacker, WorldObject target)
        {
            if (!target || target.Inventory == null) return;
            var worn = new List<WorldObject>(target.Inventory);
            for (int slot = 1000; slot <= 1008; slot++)
                foreach (WorldObject item in worn)
                    if (item && item.Type == ObjectType.Armor && item.InvLocation == slot)
                        Run(attacker, item, Sap.TakingDamage, target);
        }

        /// <summary>combat.c:736/1000: weapon HIT/MISS and CRITICAL_* use attacker as triggerer and
        /// victim as EXTRA_OBJECT. CRITTER_HITS is attached to the attacker and triggered by the victim.</summary>
        public static void AttackResolved(WorldObject attacker, WorldObject target, WorldObject weapon,
            bool hit, bool critical)
        {
            if (!hit && target && target.Type == ObjectType.Npc) ProcessAi?.Invoke(target);
            if (weapon)
            {
                Run(attacker, weapon, hit ? Sap.Hit : Sap.Miss, target);
                if (critical && weapon && weapon.Type == ObjectType.Weapon)
                    Run(attacker, weapon, hit ? Sap.CriticalHit : Sap.CriticalMiss, target);
            }
            if (hit && attacker && target) Run(target, attacker, Sap.CritterHits);
        }

        // combat.c:1295 and ai_target_unlock. A new encounter must be able to choose a new target.
        internal static void LeaveNpcCombatMode(WorldObject actor)
        {
            actor.CritterFlags &= ~CombatModeFlag;
            actor.CritterFlags2 &= ~WorldObject.Ocf2TargetLock;
        }

        /// <summary>ai.c:1690/1713: ENTER/EXIT follow ONF_FIGHTING transitions, not membership in a
        /// global battle or changes of target. Flag mutation precedes the callback.</summary>
        public static void SetFighting(WorldObject actor, WorldObject dangerSource, bool fighting)
        {
            if (!actor || actor.Type != ObjectType.Npc) return;
            if (!fighting) actor.NpcFlags &= ~NpcCombatant.BackingOff;
            bool previous = (actor.NpcFlags & FightingFlag) != 0;
            if (previous == fighting) return;
            if (fighting) actor.NpcFlags |= FightingFlag | 0x40 | 0x40000000;
            else
            {
                actor.NpcFlags &= ~FightingFlag;
                if ((actor.CritterFlags & WorldObject.OcfFleeing) == 0) actor.NpcFlags |= WorldObject.OnfDemaintainSpells;
            }
            Run(dangerSource, actor, fighting ? Sap.EnterCombat : Sap.ExitCombat);
        }

        /// <summary>ai.c:350: an AI evaluation emits END then START in real time, START only in
        /// turn-based combat. These notifications do not use their script's default return value.</summary>
        public static void AiCycle(WorldObject actor, WorldObject dangerSource, bool turnBased)
        {
            if (!actor || actor.Type != ObjectType.Npc || actor.IsDead
                || (actor.Critter != null && CombatStats.IsDead(actor.Critter))
                || (actor.CritterFlags & CombatModeFlag) == 0 || (actor.SpellFlags & 0x10000) != 0) return;
            if ((actor.CritterFlags & 0x1000) == 0 && (actor.Off || (actor.ObjectFlags & 0x100) != 0)) return;
            if (!turnBased) Run(dangerSource, actor, Sap.EndCombat);
            Run(dangerSource, actor, Sap.StartCombat);
        }

        /// <summary>combat.c:3270: only non-local-player subturns run END, with self as triggerer.</summary>
        public static void EndSubturn(WorldObject actor)
        {
            if (!actor || (IsLocalPlayer?.Invoke(actor) ?? actor.Type == ObjectType.Pc)) return;
            Run(actor, actor, Sap.EndCombat);
        }
    }
}
