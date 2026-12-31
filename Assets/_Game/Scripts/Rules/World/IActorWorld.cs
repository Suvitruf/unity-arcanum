using System;
using Arcanum.Formats.Art;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // What those who move the creatures need of the world, each only its own part. The world answers all of them
    // (ArcanumSectorDemo.Actors.cs).

    /// <summary>For <see cref="WorldObject"/>: the picture of a thing by its art.</summary>
    public interface IObjectPictures
    {
        Sprite PictureOf(WorldObject obj);
    }

    /// <summary>The clips of creatures.</summary>
    public interface IActorArt
    {
        bool TryLoadCombatAnim(uint artId, out Sprite[] frames, out float fps);
        bool TryLoadCombatAnim(uint artId, out Sprite[] frames, out float fps, out ArtFrame[] motion);
        bool TryLoadCombatAnim(uint artId, out Sprite[] frames, out float fps, out ArtFrame[] motion, out int actionFrame);
    }

    /// <summary>For everybody who makes a creature do something.</summary>
    public interface IActorWorld : IActorArt
    {
        /// <summary>False once the world is gone. Its creatures may outlive it by a moment.</summary>
        bool IsThere { get; }

        WorldState World { get; }
        CombatManager Combat { get; }
        WorldObject Player { get; }
        Vector2Int PlayerTile { get; }
        bool IsChangingMap { get; }
        bool IsUiOpen { get; }

        /// <summary>True while a modal window (not a dialog) holds the world still. Movement goals use
        /// this instead of <see cref="IsUiOpen"/> so a critter that is not party to the open conversation
        /// keeps walking/wandering under it, as the engine's own goals do — only the player and the one
        /// spoken to have theirs dropped explicitly (<c>sub_424070</c>, dialog_ui.c, retail 0x567460).</summary>
        bool IsUiOpenApartFromDialog { get; }
        Pathfinding.NpcSearchBudget NpcPathBudget { get; }

        ActorTraversal MovementFor(WorldObject actor);

        /// <summary>A creature that sleeps, hides or fidgets gives that up first.</summary>
        void BeginNpcAction(WorldObject actor, SpriteFrameAnimator animator = null);

        bool IsNpcPickupPending(WorldObject actor);
        float NpcDecisionDelay(WorldObject actor);
        void LearnNpcSpells(WorldObject actor);
        bool ProcessCombatAiDecision(WorldObject actor);
        void RecordCombatAction(WorldObject actor, string verb, WorldObject target, Vector2Int tile, int detail = 0);
    }

    /// <summary>For <see cref="FollowerController"/>.</summary>
    public interface IFollowerWorld : IFighterWorld
    {
        float AiTickSeconds(int tilesFromPlayer);
        void CheckFollowerLoyalty(WorldObject body);
        void RegisterCombatFollower(FollowerController follower, bool active);
    }

    /// <summary>For <c>ScriptedSkillController</c>.</summary>
    public interface IErrandWorld : IActorWorld
    {
        int FacingOf(WorldObject critter);
        Vector2Int WorldToTileRender(Vector3 world);
        WorldObject PickupDestination(WorldObject item);
        void EndNpcPickup(WorldObject actor);
    }

    /// <summary>For <see cref="NpcCombatant"/>.</summary>
    public interface IFighterWorld : IActorWorld
    {
        void TrackCombatant(NpcCombatant brain, bool active);
        void ReleaseCombatant(WorldObject npc);
        Formats.World.AiParams AiParamsFor(WorldObject npc);
        string SpellObjectIdentity(WorldObject obj);
        bool IsWalkable(int gx, int gy);

        bool HasExtraordinaryLeader(WorldObject actor);
        bool ShouldFlee(WorldObject actor, WorldObject target);
        bool ValidCombatFocus(WorldObject actor, WorldObject target);
        WorldObject SelectCombatFocus(WorldObject actor);
        WorldObject ChooseCombatTarget(WorldObject actor, WorldObject current, WorldObject challenger);
        void RememberCombatFocus(WorldObject actor, WorldObject target);

        bool IsCastingSpell(Critter caster);
        bool IsThrowPending(WorldObject actor);
        bool ChooseCombatMagic(Critter actor, WorldObject enemy, out NpcMagicAction action);
        bool ChooseFleeMagic(Critter caster, out Spell spell, out WorldObject item);
        bool PerformNpcMagic(Critter actor, NpcMagicAction action);
        bool CheckNpcWield(WorldObject actor, WorldObject target);
        bool TryAiGrenade(WorldObject actor, WorldObject target);
        bool TryStartNpcPickup(WorldObject actor);
        bool TryWeaponAttack(WorldObject attacker, WorldObject target, Weapon weapon, SpriteFrameAnimator anim, int facing,
            Action onDone = null, Func<bool> canRepeat = null, HitLocation location = HitLocation.Torso);
    }

    /// <summary>For <see cref="ActorTraversal"/>.</summary>
    public interface ITraversalWorld : IActorArt, IDoorWorld
    {
        WorldState World { get; }
        CombatManager Combat { get; }
        WorldObject Player { get; }
        Vector2Int PlayerTile { get; }
        Action<WorldObject> FootDown { get; }
        Formats.World.AiParams AiParamsFor(WorldObject npc);
        bool RunAttachedScript(WorldObject triggerer, WorldObject attachee, Formats.Script.Sap sap, WorldObject extra = null);
        bool RunNpcStepScript(WorldObject actor, Vector2Int tile);
        bool SpotFloorTrap(WorldObject actor, Vector2Int tile);

        /// <summary>Ice: whether whoever has stepped on this tile falls on it.</summary>
        bool Slips(WorldObject actor, Vector2Int tile);

        void KnockDown(WorldObject actor);
        RouteCosts RouteCostsFor(WorldObject actor, bool useMovementFlags = true);
        bool SceneryHasFireGoal(WorldObject scenery);
        void RecordCombatAction(WorldObject actor, string verb, WorldObject target, Vector2Int tile, int detail = 0);
    }

    /// <summary>For <see cref="DoorGoal"/> and <see cref="DoorCloser"/>: what comes of opening a door.</summary>
    public interface IDoorWorld
    {
        bool MayUnlockPortal(WorldObject actor, WorldObject door, int direction);
        bool TrySpend(WorldObject actor, int points);
        bool RunUseScript(WorldObject obj, WorldObject triggerer);
        void SwingDoor(WorldObject door, bool opens);
        bool IsDoorwayClear(WorldObject door);
        void RattleLock(WorldObject door);
    }

    /// <summary>What everybody asks who works for the player's character.</summary>
    public interface IHeroWorld
    {
        WorldObject Player { get; }
        bool CombatEngaged { get; }
    }

    /// <summary>For <see cref="PlayerBody"/>.</summary>
    public interface IBodyWorld : IHeroWorld, IActorArt
    {
    }

    /// <summary>For <see cref="PlayerUse"/>: what comes of using a thing.</summary>
    public interface IUseWorld : IHeroWorld, IDoorWorld
    {
        Vector2Int PlayerTile { get; }

        bool IsWalledOff(Vector2Int from, WorldObject target);
        bool SightBlocked(Vector2Int from, Vector2Int to, WorldObject target);

        bool TalkGoalAllows(WorldObject npc);
        void StartDialog(WorldObject npc);
        void UseBed(WorldObject bed);
        void OpenContainerAsPlayer(WorldObject container);
        void LootBodyAsPlayer(WorldObject body);
        void PickUpItem(WorldObject item);
    }

    /// <summary>For <see cref="AiKos"/>: who sees, hears, leads and hates whom.</summary>
    public interface IKosWorld
    {
        WorldObject Player { get; }
        Critter LocalCritter { get; }
        Formats.World.AiParams AiParamsFor(WorldObject npc);
        WorldObject CombatPcLeader(WorldObject obj);
        WorldObject FocusLeader(WorldObject obj);
        int FacingOf(WorldObject critter);
        Vector2Int LiveTile(WorldObject critter);
        KosReason GuardKos(WorldObject actor, WorldObject target);
        bool IsCombatDecoy(WorldObject actor, WorldObject target);
        bool ValidCombatFocus(WorldObject actor, WorldObject target);
        int ProwlingAdvantage(WorldObject prowler, WorldObject observer, bool seeing);
        bool SightBlocked(Vector2Int from, Vector2Int to, WorldObject target);
        int SoundCostBetween(Vector2Int from, Vector2Int to);
        bool RunWillKosScript(WorldObject npc, WorldObject target);
    }

    /// <summary>For <c>IsoCameraController</c>.</summary>
    public interface ICameraWorld
    {
        bool IsThere { get; }
        Saves.GameplaySettings Gameplay { get; }
        WorldObject Player { get; }
        int SectorRadius { get; }
        bool CanScrollAtEdge { get; }
        int GetScrollDistance();
    }
}
