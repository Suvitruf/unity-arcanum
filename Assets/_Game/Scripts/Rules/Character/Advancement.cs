using Arcanum.Magick;

namespace Arcanum.Runtime.Character
{
    /// <summary>The 8 tech disciplines (tech.h <c>TECH_*</c>, mes/tech.mes 0–7).</summary>
    public enum TechDiscipline
    {
        Herbology, Chemistry, Electric, Explosives, GunSmithy, Mechanical, Smithy, Therapeutics
    }

    /// <summary>
    /// Spending character points to raise stats / basic skills — the engine's <c>auto_level_attribute</c> /
    /// <c>auto_level_basic_skill</c> (level.c). Points come from <see cref="LevelTable.LevelUp"/> into
    /// <see cref="Critter.UnspentPoints"/>. In the reference, cost is a flat <b>1 point per increment</b> for
    /// both (stat.c <c>stat_cost_tbl</c> is all 1s; <c>basic_skill_cost_inc</c> returns 1). Stats and basic
    /// skills cap at 20. Raising a stat re-derives the pools (<see cref="Critter.RecomputeDerived"/>).
    /// </summary>
    public static class Advancement
    {
        /// <summary>stat_base_set re-wields equipment when either native aptitude-point base stat is set.</summary>
        public static System.Action<Critter> AptitudePointsChanged;
        public const int MaxStat = 20;   // stat_cost clamps value to 1..20
        public const int SkillCost = 1;  // basic_skill_cost_inc

        // skill.c basic_skill_stats / tech_skill_stats — the governing stat per skill.
        private static readonly Stat[] BasicSkillStats =
        {
            Stat.Dexterity, Stat.Dexterity, Stat.Dexterity, Stat.Dexterity, Stat.Dexterity, Stat.Dexterity,
            Stat.Perception, Stat.Perception, Stat.Intelligence, Stat.Willpower, Stat.Intelligence, Stat.Charisma,
        };
        private static readonly Stat[] TechSkillStats =
            { Stat.Intelligence, Stat.Perception, Stat.Dexterity, Stat.Perception };

        // skill.c max_skill_level_tbl — the max effective skill LEVEL a governing-stat value allows
        // (stat 1..20): levels come in +4 steps, so this gates one skill POINT per ~3 stat.
        private static readonly int[] MaxSkillLevelTbl =
            { 3, 3, 3, 3, 3, 7, 7, 7, 11, 11, 11, 15, 15, 15, 19, 19, 19, 20, 20, 20 };

        // skill.c skill_level_training_tbl — min effective LEVEL required to hold each training tier.
        private static readonly int[] TrainingMinLevel = { 0, 1, 9, 18 };

        public static Stat GoverningStat(BasicSkill s) => BasicSkillStats[(int)s];

        public static Stat GoverningStat(TechSkill s) => TechSkillStats[(int)s];

        /// <summary>The max effective skill LEVEL (0–20) a governing-stat value allows (engine
        /// <c>max_skill_for_stat_level</c>).</summary>
        public static int MaxSkillLevelForStat(int statLevel)
            => MaxSkillLevelTbl[statLevel < 1 ? 0 : statLevel > 20 ? 19 : statLevel - 1];

        /// <summary>Effective basic-skill LEVEL (0–20; engine <c>basic_skill_level</c>): 4 × points, the
        /// effects on the level scale, clamped, then capped by the governing stat.</summary>
        public static int SkillLevel(Critter c, BasicSkill s)
            => CapLevel(c, IsMonstrousMelee(c, s) ? c.Skills.BasicLevelFrom(s, 20) : c.Skills.BasicLevel(s), GoverningStat(s));

        // Animals, monsters, the undead and machines fight with a Melee of 20 before effects and the
        // Dexterity cap (basic_skill_level, skill.c:522), and their training in it follows from that
        // level and their own (basic_skill_training_get, skill.c:650).
        private static bool IsMonstrousMelee(Critter c, BasicSkill s)
            => s == BasicSkill.Melee && c.Body && Combat.AiKos.IsMonstrous(c.Body);

        private static readonly int[] MonstrousMeleeLevel = { 1, 9, 18 };     // dword_5B6F48
        private static readonly int[] MonstrousCritterLevel = { 10, 20, 30 }; // dword_5B6F58

        /// <summary>A basic skill's training tier (engine <c>basic_skill_training_get</c>): the stored
        /// one — except Melee for a monstrous creature, which has the highest tier its effective Melee
        /// and its level both reach.</summary>
        public static SkillTraining Training(Critter c, BasicSkill s)
        {
            if (!IsMonstrousMelee(c, s)) return c.Skills.BasicTraining(s);
            int melee = SkillLevel(c, BasicSkill.Melee), level = c.Level;
            int training = 0;
            while (training < MonstrousMeleeLevel.Length
                && melee >= MonstrousMeleeLevel[training] && level >= MonstrousCritterLevel[training]) training++;
            return (SkillTraining)training;
        }

