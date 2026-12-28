using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// What the rules of combat ask of the world they work in, and what they tell it. Magick has its own list
    /// (<see cref="ICastingWorld"/>).
    /// </summary>
    public interface ICombatWorld
    {
        /// <summary>Runs the script attached at a point. False when it takes the place of what would happen by default.</summary>
        bool RunScript(WorldObject triggerer, WorldObject attachee, Sap sap, WorldObject extra);

        /// <summary>The thinking of an NPC that was struck or missed (<c>ai_process</c>).</summary>
        void ProcessAi(WorldObject actor);

        bool IsLocalPlayer(WorldObject actor);

        /// <summary>A critter's health just fell below a fifth (combat.c:1774: the ratio was at least 20 % before the
        /// damage and is under it now). A follower of a PC says so.</summary>
        void NearDeath(WorldObject body);

        /// <summary>The effect a weapon carries for its hits. False when it has none.</summary>
        bool ShowWeaponHit(WorldObject weapon, WorldObject target);

        void ItemHit(WorldObject attacker, WorldObject target, Weapon weapon);

        /// <summary>Tells the worn things what happens to their wearer (<c>CombatScriptCallbacks.Parent…</c>).</summary>
        void EquipmentEvent(WorldObject wearer, WorldObject other, uint trigger);

        /// <summary>An attack by a PC was a critical hit or a critical miss (combat_process_taunts, 0x4B6B90). One of the
        /// followers may comment.</summary>
        void CriticalByPc(WorldObject attacker, WorldObject target, bool isMiss);

        /// <summary>An NPC that was neither fleeing nor surrendered has just started to flee (ai.c:1661). It cries out.</summary>
        void StartedFleeing(WorldObject npc, WorldObject danger);

        /// <summary>Who carries out what a blow does besides taking points. Null: the conditions alone are set.</summary>
        ICombatConditionHost Conditions { get; }
    }

    /// <summary>Rules without a world: no scripts, nobody thinks, nothing is shown.</summary>
    public sealed class NoCombatWorld : ICombatWorld
    {
        public static readonly NoCombatWorld Instance = new NoCombatWorld();

        private NoCombatWorld()
        {
        }

        public ICombatConditionHost Conditions => null;

        public bool RunScript(WorldObject triggerer, WorldObject attachee, Sap sap, WorldObject extra) => true;
        public bool IsLocalPlayer(WorldObject actor) => actor && (actor.Type == ObjectType.Pc || actor.Critter is PlayerCharacter);
        public bool ShowWeaponHit(WorldObject weapon, WorldObject target) => false;

        public void ProcessAi(WorldObject actor) { }
        public void NearDeath(WorldObject body) { }
        public void ItemHit(WorldObject attacker, WorldObject target, Weapon weapon) { }
        public void EquipmentEvent(WorldObject wearer, WorldObject other, uint trigger) { }
        public void CriticalByPc(WorldObject attacker, WorldObject target, bool isMiss) { }
        public void StartedFleeing(WorldObject npc, WorldObject danger) { }
    }
}
