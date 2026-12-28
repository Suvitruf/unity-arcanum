using System;
using Arcanum.Formats.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>How one auto-level purchase ended (level.c handlers).</summary>
    public enum AutoLevelResult
    {
        Ok,
        /// <summary>Out of character points — the rule stops here and resumes from its start next time.</summary>
        InsufficientPoints,
        /// <summary>The purchase is impossible right now (stat cap, level too low) — skip to the next entry.</summary>
        UpdateFailed,
    }

    /// <summary>
    /// Where a critter's spell-college levels live. The player keeps a spell book; an NPC keeps the
    /// engine's <c>OBJ_F_CRITTER_SPELL_TECH_IDX</c> array on its body, so the caller supplies the storage.
    /// </summary>
    public sealed class AutoLevelSpells
    {
        /// <summary>The number of spells known in a college (0–5).</summary>
        public Func<int, int> CollegeLevel;
        /// <summary>Stores a college's new level after a spell is added.</summary>
        public Action<int, int> SetCollegeLevel;
        /// <summary>The willpower a spell needs: (college, rank 1–5) → minimum.</summary>
        public Func<int, int, int> MinWillpower;
        public Func<int, Magick.Spell> ResolvePlayerSpell;
    }

    /// <summary>
    /// The engine's automatic levelling (level.c): followers gain levels with the player
    /// (<c>update_follower_level</c>, 0x4A6CB0) and spend the character points through their auto-level
    /// scheme (<c>auto_level_apply</c>, 0x4A7030). Followers never earn experience themselves.
    /// </summary>
    public static class AutoLevel
    {
        /// <summary><c>stat_level_max(STAT_LEVEL)</c>; under retail's limit a critter never reaches it (the
        /// last level awarded is 50).</summary>
        public const int MaxLevel = 51;

        private const int SpellMinIntelligence = 5; // magictech_min_intelligence: the same for every spell
        private const int SpellsPerCollege = 5;
        private const int StatMagickPoints = 22, StatTechPoints = 23;

        /// <summary>
        /// The level a follower moves to when the player goes from <paramref name="oldPcLevel"/> to
        /// <paramref name="newPcLevel"/>. A follower at or below the player's old level gains the same number
        /// of levels (the gap is kept); one above it is only pulled up when the player overtakes it. Never
        /// lowers: a result not above <paramref name="current"/> means "no change".
        /// <paramref name="isUnlimited"/> lifts retail's limit (<c>GameplaySettings.NoLevelLimit</c>).
        /// </summary>
        public static int FollowerLevel(int current, int oldPcLevel, int newPcLevel, bool isUnlimited = false)
        {
            if (!isUnlimited && current >= MaxLevel) return current;
            int next = current <= oldPcLevel ? newPcLevel + current - oldPcLevel : newPcLevel;
            if (!isUnlimited && next >= MaxLevel) next = MaxLevel - 1;
            return next > current ? next : current;
        }

        /// <summary>
        /// Levels a follower after the player's level changed and spends the new points through its scheme.
        /// True when the follower gained at least one level.
        /// </summary>
        public static bool LevelFollower(Critter follower, int oldPcLevel, int newPcLevel, int scheme,
            AutoLevelSchemes schemes, AutoLevelSpells spells, bool isUnlimited = false)
        {
            if (follower == null) return false;
            int current = follower.Level;
            int next = FollowerLevel(current, oldPcLevel, newPcLevel, isUnlimited);
            if (next <= current) return false;
            follower.Level = next;
            follower.Stats.RecalculateDerived(next);
            follower.UnspentPoints += LevelTable.BonusPoints(current, next);
            Apply(follower, scheme, schemes, spells, isNpc: true);
            follower.RecomputeDerived();
            return true;
        }

        /// <summary>
        /// Spends unspent points through a scheme. With scheme 0 nothing is bought and the points stay. An
        /// NPC whose own scheme is fully satisfied continues with the standard NPC scheme. Returns whether
        /// the last rule walked was completed.
        /// </summary>
        public static bool Apply(Critter critter, int scheme, AutoLevelSchemes schemes, AutoLevelSpells spells, bool isNpc,
            Action<AutoLevelKind, int, int> record = null)
        {
            if (critter == null || scheme == 0) return false;
            AutoLevelRule rule = schemes?.Rule(scheme);
            if (rule == null) return false;
            bool done = ProcessRule(critter, rule, spells, record);
            if (done && isNpc)
            {
                AutoLevelRule standard = schemes.Rule(AutoLevelSchemes.StandardNpcScheme);
                if (standard != null) done = ProcessRule(critter, standard, spells);
            }
            return done;
        }

        /// <summary>Walks a rule left to right. Only running out of points stops it; an entry that cannot
        /// be bought is skipped, so later entries may be bought before an earlier blocked one.</summary>
        public static bool ProcessRule(Critter critter, AutoLevelRule rule, AutoLevelSpells spells,
            Action<AutoLevelKind, int, int> record = null)
        {
            foreach (AutoLevelEntry entry in rule.Entries)
            {
                AutoLevelResult result;
                switch (entry.Kind)
                {
                    case AutoLevelKind.Stat: result = RaiseStat(critter, (Stat)entry.Index, entry.Target, record); break;
                    case AutoLevelKind.BasicSkill: result = RaiseBasicSkill(critter, (BasicSkill)entry.Index, entry.Target, record); break;
                    case AutoLevelKind.TechSkill: result = RaiseTechSkill(critter, (TechSkill)entry.Index, entry.Target, record); break;
                    case AutoLevelKind.College: result = RaiseCollege(critter, entry.Index, entry.Target, spells, record); break;
                    case AutoLevelKind.Tech: result = RaiseTech(critter, entry.Index, entry.Target, record); break;
                    default: result = RaiseMisc(critter, entry.Index, entry.Target, record); break;
                }
                if (result == AutoLevelResult.InsufficientPoints) return false;
            }
            return !rule.StopsAtUnknownToken;
        }

        // auto_level_stat, 0x4A75E0. Every step compares the BASE value — checked against the retail
        // disassembly (stat_base_get at 0x4A763F). arcanum-ce re-reads the effective level there, which
        // would mis-buy a stat carrying an item/effect adjustment; that is a decompilation slip.
        private static AutoLevelResult RaiseStat(Critter c, Stat stat, int target,
            Action<AutoLevelKind, int, int> record)
        {
            int current = c.Stats.Base(stat);
            while (current < target)
            {
                int next = current + 1;
                int cost = Advancement.StatCost(next);
                if (cost > c.UnspentPoints) return AutoLevelResult.InsufficientPoints;
                int allowed = Math.Min(next, RaceCaps.MaxStat(RaceOf(c), stat));
                if (allowed < next) return AutoLevelResult.UpdateFailed; // at the racial cap; nothing is spent
                c.Stats.SetBase(stat, allowed);
                c.RecomputeDerived();
                c.UnspentPoints -= cost;
                current = c.Stats.Base(stat);
                record?.Invoke(AutoLevelKind.Stat, (int)stat, c.Stats.Effective(stat));
            }
            return AutoLevelResult.Ok;
        }

        // auto_level_basic_skill, 0x4A76B0: the target is the effective skill LEVEL (4 per point). A point
        // the governing stat does not allow yet buys one point of that stat instead, then retries.
        private static AutoLevelResult RaiseBasicSkill(Critter c, BasicSkill skill, int target,
            Action<AutoLevelKind, int, int> record)
        {
            int current = Advancement.SkillLevel(c, skill);
            while (current < target)
            {
                if (Advancement.SkillCost > c.UnspentPoints) return AutoLevelResult.InsufficientPoints;
                int points = c.Skills.Basic(skill) + Advancement.SkillCost;
                Stat governing = Advancement.GoverningStat(skill);
                if (SkillPointsAllowed(c, points, governing))
                {
                    c.Skills.SetBasic(skill, points);
                    c.UnspentPoints -= Advancement.SkillCost;
                    current = Advancement.SkillLevel(c, skill);
                    record?.Invoke(AutoLevelKind.BasicSkill, (int)skill, current);
                }
                else
                {
                    AutoLevelResult result = RaiseStat(c, governing, c.Stats.Base(governing) + 1, record);
                    if (result != AutoLevelResult.Ok) return result;
                }
            }
            return AutoLevelResult.Ok;
        }

        // auto_level_tech_skill, 0x4A77A0 — same shape; tech skill points also count as tech points.
        private static AutoLevelResult RaiseTechSkill(Critter c, TechSkill skill, int target,
            Action<AutoLevelKind, int, int> record)
        {
            int current = Advancement.SkillLevel(c, skill);
            while (current < target)
            {
                if (Advancement.SkillCost > c.UnspentPoints) return AutoLevelResult.InsufficientPoints;
                int points = c.Skills.Tech(skill) + Advancement.SkillCost;
                Stat governing = Advancement.GoverningStat(skill);
                if (SkillPointsAllowed(c, points, governing))
                {
                    int techPoints = c.BaseTechPoints;
                    c.Skills.SetTech(skill, points);
                    c.SetAptitudePoints(StatTechPoints, techPoints + Advancement.SkillCost);
                    c.UnspentPoints -= Advancement.SkillCost;
                    current = Advancement.SkillLevel(c, skill);
                    record?.Invoke(AutoLevelKind.TechSkill, (int)skill, current);
                }
                else
                {
                    AutoLevelResult result = RaiseStat(c, governing, c.Stats.Base(governing) + 1, record);
                    if (result != AutoLevelResult.Ok) return result;
                }
            }
            return AutoLevelResult.Ok;
        }

        // basic_skill_points_set / tech_skill_points_set: rejected when the new level would exceed what
        // the governing stat allows.
        private static bool SkillPointsAllowed(Critter c, int points, Stat governing)
            => 4 * points <= Advancement.MaxSkillLevelForStat(c.Stats.Effective(governing));

        // auto_level_spell, 0x4A7890: the target is the number of spells known in the college. A spell the
        // critter is too low-level for is skipped; one it lacks the mind for buys intelligence or willpower.
        private static AutoLevelResult RaiseCollege(Critter c, int college, int target, AutoLevelSpells spells,
            Action<AutoLevelKind, int, int> record)
        {
            if (spells?.CollegeLevel == null || (spells.SetCollegeLevel == null && spells.ResolvePlayerSpell == null))
                return AutoLevelResult.UpdateFailed;
            int current = spells.CollegeLevel(college);
            while (current < target)
            {
                if (1 > c.UnspentPoints) return AutoLevelResult.InsufficientPoints;
                int rank = current + 1;
                int minLevel = rank <= SpellsPerCollege ? Advancement.SpellMinLevel[rank - 1] : int.MaxValue;
                int minWillpower = rank <= SpellsPerCollege && spells.MinWillpower != null
                    ? spells.MinWillpower(college, rank)
                    : 0;
                bool learnable = rank <= SpellsPerCollege
                    && minLevel <= c.Level
                    && SpellMinIntelligence <= c.Stats.Effective(Stat.Intelligence)
                    && minWillpower <= c.Stats.Effective(Stat.Willpower);
                if (learnable)
                {
                    if (spells.ResolvePlayerSpell != null)
                    {
                        Magick.Spell spell = spells.ResolvePlayerSpell(college * SpellsPerCollege + rank - 1);
                        if (!Advancement.TryLearnSpell(c, spell)) return AutoLevelResult.UpdateFailed;
                    }
                    else
                    {
                        c.SetAptitudePoints(StatMagickPoints, c.BaseMagickPoints + 1);
                        spells.SetCollegeLevel(college, rank);
                        c.UnspentPoints -= 1;
                    }
                    current = rank;
                    continue;
                }

                if (minLevel > c.Level) return AutoLevelResult.UpdateFailed;
                Stat lacking = SpellMinIntelligence > c.Stats.Effective(Stat.Intelligence) ? Stat.Intelligence : Stat.Willpower;
                AutoLevelResult result = RaiseStat(c, lacking, c.Stats.Base(lacking) + 1, record);
                if (result != AutoLevelResult.Ok) return result;
            }
            return AutoLevelResult.Ok;
        }

        // auto_level_tech, 0x4A79C0: the target is the degree. A degree the critter is not smart enough
        // for buys intelligence instead.
        private static AutoLevelResult RaiseTech(Critter c, int tech, int target,
            Action<AutoLevelKind, int, int> record)
        {
            int current = c.TechDegrees[tech];
            while (current < target)
            {
                int next = current + 1;
                int cost = next < Advancement.TechDegreeCount ? Advancement.TechDegreeCost[next] : 1;
                if (cost > c.UnspentPoints) return AutoLevelResult.InsufficientPoints;
                bool allowed = next < Advancement.TechDegreeCount
                    && Advancement.TechDegreeMinIntelligence[next] <= c.Stats.Effective(Stat.Intelligence);
                if (allowed)
                {
                    c.SetAptitudePoints(StatTechPoints, c.BaseTechPoints + cost); // tech_degree_inc
                    c.TechDegrees[tech] = next;
                    c.UnspentPoints -= cost;
                    current = next;
                    record?.Invoke(AutoLevelKind.Tech, tech, current);
                }
                else
                {
                    AutoLevelResult result = RaiseStat(c, Stat.Intelligence, c.Stats.Base(Stat.Intelligence) + 1, record);
                    if (result != AutoLevelResult.Ok) return result;
                }
            }
            return AutoLevelResult.Ok;
        }

        // auto_level_misc, 0x4A7AA0: the target is the effective max hit points / max fatigue; one point
        // buys four of either. As in the engine, the point field is raised before the result is checked.
        private static AutoLevelResult RaiseMisc(Critter c, int type, int target,
            Action<AutoLevelKind, int, int> record)
        {
            bool hitPoints = type == 0;
            int current = hitPoints ? c.Stats.MaxHp : c.Stats.MaxFatigue;
            while (current < target)
            {
                if (c.UnspentPoints < 1) return AutoLevelResult.InsufficientPoints;
                if (hitPoints) c.Stats.HpPts++;
                else c.Stats.FatiguePts++;
                c.RecomputeDerived();
                int now = hitPoints ? c.Stats.MaxHp : c.Stats.MaxFatigue;
                if (now < current + 1) return AutoLevelResult.UpdateFailed;
                c.UnspentPoints -= 1;
                current = now;
                record?.Invoke(AutoLevelKind.Misc, type, now);
            }
            return AutoLevelResult.Ok;
        }

        // An NPC's race lives in its authored stat array (STAT_RACE); only the eight playable races have
        // their own stat caps here.
        private static Race RaceOf(Critter c)
        {
            const int StatRace = 27;
            int[] authored = c.Body ? c.Body.StatBase : null;
            if (c is NpcCharacter && authored != null && authored.Length > StatRace
                && authored[StatRace] >= (int)Race.Human && authored[StatRace] <= (int)Race.HalfOgre)
                return (Race)authored[StatRace];
            return c.Race;
        }
    }
}