        /// <summary>Effective tech-skill LEVEL (engine <c>tech_skill_level</c>).</summary>
        public static int SkillLevel(Critter c, TechSkill s)
            => CapLevel(c, c.Skills.TechLevel(s), GoverningStat(s));

        private static int CapLevel(Critter c, int level, Stat governing)
        {
            if (level < 0) level = 0;
            else if (level > 20) level = 20;
            int max = MaxSkillLevelForStat(c.Stats.Effective(governing));
            return level > max ? max : level;
        }

        /// <summary>Points to raise a stat TO <paramref name="targetValue"/> (engine <c>stat_cost</c>): 0 to
        /// reach 1, else 1 (the reference <c>stat_cost_tbl</c> is all 1s).</summary>
        public static int StatCost(int targetValue) => targetValue <= 1 ? 0 : 1;

        public static bool CanRaiseStat(Critter c, Stat s) =>
            c != null && c.Stats.Effective(s) < RaceCaps.MaxStat(c.Race, s)
            && c.Stats.Base(s) < RaceCaps.MaxStat(c.Race, s) && c.UnspentPoints >= StatCost(c.Stats.Base(s) + 1);

        /// <summary>Spend points to raise a base stat by one. Re-derives MaxHp/fatigue (which grow) and clamps.
        /// Returns false if already at cap or short on points.</summary>
        public static bool TryRaiseStat(Critter c, Stat s)
        {
            if (!CanRaiseStat(c, s)) return false;
            int next = c.Stats.Base(s) + 1;
            c.Stats.SetBase(s, next);
            if (c.Stats.Base(s) != next) return false;
            c.UnspentPoints -= StatCost(next);
            c.RecomputeDerived();
            return true;
        }

        internal static bool MeetsRequirements(Critter c, Stat stat, int proposedBase)
            => RequirementFailure(c, stat, proposedBase) == 0;

        // charedit.mes denial lines, in the order the prerequisites are checked.
        internal static int RequirementFailure(Critter c, Stat stat, int proposedBase)
        {
            int level = c.Stats.EffectiveAtBase(stat, proposedBase);
            int cap = MaxSkillLevelForStat(level);
            for (int i = 0; i < BasicSkillStats.Length; i++)
                if (BasicSkillStats[i] == stat && 4 * c.Skills.Basic((BasicSkill)i) > cap) return 28;
            for (int i = 0; i < TechSkillStats.Length; i++)
                if (TechSkillStats[i] == stat && 4 * c.Skills.Tech((TechSkill)i) > cap) return 28;
            if (stat == Stat.Intelligence)
            {
                foreach (int degree in c.TechDegrees)
                    if (degree > 0 && (degree >= TechDegreeCount || level < TechDegreeMinIntelligence[degree])) return 31;
                if (level < 5 && c.Spells.Known.Count != 0) return 29;
            }
            if (stat == Stat.Willpower)
            {
                foreach (Spell spell in c.Spells.Known)
                    if (spell.Id >= 0 && spell.Id < 80 && level < spell.MinWillpower) return 39;
            }
            return 0;
        }

        public static bool TryRaisePool(Critter c, bool fatigue)
        {
            if (c == null || c.UnspentPoints <= 0) return false;
            if (fatigue) c.Stats.FatiguePts++;
            else c.Stats.HpPts++;
            c.UnspentPoints--;
            c.RecomputeDerived();
            return true;
        }

        // A raise must keep 4×points within the governing stat's allowance (basic_skill_points_set:
        // "4 * value > max_skill_for_stat_level(key_stat_level)" rejects) — low DX caps Melee, etc.
        public static bool CanRaiseBasicSkill(Critter c, BasicSkill s) =>
            c != null && c.Skills.Basic(s) < CritterSkills.MaxPoints && c.UnspentPoints >= SkillCost
            && 4 * (c.Skills.Basic(s) + 1) <= MaxSkillLevelForStat(c.Stats.Effective(GoverningStat(s)));

        /// <summary>Spend a point to raise a basic skill by one. Returns false if at cap or short on points.</summary>
        public static bool TryRaiseBasicSkill(Critter c, BasicSkill s)
        {
            if (!CanRaiseBasicSkill(c, s)) return false;
            c.Skills.SetBasic(s, c.Skills.Basic(s) + SkillCost);
            c.UnspentPoints -= SkillCost;
            return true;
        }

        public static bool CanRaiseTechSkill(Critter c, TechSkill s) =>
            c != null && c.Skills.Tech(s) < CritterSkills.MaxPoints && c.UnspentPoints >= SkillCost
            && 4 * (c.Skills.Tech(s) + 1) <= MaxSkillLevelForStat(c.Stats.Effective(GoverningStat(s)));

