using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// Applies a critical hit's special effect to the target, by hit location — a simplified port of the
    /// engine's crit table (combat.c:2327): head → blind/stun, arm → cripple arm, leg → knockdown/cripple,
    /// torso → stun/knockdown. Returns a short label for the combat log.
    /// </summary>
    public static class CombatStatus
    {
        private const float StunSeconds = 2.5f, ProneSeconds = 2.5f;

        public static string ApplyCrit(Critter target, HitLocation loc, Critter attacker = null)
        {
            CritterStatus s = target?.Status;
            if (s == null) return null;

            void Stun()
            {
                if (!s.IsStunned && target.Body && (target.Body.CritterFlags & 0x20) == 0)
                    CombatScriptCallbacks.EquipmentEvent?.Invoke(target.Body, attacker?.Body, CombatScriptCallbacks.ParentStunned);
                s.Stun(StunSeconds);
            }

            void Knockdown()
            {
                if (target.Body)
                {
                    CombatScriptCallbacks.EquipmentEvent?.Invoke(target.Body, attacker?.Body, CombatScriptCallbacks.ParentGoingUnconscious);
                    if (attacker?.Body) CombatScriptCallbacks.EquipmentEvent?.Invoke(attacker.Body, target.Body, CombatScriptCallbacks.TargetGoingUnconscious);
                }
                s.Knockdown(ProneSeconds);
            }

            switch (loc)
            {
                case HitLocation.Head:
                    Stun();
                    if (Roll(50)) { Inflict(target, attacker?.Body, InjuryKind.Blind); return "blinded + stunned"; }
                    return "stunned";

                case HitLocation.Arm:
                    Inflict(target, attacker?.Body, InjuryKind.Arm);
                    return "arm crippled";

                case HitLocation.Leg:
                    Knockdown();
                    if (Roll(50)) { Inflict(target, attacker?.Body, InjuryKind.Leg); return "knocked down + leg crippled"; }
                    return "knocked down";

                default: // Torso
                    if (Roll(50)) { Stun(); return "stunned"; }
                    Knockdown();
                    return "knocked down";
            }
        }

        // combat.c records each new condition once. A second arm can be crippled independently.
        // Scars are stackable effects, already applied by the caller.
        internal static void Inflict(Critter target, WorldObject attacker, InjuryKind kind)
        {
            WorldObject body = target.Body;
            CritterStatus status = target.Status;
            int flags = body ? body.CritterFlags : 0;
            switch (kind)
            {
                case InjuryKind.Blind:
                    if (status.Blind || (flags & 0x80) != 0) return;
                    status.Blind = true;
                    flags |= 0x80;
                    break;
                case InjuryKind.Arm:
                    if ((flags & 0x200) != 0) return;
                    if (status.CrippledArm || (flags & 0x100) != 0)
                    {
                        if (!Roll(50)) return;
                        flags |= 0x200;
                    }
                    status.CrippledArm = true;
                    flags |= 0x100;
                    break;
                case InjuryKind.Leg:
                    if (status.CrippledLeg || (flags & 0x400) != 0) return;
                    status.CrippledLeg = true;
                    flags |= 0x400;
                    break;
            }
            if (body) body.CritterFlags = flags;
            if (!(target is PlayerCharacter pc) || !attacker ||
                (attacker.Type != ObjectType.Pc && attacker.Type != ObjectType.Npc)) return;
            int description = attacker == body ? 30286 : attacker.Type == ObjectType.Pc ? 30287 : 0;
            pc.Story.Logbook.AddInjury(new LogbookInjury(kind, attacker.EffectiveName, description));
        }

        private static bool Roll(int percent) => Random.Range(1, 101) <= percent;
    }
}
