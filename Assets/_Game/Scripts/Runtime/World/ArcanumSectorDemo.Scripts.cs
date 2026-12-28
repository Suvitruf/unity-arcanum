using UnityEngine;

namespace Arcanum.Runtime.World
{
    // What the scripts ask of the world. ScriptHost answers the rest by itself.
    public sealed partial class ArcanumSectorDemo : IScriptWorld
    {
        bool IScriptWorld.CreditsScriptedKills => Gameplay.CreditScriptedKills;

        WorldObject IScriptWorld.LeaderOf(WorldObject npc) => FindNpcLeader(npc);

        bool IScriptWorld.IsDying(WorldObject critter) => _dying.Contains(critter);

        bool IScriptWorld.MayOpenContainer(WorldObject actor, WorldObject container) => AttemptOpenContainer(actor, container) == OpenOk;

        // The dying script and the death run as after a blow, but nobody killed it, and it does not fall: the scripts of the
        // crash site lay their dead down like this.
        void IScriptWorld.Kill(WorldObject critter)
        {
            if (LogHeartbeats) Debug.Log($"[Heartbeat] KILL '{critter.DisplayName}' @ {critter.Tile} → corpse", this);
            ReportScriptedKill(critter);
            KillCritter(critter, killer: null, animate: false);
        }

        void IScriptWorld.DieOfDamage(WorldObject critter, WorldObject killer) => KillCritter(critter, killer, animate: true);

        void IScriptWorld.DamageObstacle(WorldObject obstacle, int[] damage, bool ignoresResistance)
            => DamageObstacle(null, obstacle, damage, false, ignoresResistance);

        void IScriptWorld.HoldDown(WorldObject critter) => HoldDown(critter);

        void IScriptWorld.TurnOn(WorldObject being, WorldObject enemy) => RespondToAttack(enemy, being, isTold: true);

        void IScriptWorld.AwardQuestXp(int level) => AwardQuestXp(level);

        void IScriptWorld.TogglePortal(WorldObject portal)
        {
            bool opens = !portal.IsOpen;
            if (LogPortals) Debug.Log($"[Script] TOGGLE_OPEN_CLOSED '{portal.DisplayName}' @ {portal.Tile} (was {(opens ? "closed" : "open")})", this);
            Interaction.ToggleDoor(portal, _map.State, RefreshWalkabilityOverlay);
            NotifyPortalToggled(portal, opens);
        }

        void IScriptWorld.SwitchOff(WorldObject obj, bool isOff)
        {
            SetObjectOff(obj, isOff);
            if (LogHeartbeats) Debug.Log($"[Heartbeat] TOGGLE_STATE '{obj.DisplayName}' → {(isOff ? "off/hidden" : "on")}", this);
        }

        void IScriptWorld.SetScheme(int music, int ambient) => SetScheme(music, ambient);

        void IScriptWorld.SayLine(WorldObject speaker, int scriptNum, int line) => ShowDialogLine(speaker, scriptNum, line, "FLOAT_LINE");

        void IScriptWorld.PrintLine(WorldObject speaker, int scriptNum, int line, int messageKind)
            => ShowDialogLine(speaker, scriptNum, line, "PRINT_LINE", toHud: true, messageKind);
    }
}