        /// <summary>Spend a point to raise a tech skill by one. Returns false if at cap or short on points.</summary>
        public static bool TryRaiseTechSkill(Critter c, TechSkill s)
        {
            if (!CanRaiseTechSkill(c, s)) return false;
            int techPoints = c.BaseTechPoints;
            c.Skills.SetTech(s, c.Skills.Tech(s) + SkillCost);
            // tech_skill_points_set changes the packed skill first, then sets STAT_TECH_POINTS.
            c.SetAptitudePoints(23, techPoints + SkillCost);
            c.UnspentPoints -= SkillCost;
            return true;
        }

        /// <summary>Set a skill's training tier (engine <c>basic_skill_training_set</c>): tiers advance
        /// sequentially (no skipping ahead; setting an equal/lower tier is allowed) and the skill's effective
        /// LEVEL must meet the tier's minimum ({0, 1, 9, 18}). Trainers grant this via the dialog <c>tr</c>
        /// effect — it costs no character points. Returns whether the tier now equals the request.</summary>
        public static bool TrySetTraining(Critter c, BasicSkill s, SkillTraining tier)
        {
            if (c == null || !TrainingAllowed((int)c.Skills.BasicTraining(s), (int)tier, SkillLevel(c, s))) return false;
            c.Skills.SetBasicTraining(s, tier);
            if (c is PlayerCharacter player) player.NotifyTrainingAccepted();
            return true;
        }

        public static bool TrySetTraining(Critter c, TechSkill s, SkillTraining tier)
        {
            if (c == null || !TrainingAllowed((int)c.Skills.TechTraining(s), (int)tier, SkillLevel(c, s))) return false;
            c.Skills.SetTechTraining(s, tier);
            if (c is PlayerCharacter player) player.NotifyTrainingAccepted();
            return true;
        }

        /// <summary>Whether <see cref="TrySetTraining(Critter, BasicSkill, SkillTraining)"/> would succeed,
        /// without changing anything — the dialog trainer probes this before naming a price
        /// (dialog.c <c>dialog_ask_money_for_training</c>).</summary>
        public static bool CanSetTraining(Critter c, BasicSkill s, SkillTraining tier)
            => c != null && TrainingAllowed((int)c.Skills.BasicTraining(s), (int)tier, SkillLevel(c, s));

        public static bool CanSetTraining(Critter c, TechSkill s, SkillTraining tier)
            => c != null && TrainingAllowed((int)c.Skills.TechTraining(s), (int)tier, SkillLevel(c, s));

        /// <summary>background_educate_followers (0x4C2950). Teach each intermediate tier strictly
        /// below the teacher's own. Each step still needs the follower's effective skill level.</summary>
        public static bool EducateFollower(PlayerCharacter educator, NpcCharacter follower)
        {
            if (educator == null || follower == null) return false;
            bool changed = false;
            for (int i = 0; i < CritterSkills.BasicCount; i++)
            {
                var skill = (BasicSkill)i;
                int teacher = (int)Training(educator, skill);
                if (teacher <= (int)SkillTraining.Apprentice) continue;
                for (int tier = (int)Training(follower, skill) + 1; tier < teacher; tier++)
                    changed |= TrySetTraining(follower, skill, (SkillTraining)tier);
            }
            for (int i = 0; i < CritterSkills.TechCount; i++)
            {
                var skill = (TechSkill)i;
                int teacher = (int)educator.Skills.TechTraining(skill);
                if (teacher <= (int)SkillTraining.Apprentice) continue;
                for (int tier = (int)follower.Skills.TechTraining(skill) + 1; tier < teacher; tier++)
                    changed |= TrySetTraining(follower, skill, (SkillTraining)tier);
            }
            return changed;
        }

        private static bool TrainingAllowed(int current, int requested, int skillLevel)
        {
            if (requested < 0 || requested > (int)SkillTraining.Master) return false;
            if (requested > current && current != requested - 1) return false; // sequential only
            return skillLevel >= TrainingMinLevel[requested];
        }
        // ---- Spells (spell.c spell_add 0x4B1790) -------------------------------------------------------

        /// <summary>Minimum character level per spell level 1..5 (spell.c:31 spell_minimum_levels).</summary>
        public static readonly int[] SpellMinLevel = { 1, 1, 5, 10, 15 };

        /// <summary>The highest spell level known in a college (learning is sequential, so this is the
        /// college rank — engine <c>spell_college_level_get</c>).</summary>
        public static int SpellCollegeLevel(Critter c, MagickCollege college)
        {
            int level = 0;
            if (c?.Spells == null || (int)college < 0 || (int)college >= 16) return 0;
            if (c.Body && c.Body.SpellTech != null) return c.Body.SpellCollegeLevel((int)college);
            foreach (Spell s in c.Spells.Known)
                if (s.College == college && s.Level > level) level = s.Level;
            return level;
        }

