using System;
using System.Collections.Generic;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>What the rules of magick remember from one step to the next. The original keeps these in variables of the
    /// whole program; here they belong to the world, and go with it.</summary>
    public sealed class CastingMemory
    {
        /// <summary>The spells under way.</summary>
        public SpellMaintenance Maintenance;

        public Random Rng = new Random();

        /// <summary>Things whose reserve of mana fills up again.</summary>
        internal readonly List<WorldObject> Recharging = new List<WorldObject>();

        /// <summary>The run whose stage is being carried out, the innermost one.</summary>
        internal MaintainedSpell CurrentRun;

        /// <summary>The stage being run is cast "at maximum" by a fate (<c>magictech_cur_is_fate_maximized</c>): the
        /// caster's aptitude counts as 100, and a target's negative aptitude does not add to its resistance.</summary>
        internal bool IsFateMaximized;

        /// <summary>Retail 0x5E762C is shared across invocations and also written by affordability checks.</summary>
        internal int LastRequestedCost;

        /// <summary>Spells cast by spells.</summary>
        internal int Depth;
    }
}
