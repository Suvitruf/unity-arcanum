using System.Collections;
using Arcanum.Formats.Script;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What the spells ask of the world they work in: who stands where, and whatever only the world can do to
    /// them.</summary>
    internal interface ISpellWorld : IActorArt
    {
        LoadedMap Map { get; }

        /// <summary>The tile of the whole map at the origin of the scene. A save counts from the map's own.</summary>
        Vector2Int RenderOrigin { get; }

        /// <summary>A way to another map has been taken. The party has not left yet.</summary>
        bool IsLeaving { get; }

        bool IsUiOpen { get; }
        CombatManager Combat { get; }
        ICombatConditionHost Conditions { get; }

        /// <summary>The clock of whoever takes part. None before the world is there.</summary>
        WorldSimulation Simulation { get; }

        // ---- who and where ----
        WorldObject Player { get; }
        Critter LocalCritter { get; }

        /// <summary>What moves the player's character.</summary>
        PlayerController Walker { get; }

        Party Party { get; }
        WorldObject Find(string oid);

        /// <summary>The id of a thing, which it is given now if it had none.</summary>
        string IdentityOf(WorldObject obj);

        Vector2Int LiveTileOf(WorldObject obj);
        Vector2Int GlobalTileOf(WorldObject obj);
        int FacingOf(WorldObject critter);
        WorldObject LeaderOf(WorldObject npc);
        ActorTraversal MovementFor(WorldObject actor, bool ignoreCritters);
        bool IsWalkable(int x, int y);
        Vector2Int FindDisplacementTile(Vector2Int anchor, int maxDistance);

        // ---- things ----
        WorldObject Spawn(int prototype, Vector2Int tile, int palette);

        /// <summary>Takes a thing out of the game with all it holds, without a word to its scripts.</summary>
        void Remove(WorldObject obj);

        /// <summary>The end of a picture that destroys: the scripts of the thing may still save it.</summary>
        void CompleteDestruction(WorldObject obj);

        /// <summary>Writes one of the flag fields, with all that hangs on it.</summary>
        void WriteFlags(WorldObject obj, string field, uint flags);

        void DamageThing(WorldObject attacker, WorldObject responsible, WorldObject target, int[] damage, bool ranged,
            bool ignoresResistance = false, bool fullHealth = false);

        /// <summary>Whoever watches over a thing hears of it.</summary>
        void AlarmOwners(WorldObject offender, WorldObject property);

        /// <summary>Shows the caster what is known of a creature, a container or a thing.</summary>
        void Identify(Critter caster, WorldObject target);

        void ShowArt(WorldObject obj, uint art);
        void PutMissile(SpriteRenderer picture, Vector3 at);

        // ---- what is worn ----
        WorldObject WornItem(WorldObject holder, int slot);
        void WieldBest(WorldObject holder, int slot);
        void RefreshEquipment(WorldObject holder);

        // ---- creatures ----

        /// <summary>Puts a thing on another tile. Whatever it was about to do is over.</summary>
        void Warp(WorldObject obj, Vector2Int tile);

        void KnockDown(WorldObject critter);
        void SetConcealed(WorldObject critter, bool isConcealed);
        void Kill(Critter target, WorldObject killer);
        void CancelDecay(WorldObject body);
        void Relist(WorldObject body);
        void TellLifeChanged(WorldObject body, MaintainedSpell cause);
        void RestoreRevivedFollower(WorldObject body);
        void FloatOver(WorldObject over, string text, Color color);

        // ---- how they stand to each other ----
        int GetReaction(object npc, object pc);

        /// <param name="beforeControl">Counts for the time before the creature came under the will of another.</param>
        void AdjustReaction(WorldObject npc, WorldObject pc, int delta, bool beforeControl = false);

        bool FollowCritter(NpcCharacter npc, WorldObject leader, bool force, bool restoring = false);
        void DisbandFollower(NpcCharacter npc);
        void RespondToAttack(WorldObject attacker, WorldObject victim);
        void Engage(WorldObject npc, WorldObject attacker);
        void RememberCombatFocus(WorldObject actor, WorldObject target);
        void RememberAttack(WorldObject attacker, WorldObject victim, bool isAccidental);
        void EndHostility(WorldObject actor, WorldObject opponent);
        void StopAttacking(object obj);
        void FleeFrom(WorldObject npc, WorldObject danger);

        // ---- the way to other places ----
        int StartMapId { get; }
        bool CanTeleportFrom(WorldObject obj);

        /// <summary>Lets the player choose a place on the world map.</summary>
        void PickTeleport(Spell spell, WorldObject source);

        void QueueTeleport(WorldObject obj, int mapId, int x, int y);

        // ---- scripts ----
        ScriptFile ScriptOf(int number);
        bool RunScript(ScriptFile script, WorldObject triggerer, WorldObject attachee, Sap sap, int number);
        void RunTileScript(Vector2Int tile, WorldObject triggerer);

        /// <summary>Goes on with something from frame to frame, for as long as the world is there.</summary>
        void Run(IEnumerator steps);
    }
}
