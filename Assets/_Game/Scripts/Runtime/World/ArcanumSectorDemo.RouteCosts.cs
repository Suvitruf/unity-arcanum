using System.Collections.Generic;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        public RouteCosts RouteCostsFor(WorldObject actor, bool useMovementFlags = true)
        {
            Critter critter = actor ? actor.EnsureCritter() : null;
            if (critter == null) return default;
            bool party = UsesPartyTrapKnowledge(actor);
            bool evadeFire = useMovementFlags && CombatStats.Resistance(critter, 1) < 45 && critter.Stats.Effective(Stat.Strength) != 0;
            bool prowling = useMovementFlags && (actor.CritterFlags & 1) != 0 && critter.Skills.BasicTraining(BasicSkill.Prowling) == SkillTraining.None;
            HashSet<Vector2Int> fires = evadeFire ? _spellPictures.BurningTiles() : null;
            return new RouteCosts(this, party, evadeFire, fires, prowling ? _light.Capture() : null);
        }

    }
}
