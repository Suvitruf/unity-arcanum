using System;
using System.Collections.Generic;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // What the player's walk and the player's pointer need of the world. The world answers both
    // (ArcanumSectorDemo.Player.cs).

    /// <summary>For <see cref="PlayerController"/>.</summary>
    internal interface IPlayerWorld : IUseWorld, IBodyWorld
    {
        WorldState World { get; }
        CombatManager Combat { get; }
        Critter LocalCritter { get; }
        Saves.GameplaySettings Gameplay { get; }
        bool ViewingCharacter { get; }

        ActorTraversal MovementFor(WorldObject actor);
        bool IsWalkable(int gx, int gy);
        bool IsViewAtEdgeScroll { get; }
        void KeepWalkerInView();

        bool IsCastingSpell(Critter caster);
        bool IsThrowPending(WorldObject actor);
        bool IsWeaponActionPending(WorldObject actor);
        bool EnterCombatMode();
        void RefuseToAttack();
        void TrackPlayerAttack(WorldObject target);
        bool TryWeaponAttack(WorldObject attacker, WorldObject target, Weapon weapon, SpriteFrameAnimator anim, int facing,
            Action onDone = null, Func<bool> canRepeat = null, HitLocation location = HitLocation.Torso);
    }

    /// <summary>For <see cref="PlayerPointer"/>.</summary>
    internal interface IPointerWorld : IPointerTargetWorld
    {
        CombatManager Combat { get; }
        Critter LocalCritter { get; }
        bool IsUiOpen { get; }
        bool LogPortals { get; }

        Vector2Int WorldToTileRender(Vector3 world);
        Vector2Int LiveTileOf(WorldObject obj);

        bool IsAttackingParty(WorldObject npc);
        bool EnterCombatMode();
        void ToggleCombatMode();
        bool TryEndPlayerTurn();
        void RevealOnSecondaryClick(bool idle);

        void ResolveSpellAt(WorldObject target);
        void ResolveSpellAtTile(Vector2Int tile);
        bool AimedItemTakesTiles { get; }
        void ApplyItemAt(WorldObject target, bool leftControlHeld);
        void ApplyItemAtTile(Vector2Int tile);
        bool ApplySkillAt(WorldObject target, Vector2Int tile, bool controlHeld);
        bool ThrowSelectedItemAt(Vector2Int tile);

        bool OfferActions(Vector2 screenPoint, string title, IReadOnlyList<UI.TouchAction> actions);
    }
}
