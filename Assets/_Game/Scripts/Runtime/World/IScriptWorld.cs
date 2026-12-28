using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Script;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What <see cref="ScriptHost"/> passes on to the world: whatever moves, fights, appears or goes there.</summary>
    public interface IScriptWorld : IKosWorld
    {
        /// <summary>The clock of the game. None in a test.</summary>
        TimeOfDay Clock { get; }

        /// <summary>A kill by a script's damage counts for whoever set the script off, if the player chose so.</summary>
        bool CreditsScriptedKills { get; }

        // ---- who and where ----
        object[] ResolveFocus(int sfoType, int sfoValue, ScriptContext ctx);
        bool HasNearbyPlayer(object triggerer);
        Vector2Int GlobalTileOf(WorldObject obj);
        int AreaOfObject(WorldObject obj);
        WorldObject DialogSpeaker { get; }
        WorldObject LeaderOf(WorldObject npc);
        bool IsDying(WorldObject critter);
        bool HasBadAssociates(WorldObject critter);
        bool HasMaximumFollowers(WorldObject critter);
        bool MayUnlockPortal(WorldObject actor, WorldObject portal, int direction);
        bool MayOpenContainer(WorldObject actor, WorldObject container);
        int GetReaction(object npc, object pc);
        int GetScrollDistance();

        // ---- creatures ----
        void ActionMoveTo(object obj, int x, int y, bool run);
        void ActionWaitForLeader(object obj);
        void ActionUseItem(object source, object item, object target, int skill, int modifier);
        void ActionStealCoins(object thief, object victim);
        bool FollowCritter(NpcCharacter npc, WorldObject leader, bool force, bool restoring = false);
        void DisbandFollower(NpcCharacter npc);

        /// <summary>An NPC goes for the other as if it had been struck by it, and calls nobody to help. A player only stops
        /// hiding.</summary>
        void TurnOn(WorldObject being, WorldObject enemy);

        void StopAttacking(object obj);
        void Kill(WorldObject critter);

        /// <summary>A creature whose hit points are gone dies.</summary>
        void DieOfDamage(WorldObject critter, WorldObject killer);

        void DamageObstacle(WorldObject obstacle, int[] damage, bool ignoresResistance);
        void HoldDown(WorldObject critter);
        void PerformAnimation(object obj, int anim);
        void SetRotation(object obj, int rotation);
        void AdjustReaction(object npc, object pc, int delta);
        void AwardQuestXp(int level);
        void CastSpellWithOptions(object source, int spell, object target, bool free, bool unresistable);

        // ---- things ----
        void TogglePortal(WorldObject portal);
        void SetLocked(object obj, bool locked);
        void SwitchOff(WorldObject obj, bool isOff);
        void DestroyObject(object obj);
        object TransformToProto(object obj, int basicPrototype);
        void CreateObject(int basicPrototype, object nearObj);
        void CreateItem(int proto, object parent);
        void ToggleMonsterGenerator(int id);
        bool MonsterGeneratorDisabled(int id);

        // ---- the place ----
        void Teleport(object obj, int mapId, int x, int y);
        void ToggleSectorBlocked(int x, int y);
        bool SectorIsBlocked(int x, int y);
        void UnfogTownmap(int map);
        void SetScheme(int music, int ambient);

        // ---- scripts and what they say ----
        ScriptFile GetScript(int number);
        void RunObjectScript(object triggerer, object attachee, int sap, int line);
        void SetSapScript(object obj, int sap, int number);
        void ScheduleScriptCall(int scriptNum, int line, object triggerer, object attachee, int seconds, bool atTimeOfDay);
        void RemoveScriptCall(int scriptNum, object attachee);
        void StartDialog(object obj, int dialogLine, int scriptNum, int scriptLine);
        void SayLine(WorldObject speaker, int scriptNum, int line);
        void PrintLine(WorldObject speaker, int scriptNum, int line, int messageKind);
        void FloatNewspaperHeadline(object npc);
        void ShowWritten(object pc, int writtenType, int number);
        void StartSchematicUi(object crafter);

        // ---- the screen ----
        void Fade(int seconds, int soundId, int movieId, int delaySeconds);
        void FadeAndTeleport(int seconds, int soundId, int movieId, object obj, int mapId, int x, int y);
        void QueueSlide(int slide);
        void EndGameAndPlaySlides();
    }
}
