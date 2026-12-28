namespace Arcanum.Runtime.Character
{
    /// <summary>Paid values at the start of one visit. A creation visit includes trips to the shop.</summary>
    internal sealed class AdvancementSnapshot
    {
        private readonly Critter _subject;
        public readonly int[] Stats = new int[8];
        public readonly int[] Colleges = new int[16];
        public readonly int[] Degrees;
        public readonly int[] BasicSkills;
        public readonly int[] TechSkills;
        public readonly int HpPoints;
        public readonly int FatiguePoints;

        public AdvancementSnapshot(Critter subject)
        {
            _subject = subject;
            for (int i = 0; i < Stats.Length; i++) Stats[i] = subject.Stats.Base((Stat)i);
            for (int i = 0; i < Colleges.Length; i++)
                Colleges[i] = Advancement.SpellCollegeLevel(subject, (Magick.MagickCollege)i);
            Degrees = (int[])subject.TechDegrees.Clone();
            BasicSkills = (int[])subject.Skills.BasicRanks.Clone();
            TechSkills = (int[])subject.Skills.TechRanks.Clone();
            HpPoints = subject.Stats.HpPts;
            FatiguePoints = subject.Stats.FatiguePts;
        }

        public bool TryUndoStat(Stat stat)
        {
            int current = _subject.Stats.Base(stat);
            if (current <= Stats[(int)stat] || current <= 1
                || !Advancement.MeetsRequirements(_subject, stat, current - 1)) return false;
            _subject.Stats.SetBase(stat, current - 1);
            _subject.UnspentPoints += Advancement.StatCost(current);
            _subject.RecomputeDerived();
            return true;
        }

        public bool TryUndoPool(bool fatigue)
        {
            CritterStats stats = _subject.Stats;
            if (fatigue ? stats.FatiguePts <= FatiguePoints : stats.HpPts <= HpPoints) return false;
            if (fatigue) stats.FatiguePts--;
            else stats.HpPts--;
            _subject.UnspentPoints++;
            _subject.RecomputeDerived();
            return true;
        }

        public bool TryUndoBasicSkill(BasicSkill skill)
        {
            // Retail 0x57AF20 keeps refunding while the displayed level stays capped.
            // Every iteration must reduce the paid rank and respect this visit's opening value.
            int rank = _subject.Skills.Basic(skill);
            int floor = BasicSkills[(int)skill];
            int cap = Advancement.MaxSkillLevelForStat(_subject.Stats.Effective(Advancement.GoverningStat(skill)));
            if (rank <= floor || 4 * (rank - 1) > cap) return false;
            int level = Advancement.SkillLevel(_subject, skill);
            do
            {
                rank--;
                _subject.Skills.SetBasic(skill, rank);
                _subject.UnspentPoints += Advancement.SkillCost;
            }
            while (rank > floor && level == Advancement.SkillLevel(_subject, skill));
            return true;
        }

        public bool TryUndoTechSkill(TechSkill skill)
        {
            int rank = _subject.Skills.Tech(skill);
            int cap = Advancement.MaxSkillLevelForStat(_subject.Stats.Effective(Advancement.GoverningStat(skill)));
            if (rank <= TechSkills[(int)skill] || 4 * (rank - 1) > cap) return false;
            int points = _subject.BaseTechPoints;
            _subject.Skills.SetTech(skill, rank - 1);
            _subject.SetAptitudePoints(23, points - Advancement.SkillCost);
            _subject.UnspentPoints += Advancement.SkillCost;
            return true;
        }

        public bool TryUndoDegree(TechDiscipline tech)
        {
            int index = (int)tech;
            int held = _subject.TechDegrees[index];
            if (held <= Degrees[index] || held <= 0 || held >= Advancement.TechDegreeCount) return false;
            int cost = Advancement.TechDegreeCost[held];
            _subject.SetAptitudePoints(23, _subject.BaseTechPoints - cost);
            _subject.TechDegrees[index]--;
            _subject.UnspentPoints += cost;
            return true;
        }
    }
}
