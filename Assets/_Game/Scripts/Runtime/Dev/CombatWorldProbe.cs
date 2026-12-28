using System;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Dev
{
    /// <summary>Stands between the rules of combat and their world, so that a test or a scenario can answer single questions itself.</summary>
    public sealed class CombatWorldProbe : ICombatWorld
    {
        private readonly ICombatWorld _inner;

        /// <param name="inner">Who answers what is not answered here. None: rules without a world.</param>
        public CombatWorldProbe(ICombatWorld inner = null) => _inner = inner ?? NoCombatWorld.Instance;

        public Func<WorldObject, WorldObject, Sap, WorldObject, bool> RunScript;
        public Action<WorldObject> ProcessAi;
        public Func<WorldObject, bool> IsLocalPlayer;
        public Action<WorldObject> NearDeath;
        public Func<WorldObject, WorldObject, bool> ShowWeaponHit;
        public Action<WorldObject, WorldObject, Weapon> ItemHit;
        public Action<WorldObject, WorldObject, uint> EquipmentEvent;
        public Action<WorldObject, WorldObject, bool> CriticalByPc;
        public Action<WorldObject, WorldObject> StartedFleeing;
        public Func<ICombatConditionHost> Conditions;

        bool ICombatWorld.RunScript(WorldObject triggerer, WorldObject attachee, Sap sap, WorldObject extra)
            => RunScript != null ? RunScript(triggerer, attachee, sap, extra) : _inner.RunScript(triggerer, attachee, sap, extra);

        void ICombatWorld.ProcessAi(WorldObject actor)
        {
            if (ProcessAi != null) ProcessAi(actor);
            else _inner.ProcessAi(actor);
        }

        bool ICombatWorld.IsLocalPlayer(WorldObject actor)
            => IsLocalPlayer != null ? IsLocalPlayer(actor) : _inner.IsLocalPlayer(actor);

        void ICombatWorld.NearDeath(WorldObject body)
        {
            if (NearDeath != null) NearDeath(body);
            else _inner.NearDeath(body);
        }

        bool ICombatWorld.ShowWeaponHit(WorldObject weapon, WorldObject target)
            => ShowWeaponHit != null ? ShowWeaponHit(weapon, target) : _inner.ShowWeaponHit(weapon, target);

        void ICombatWorld.ItemHit(WorldObject attacker, WorldObject target, Weapon weapon)
        {
            if (ItemHit != null) ItemHit(attacker, target, weapon);
            else _inner.ItemHit(attacker, target, weapon);
        }

        void ICombatWorld.EquipmentEvent(WorldObject wearer, WorldObject other, uint trigger)
        {
            if (EquipmentEvent != null) EquipmentEvent(wearer, other, trigger);
            else _inner.EquipmentEvent(wearer, other, trigger);
        }

        void ICombatWorld.CriticalByPc(WorldObject attacker, WorldObject target, bool isMiss)
        {
            if (CriticalByPc != null) CriticalByPc(attacker, target, isMiss);
            else _inner.CriticalByPc(attacker, target, isMiss);
        }

        void ICombatWorld.StartedFleeing(WorldObject npc, WorldObject danger)
        {
            if (StartedFleeing != null) StartedFleeing(npc, danger);
            else _inner.StartedFleeing(npc, danger);
        }

        ICombatConditionHost ICombatWorld.Conditions => Conditions != null ? Conditions() : _inner.Conditions;
    }
}
