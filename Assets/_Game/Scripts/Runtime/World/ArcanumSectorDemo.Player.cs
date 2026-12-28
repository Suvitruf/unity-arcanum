using System;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // The world as the player's walk, body, use of things and pointer see it. What is public answers by itself, the rest is
    // passed on here.
    public sealed partial class ArcanumSectorDemo : IPlayerWorld, IPointerWorld
    {
        private const int BodyOfAirLine = 25; // intgame.mes: a body of air strikes nobody

        bool IDoorWorld.TrySpend(WorldObject actor, int points) => Combat.TrySpend(actor.EnsureCritter(), points);
        bool IUseWorld.IsWalledOff(Vector2Int from, WorldObject target) => MovementFor(_playerObject).WallCutsOff(from, target);
        bool IUseWorld.SightBlocked(Vector2Int from, Vector2Int to, WorldObject target) => SightBlocked(from, to, target);

        void IDoorWorld.SwingDoor(WorldObject door, bool opens)
        {
            Interaction.ToggleDoor(door, World, RefreshWalkabilityOverlay);
            NotifyPortalToggled(door, opens);
            if (opens) DoorCloser.Await(door, this);
        }

        bool IDoorWorld.IsDoorwayClear(WorldObject door) => !Combat.TurnBasedActive && !CritterAt(door.Tile);

        bool IPlayerWorld.ViewingCharacter => ViewingCharacter;
        bool IPlayerWorld.IsViewAtEdgeScroll => IsViewAtEdgeScroll;
        void IPlayerWorld.KeepWalkerInView() => KeepWalkerInView();
        bool IPlayerWorld.IsWeaponActionPending(WorldObject actor) => IsWeaponActionPending(actor);
        void IPlayerWorld.TrackPlayerAttack(WorldObject target) => TrackPlayerAttack(target);
        void IPlayerWorld.RefuseToAttack() => _messages.Hint(_texts.Interface(BodyOfAirLine));
        bool IPlayerWorld.TryWeaponAttack(WorldObject attacker, WorldObject target, Weapon weapon, SpriteFrameAnimator anim, int facing, Action onDone, Func<bool> canRepeat, HitLocation location)
            => TryWeaponAttack(attacker, target, weapon, anim, facing, onDone, canRepeat, location);

        bool IPointerWorld.LogPortals => LogPortals;
        Vector2Int IPointerWorld.LiveTileOf(WorldObject obj) => LiveTileOf(obj);

        WorldObject IPointerTargetWorld.CombatPcLeader(WorldObject obj) => CombatPcLeader(obj);
        bool IPointerTargetWorld.CanAimItemAt(WorldObject target) => CanAimItemAt(target);
        bool IPointerTargetWorld.CanAimSpellAt(WorldObject target, bool alt) => CanAimSpellAt(target, alt);
        void IPointerTargetWorld.RefuseAimAt(WorldObject target) => RefuseAimAt(target);
    }
}
