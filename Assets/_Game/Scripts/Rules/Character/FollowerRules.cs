using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>Native AI_FOLLOW_* results, retained in engine order for dialog refusal selection.</summary>
    public enum FollowResult { Ok, TooGood, TooBad, Dislike, AlreadyInGroup, LimitReached, NotAllowed, LowLevel }

    /// <summary>Follower ownership and admission rules from critter.c and ai.c. Direct follower lists
    /// are supplied by the world; waiting NPCs retain a leader pointer but are absent from that list.</summary>
    public static class FollowerRules
    {
        public const int ForcedFollower = 0x00000400;
        public const int Familiar = 0x00008000;
        public const uint Summoned = 0x00004000;
        public const uint MindControlled = 0x08000000;

        // Retail ai_is_stronger (0x4ABEB0) selects a single gap from the target's level.
        public static bool StrongerTarget(int actorLevel, int targetLevel)
            => targetLevel >= actorLevel + (targetLevel < 20 ? 10 : targetLevel < 40 ? 5 : 0);

        public static WorldObject PcLeader(WorldObject obj, Func<WorldObject, WorldObject> leaderOf)
        {
            if (!obj || obj.Type != ObjectType.Npc || leaderOf == null) return null;
            var seen = new HashSet<WorldObject>();
            while (obj && seen.Add(obj))
            {
                obj = leaderOf(obj);
                if (obj && obj.Type == ObjectType.Pc) return obj;
            }
            return null;
        }

        /// <summary>Native object_list_all_followers: all immediate followers, followed by each one's
        /// complete descendant list. Malformed cyclic graphs terminate and never return the root.</summary>
        public static IEnumerable<WorldObject> AllFollowers(WorldObject leader,
            Func<WorldObject, IEnumerable<WorldObject>> directFollowers)
        {
            if (!leader || directFollowers == null) yield break;
            var seen = new HashSet<WorldObject> { leader };
            foreach (WorldObject follower in Descendants(leader, directFollowers, seen)) yield return follower;
        }

        private static IEnumerable<WorldObject> Descendants(WorldObject leader,
            Func<WorldObject, IEnumerable<WorldObject>> directFollowers, HashSet<WorldObject> seen)
        {
            var direct = new List<WorldObject>();
            IEnumerable<WorldObject> followers = directFollowers(leader);
            if (followers != null)
                foreach (WorldObject follower in followers)
                    if (follower && seen.Add(follower)) direct.Add(follower);
            foreach (WorldObject follower in direct) yield return follower;
            foreach (WorldObject follower in direct)
                foreach (WorldObject descendant in Descendants(follower, directFollowers, seen)) yield return descendant;
        }

        /// <summary>critter_num_followers excludes only ONF_FORCED_FOLLOWER. Death/off/wait flags are
        /// not extra filters; membership is determined by the leader's actual direct array.</summary>
        public static int CountFollowers(IEnumerable<WorldObject> followers, bool excludeForced = true)
        {
            int count = 0;
            if (followers != null)
                foreach (WorldObject follower in followers)
                    if (follower && (!excludeForced || (follower.NpcFlags & ForcedFollower) == 0)) count++;
            return count;
        }

        /// <summary>SCT_OBJ_HAS_MAX_FOLLOWERS is true for every non-PC, not just critters.</summary>
        public static bool HasMaximumFollowers(WorldObject obj, IEnumerable<WorldObject> directFollowers)
        {
            if (!obj || obj.Type != ObjectType.Pc) return true;
            int maximum = DerivedStats.MaxFollowers(obj.EnsureCritter());
            return maximum == 0 || CountFollowers(directFollowers) >= maximum;
        }

        public static bool HasBadAssociates(WorldObject obj, Func<WorldObject, WorldObject> leaderOf,
            Func<WorldObject, IEnumerable<WorldObject>> directFollowers)
        {
            if (!obj) return false;
            WorldObject pc = obj.Type == ObjectType.Pc ? obj : PcLeader(obj, leaderOf);
            if (!pc) return false;
            foreach (WorldObject associate in AllFollowers(pc, directFollowers))
                if ((associate.SpellFlags & Summoned) != 0
                    && (associate.NpcFlags & Familiar) == 0
                    && (associate.CritterFlags & WorldObject.OcfAnimal) == 0
                    && !associate.Off && (associate.ObjectFlags & 0x00000102u) == 0) return true;
            return false;
        }

        /// <summary>Native ai_check_follow (ai.c:3127), including the original bypass order.
        /// A forced join bypasses this function; dialog's force option only ignores the capacity gate
        /// during its preliminary check. Alignment and reaction are the caller's effective values.</summary>
        public static FollowResult CheckFollow(WorldObject follower, WorldObject leader, WorldObject currentLeader,
            WorldObject mindController, bool hasPcLeader, AiParams parameters, int reaction,
            int followerAlignment, int leaderAlignment, int directFollowerCount, bool ignoreCharismaLimits = false)
        {
            Critter npc = follower ? follower.EnsureCritter() : null;
            Critter pc = leader ? leader.EnsureCritter() : null;
            if (npc == null || pc == null) return FollowResult.NotAllowed;
            if ((follower.SpellFlags & MindControlled) != 0
                && (mindController ? mindController == leader : hasPcLeader)) return FollowResult.Ok;
            if (pc.Skills.BasicTraining(BasicSkill.Persuasion) >= SkillTraining.Master) return FollowResult.Ok;
            if (currentLeader && currentLeader != leader && currentLeader.EnsureCritter() is Critter previous
                && pc.Stats.Effective(Stat.Charisma) <= previous.Stats.Effective(Stat.Charisma)) return FollowResult.AlreadyInGroup;
            if ((follower.NpcFlags & ForcedFollower) != 0) return FollowResult.Ok;
            int[] values = (parameters ?? AiParamsTable.DefaultRow).Values;
            if (reaction <= values[5]) return FollowResult.Dislike;
            if (leaderAlignment > followerAlignment)
            {
                if (leaderAlignment - followerAlignment > values[6]) return FollowResult.TooGood;
            }
            else if (followerAlignment - leaderAlignment > values[7]) return FollowResult.TooBad;
            if (npc.Level >= pc.Level + values[8]) return FollowResult.LowLevel;
            if (!ignoreCharismaLimits)
            {
                int maximum = DerivedStats.MaxFollowers(pc);
                if (maximum == 0) return FollowResult.NotAllowed;
                if (directFollowerCount >= maximum) return FollowResult.LimitReached;
            }
            return FollowResult.Ok;
        }

        private const int WarningReactionMargin = 20;   // ai.c:3239 — warn this far above the leaving threshold
        private const int WarningAlignmentMargin = 100; // ai.c:3247 — warn this far short of the alignment limit

        /// <summary>Native ai_check_leader (ai.c:3206, 0x4ADB50): the warning a follower gives when its
        /// leader has drifted close to what would make it leave. It never makes the follower leave —
        /// that is <see cref="CheckFollow"/> on the follower's tick. The three reason bits are consumed
        /// before anything else; each test applies only to the reason that was raised. Alignment and
        /// reaction are the caller's effective values.</summary>
        public static FollowResult CheckLeader(WorldObject follower, WorldObject leader, WorldObject mindController,
            bool hasPcLeader, AiParams parameters, int reaction, int followerAlignment, int leaderAlignment)
        {
            if (!follower || !leader) return FollowResult.Ok;
            uint reasons = follower.CritterFlags2 & WorldObject.Ocf2CheckLeaderReasons;
            follower.CritterFlags2 &= ~WorldObject.Ocf2CheckLeaderReasons;

            if ((follower.SpellFlags & MindControlled) != 0
                && (mindController ? mindController == leader : hasPcLeader)) return FollowResult.Ok;
            Critter pc = leader.EnsureCritter();
            if (pc != null && pc.Skills.BasicTraining(BasicSkill.Persuasion) >= SkillTraining.Master) return FollowResult.Ok;
            if ((follower.NpcFlags & ForcedFollower) != 0) return FollowResult.Ok;

            int[] values = (parameters ?? AiParamsTable.DefaultRow).Values;
            if ((reasons & WorldObject.Ocf2CheckReactionBad) != 0 && reaction <= values[5] + WarningReactionMargin)
                return FollowResult.Dislike;
            if (leaderAlignment > followerAlignment)
            {
                if ((reasons & WorldObject.Ocf2CheckAlignGood) != 0
                    && leaderAlignment - followerAlignment > values[6] - WarningAlignmentMargin) return FollowResult.TooGood;
            }
            else if ((reasons & WorldObject.Ocf2CheckAlignBad) != 0
                     && followerAlignment - leaderAlignment > values[7] - WarningAlignmentMargin)
            {
                return FollowResult.TooBad;
            }

            return FollowResult.Ok;
        }

        /// <summary>The line range a follower speaks when it will not follow — refusing to join, and
        /// leaving (dialog_copy_npc_wont_follow_msg, dialog.c:751). 0 = nothing to say.</summary>
        public static int WontFollowLineRange(FollowResult reason) => reason switch
        {
            FollowResult.TooGood => 1600,
            FollowResult.TooBad => 1700,
            FollowResult.Dislike => 1800,
            FollowResult.AlreadyInGroup => 2600,
            FollowResult.LimitReached => 2700,
            FollowResult.NotAllowed => 2800,
            FollowResult.LowLevel => 2900,
            _ => 0,
        };

        /// <summary>The line range of a leader-check warning (dialog_copy_npc_warning_follow_msg,
        /// dialog.c:999). 0 = nothing to say.</summary>
        public static int WarningLineRange(FollowResult reason) => reason switch
        {
            FollowResult.TooGood => 5200,
            FollowResult.TooBad => 5300,
            FollowResult.Dislike => 5400,
            _ => 0,
        };
    }
}