        /// <summary>The engine's learn checks: 1 character point, the previous level known, character level
        /// ≥ the tier minimum, IN 5 and the spell's willpower requirement.</summary>
        public static bool CanLearnSpell(Critter c, Spell s) =>
            c != null && s != null && c.UnspentPoints >= 1
            && s.Id >= 0 && s.Id < 80 && s.Level >= 1 && s.Level <= 5 && (int)s.College >= 0 && (int)s.College < 16
            && c.Stats.Effective(Stat.Intelligence) >= 5
            && s.Level == SpellCollegeLevel(c, s.College) + 1
            && c.Level >= SpellMinLevel[s.Level - 1]
            && c.Stats.Effective(Stat.Willpower) >= s.MinWillpower;

        public static bool TryLearnSpell(Critter c, Spell s)
        {
            if (!CanLearnSpell(c, s)) return false;
            c.SetAptitudePoints(22, c.BaseMagickPoints + 1);
            if (c.Body) c.Body.SetSpellCollegeLevel((int)s.College, s.Level);
            c.Spells.Learn(s);
            c.UnspentPoints -= 1;
            return true;
        }

        // The floor is captured when the sheet opens. Only unwind the top purchase of this visit.
        public static bool TryUndoSpell(Critter c, Spell spell, int entryRank)
        {
            if (c == null || spell == null || spell.Id < 0 || spell.Id >= 80 || entryRank < 0
                || spell.Level <= entryRank || spell.Level != SpellCollegeLevel(c, spell.College)
                || !c.Spells.Forget(spell)) return false;
            if (c.Body) c.Body.SetSpellCollegeLevel((int)spell.College, spell.Level - 1);
            c.SetAptitudePoints(22, c.BaseMagickPoints - 1);
            c.UnspentPoints++;
            return true;
        }

        // ---- Tech degrees (tech.c 0x4AFEC0 tech_degree_inc) --------------------------------------------

        public const int TechDegreeCount = 8; // Layman .. Doctorate

        /// <summary>Character-point cost per degree (tech.c:23 — Layman free, 1 each after).</summary>
        public static readonly int[] TechDegreeCost = { 0, 1, 1, 1, 1, 1, 1, 1 };

        /// <summary>Minimum intelligence per degree (tech.c:60).</summary>
        public static readonly int[] TechDegreeMinIntelligence = { 0, 5, 8, 11, 13, 15, 17, 19 };

        /// <summary>Effective tech level (%) per degree (tech.c:42).</summary>
        public static readonly int[] TechDegreeLevelPct = { 0, 10, 20, 35, 50, 65, 80, 100 };

        public static bool CanRaiseTechDegree(Critter c, TechDiscipline tech)
        {
            if (c == null) return false;
            int next = c.TechDegrees[(int)tech] + 1;
            return next < TechDegreeCount
                && c.Stats.Effective(Stat.Intelligence) >= TechDegreeMinIntelligence[next]
                && c.UnspentPoints >= TechDegreeCost[next];
        }

        public static bool TryRaiseTechDegree(Critter c, TechDiscipline tech)
        {
            if (!CanRaiseTechDegree(c, tech)) return false;
            int next = c.TechDegrees[(int)tech] + 1;
            c.SetAptitudePoints(23, c.BaseTechPoints + TechDegreeCost[next]);
            c.TechDegrees[(int)tech] = next;
            c.UnspentPoints -= TechDegreeCost[next];
            return true;
        }

        /// <summary>The discipline's effective level in % — the held degree, knocked DOWN while the
        /// critter's intelligence is below a degree's gate (tech.c <c>tech_degree_level_get</c>: a dumbed
        /// technologist loses access to his higher degrees), then adjusted by the critter's effects
        /// (effect.c <c>effect_adjust_tech_level</c> — <c>rules/effect.mes</c> "expertise…" modifiers).</summary>
        public static int TechLevelPct(Critter c, TechDiscipline tech)
        {
            if (c == null) return 0;
            int degree = c.TechDegrees[(int)tech];
            int intelligence = c.Stats.Effective(Stat.Intelligence);
            while (degree > 0 && intelligence < TechDegreeMinIntelligence[degree]) degree--;
            int level = TechDegreeLevelPct[degree];
            return c.Effects != null ? c.Effects.Adjust(TechExpertiseCodes[(int)tech], level) : level;
        }

        // effect.c tech-level attribute names, in TECH_* order (Herbology's really is "anatomical").
        private static readonly string[] TechExpertiseCodes =
        {
            "expertiseanatomical", "expertisechemistry", "expertiseelectric", "expertiseexplosives",
            "expertisegun_smithy", "expertisemechanical", "expertisesmithy", "expertisetherapeutics",
        };
    }
}
