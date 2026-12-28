using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        internal void LearnNpcSpells(WorldObject actor)
        {
            IReadOnlyList<Spell> catalog = _tables.LearnableSpells;
            if (!actor || actor.SpellTech == null || catalog == null) return;
            Critter critter = actor.EnsureCritter();
            if (critter == null) return;
            foreach (Spell spell in catalog)
                if (spell.Id >= 0 && spell.Id < SpellRulesResolver.MagickSpellCount
                    && actor.SpellCollegeLevel((int)spell.College) >= spell.Level) critter.Spells.Learn(spell);
        }

        internal float NpcDecisionDelay(WorldObject actor)
        {
            int distance = CombatGeometry.TileDistance(LiveTileOf(actor), PlayerTile);
            return (250 + 4750 * Mathf.Min(30, distance) / 30) / 1000f;
        }

        internal bool HasExtraordinaryLeader(WorldObject actor)
            => FindNpcLeader(actor)?.EnsureCritter()?.Stats.Effective(Stat.Charisma) >= 20;

        // ai_choose_target is called when another attacker competes with the current combat focus.
        public WorldObject ChooseCombatTarget(WorldObject actor, WorldObject current, WorldObject challenger)
        {
            if (!current) return challenger;
            if (!challenger || challenger == current) return current;
            Critter second = challenger.EnsureCritter();
            if (second == null) return current;
            Critter first = current.EnsureCritter();
            if (first == null) return challenger;
            if (CombatStats.IsUnconscious(second)) return current;
            if (CombatStats.IsUnconscious(first)) return challenger;
            int d2 = CombatGeometry.TileDistance(LiveTileOf(actor), LiveTileOf(challenger));
            if (d2 > 20) return current;
            int d1 = CombatGeometry.TileDistance(LiveTileOf(actor), LiveTileOf(current));
            if (d1 > 20) return challenger;
            const int ClockworkDecoyName = 6719;
            if (actor.EnsureCritter().Stats.Effective(Stat.Intelligence) < 5)
            {
                if (!current.IsDead && current.NameIndex == ClockworkDecoyName) return current;
                if (!challenger.IsDead && challenger.NameIndex == ClockworkDecoyName) return challenger;
            }
            bool considerLevel = Random.Range(1, 101) <= 50;
            int score1 = (considerLevel ? first.Level : 0) - d1;
            int score2 = (considerLevel ? second.Level : 0) - d2;
            return score2 > score1 ? challenger : current;
        }

        // ai_use_grenade clears the request exactly once, including when a later gate rejects the throw.
        public bool TryAiGrenade(WorldObject actor, WorldObject target)
        {
            if (!actor || !target || (actor.NpcFlags & (NpcCombatant.CheckGrenade | NpcCombatant.BackingOff)) != NpcCombatant.CheckGrenade) return false;
            actor.NpcFlags &= ~NpcCombatant.CheckGrenade;
            if (actor.EnsureCritter().Skills.Basic(BasicSkill.Throwing) == 0) return false;
            WorldObject item = actor.Inventory?.Find(it => it && it.Type == ObjectType.Generic && (it.GenericFlags & 0x10) != 0);
            if (!item) return false;
            int radius = ThrowRadius(item);
            Vector2Int here = LiveTileOf(actor), destination = LiveTileOf(target);
            if (CombatGeometry.TileDistance(here, destination) <= radius) return false;
            if (!SpellGeometry.CanReach(here, destination, _map.State.ObjectsAt, target, aiSelection: true, ignoreCoverCost: true)) return false;
            WorldObject leader = FindNpcLeader(actor);
            for (int x = destination.x - radius; x <= destination.x + radius; x++)
                for (int y = destination.y - radius; y <= destination.y + radius; y++)
                {
                    List<WorldObject> objects = _map.State.ObjectsAt(new Vector2Int(x, y));
                    if (objects == null) continue;
                    foreach (WorldObject nearby in objects)
                    {
                        if (!nearby || nearby.Type != ObjectType.Npc || nearby.Off || nearby.IsDead) continue;
                        if (nearby == actor || nearby == leader) return false;
                        if ((actor.SpellFlags & FollowerRules.MindControlled) == 0
                            && (AiKos.FactionSame(actor, nearby, this) || (actor.SocialClass == AiKos.SocialClassGuard && AiKos.OriginSame(actor, nearby)))) return false;
                    }
                }
            // ai_use_grenade consumes this decision even when AG_THROW_ITEM cannot be queued.
            TryThrowItem(actor, item, destination);
            return true;
        }
    }
}
