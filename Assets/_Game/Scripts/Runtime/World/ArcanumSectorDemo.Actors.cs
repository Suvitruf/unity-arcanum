using System;
using Arcanum.Formats.Art;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // The world as those see it who move and fight for the creatures: each only the part it needs. What is public
    // answers by itself, the rest is passed on here.
    public sealed partial class ArcanumSectorDemo : IFollowerWorld, IErrandWorld, ITraversalWorld, IKosWorld, ICameraWorld
    {
        [ApanasikDI.Inject] private ActorControllers _controllers;

        void IFighterWorld.TrackCombatant(NpcCombatant brain, bool active)
        {
            if (!active)
            {
                _controllers.RemoveFighter(brain.Body, brain);
                return;
            }

            _controllers.AddFighter(brain.Body, brain);
            // The goals of a fight and of a flight (priority 3) end a walk (priority 2): sub_424070, 0x424070.
            ScriptedMoveController walk = _controllers.WalkerOf(brain.Body);
            if (walk && walk.IsMoving) walk.WarpTo(brain.Body.Tile);
        }

        void IFollowerWorld.RegisterCombatFollower(FollowerController follower, bool active)
        {
            if (active) _controllers.AddFollower(follower.Body, follower);
            else _controllers.RemoveFollower(follower);
        }

        bool IActorArt.TryLoadCombatAnim(uint artId, out Sprite[] frames, out float fps, out ArtFrame[] motion)
            => TryLoadCombatAnim(artId, out frames, out fps, out motion);
        bool IActorArt.TryLoadCombatAnim(uint artId, out Sprite[] frames, out float fps, out ArtFrame[] motion, out int actionFrame)
            => TryLoadCombatAnim(artId, out frames, out fps, out motion, out actionFrame);

        bool IActorWorld.IsThere => this;
        Pathfinding.NpcSearchBudget IActorWorld.NpcPathBudget => NpcPathBudget;
        void IActorWorld.BeginNpcAction(WorldObject actor, SpriteFrameAnimator animator) => BeginNpcAction(actor, animator);
        bool IActorWorld.IsNpcPickupPending(WorldObject actor) => IsNpcPickupPending(actor);
        float IActorWorld.NpcDecisionDelay(WorldObject actor) => NpcDecisionDelay(actor);
        void IActorWorld.LearnNpcSpells(WorldObject actor) => LearnNpcSpells(actor);
        void IActorWorld.RecordCombatAction(WorldObject actor, string verb, WorldObject target, Vector2Int tile, int detail)
            => RecordCombatAction(actor, verb, target, tile, detail);

        float IFollowerWorld.AiTickSeconds(int tilesFromPlayer) => AiTickSeconds(tilesFromPlayer);
        void IFollowerWorld.CheckFollowerLoyalty(WorldObject body) => CheckFollowerLoyalty(body);

        int IErrandWorld.FacingOf(WorldObject critter) => FacingOf(critter);
        WorldObject IErrandWorld.PickupDestination(WorldObject item) => PickupDestination(item);
        void IErrandWorld.EndNpcPickup(WorldObject actor) => EndNpcPickup(actor);

        void IFighterWorld.ReleaseCombatant(WorldObject npc) => ReleaseCombatant(npc);
        string IFighterWorld.SpellObjectIdentity(WorldObject obj) => SpellObjectIdentity(obj);
        bool IFighterWorld.HasExtraordinaryLeader(WorldObject actor) => HasExtraordinaryLeader(actor);
        bool IFighterWorld.ValidCombatFocus(WorldObject actor, WorldObject target) => ValidCombatFocus(actor, target);
        WorldObject IFighterWorld.SelectCombatFocus(WorldObject actor) => SelectCombatFocus(actor);
        void IFighterWorld.RememberCombatFocus(WorldObject actor, WorldObject target) => RememberCombatFocus(actor, target);
        bool IFighterWorld.CheckNpcWield(WorldObject actor, WorldObject target) => CheckNpcWield(actor, target);
        bool IFighterWorld.TryStartNpcPickup(WorldObject actor) => TryStartNpcPickup(actor);
        bool IFighterWorld.TryWeaponAttack(WorldObject attacker, WorldObject target, Weapon weapon, SpriteFrameAnimator anim, int facing, Action onDone, Func<bool> canRepeat, HitLocation location)
            => TryWeaponAttack(attacker, target, weapon, anim, facing, onDone, canRepeat, location);

        Action<WorldObject> ITraversalWorld.FootDown => FootDown;
        bool ITraversalWorld.SceneryHasFireGoal(WorldObject scenery) => _hazards.Burns(scenery);
        bool ITraversalWorld.RunNpcStepScript(WorldObject actor, Vector2Int tile) => RunNpcStepScript(actor, tile);
        bool ITraversalWorld.SpotFloorTrap(WorldObject actor, Vector2Int tile) => SpotFloorTrap(actor, tile);
        bool ITraversalWorld.Slips(WorldObject actor, Vector2Int tile)
            => (TileFlagsAt(tile) & Formats.Tiles.TileFlags.Slippery) != 0 && (actor.CritterFlags2 & WorldObject.NoSlip) == 0
                && ActorTraversal.LosesFooting(actor.EnsureCritter().Stats.Effective(Stat.Dexterity), _skillRandom.Next(1, 21));
        void ITraversalWorld.KnockDown(WorldObject actor) => KnockDown(actor);
        void ITraversalWorld.RecordCombatAction(WorldObject actor, string verb, WorldObject target, Vector2Int tile, int detail)
            => RecordCombatAction(actor, verb, target, tile, detail);

        WorldObject IKosWorld.CombatPcLeader(WorldObject obj) => CombatPcLeader(obj);
        WorldObject IKosWorld.FocusLeader(WorldObject obj) => FocusLeader(obj);
        int IKosWorld.FacingOf(WorldObject critter) => FacingOf(critter);
        Vector2Int IKosWorld.LiveTile(WorldObject critter) => LiveTile(critter);
        KosReason IKosWorld.GuardKos(WorldObject actor, WorldObject target) => GuardKos(actor, target);
        bool IKosWorld.IsCombatDecoy(WorldObject actor, WorldObject target) => IsCombatDecoy(actor, target);
        bool IKosWorld.ValidCombatFocus(WorldObject actor, WorldObject target) => ValidCombatFocus(actor, target);
        int IKosWorld.ProwlingAdvantage(WorldObject prowler, WorldObject observer, bool seeing)
            => ProwlingAdvantage(prowler, observer, seeing);
        bool IKosWorld.SightBlocked(Vector2Int from, Vector2Int to, WorldObject target) => SightBlocked(from, to, target);
        int IKosWorld.SoundCostBetween(Vector2Int from, Vector2Int to) => SoundCostBetween(from, to);

        bool ICameraWorld.IsThere => this;
        int ICameraWorld.SectorRadius => SectorRadius;
        bool ICameraWorld.CanScrollAtEdge => CanScrollAtEdge;
    }
}
