using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// Parses each race's modifiers from the shipped effect data — so the values are the real game's, not
    /// guessed. The engine applies a race as the effect <c>EFFECT_RACE_SPECIFIC + race</c> (= <c>64 + race</c>;
    /// <c>effect.h</c>, applied with <c>EFFECT_CAUSE_RACE</c> in <c>stat.c</c>), whose definition lives in
    /// <c>rules/effect.mes</c> as space/comma-separated <c>&lt;attr&gt; &lt;value&gt;</c> pairs
    /// (<c>effect.c effect_parse</c>). We pull the primary-stat changes (<c>st dx cn be in pe wp ch</c>),
    /// resistance changes (<c>resistdamage/fire/electrical/poison/magic</c>) and the magick/tech
    /// <c>aptitude</c>, <c>magicpts</c> and <c>techpts</c>, plus basic/tech skill changes.
    /// </summary>
    public sealed class RaceStatsResolver
    {
        public const int RaceCount = 8;
        private const int EffectRaceSpecific = 64; // effect.h
        private static readonly string[] StatCodes = { "st", "dx", "cn", "be", "in", "pe", "wp", "ch" };
        // RESISTANCE_TYPE order (effect.c effect_resistance_lookup_tbl): Normal, Fire, Electrical, Poison, Magic.
        private static readonly string[] ResistCodes =
            { "resistdamage", "resistfire", "resistelectrical", "resistpoison", "resistmagic" };
        // BasicSkill / TechSkill order (effect.c lookup tables) — match our BasicSkill / TechSkill enums.
        private static readonly string[] BasicSkillCodes =
            { "bow", "dodge", "melee", "throwing", "backstab", "pickpocket", "prowling", "spottrap", "gambling", "haggle", "heal", "persuasion" };
        private static readonly string[] TechSkillCodes = { "repair", "firearms", "picklock", "armtrap" };
        private const string AptitudeCode = "aptitude";
        private const string MagickPointsCode = "magicpts";
        private const string TechPointsCode = "techpts";

        /// <summary>A race's parsed modifier bundle. Stats/Resist/skills are additive arrays; Aptitude leans magick(+)/tech(−).</summary>
        public sealed class RaceMods
        {
            public readonly int[] Stats = new int[StatCodes.Length];
            public readonly int[] Resist = new int[ResistCodes.Length];
            public readonly int[] BasicSkills = new int[BasicSkillCodes.Length];
            public readonly int[] TechSkills = new int[TechSkillCodes.Length];
            public int Aptitude;
            public int MagickPoints;
            public int TechPoints;
            public readonly List<EffectModifier> Modifiers = new List<EffectModifier>();
        }

        private readonly RaceMods[] _mods = new RaceMods[RaceCount];

        public RaceStatsResolver(MesFile effects)
        {
            for (int race = 0; race < RaceCount; race++)
                _mods[race] = Parse(effects?.Get(EffectRaceSpecific + race));
        }

        public RaceMods For(Race race)
        {
            int i = (int)race;
            return (i >= 0 && i < RaceCount && _mods[i] != null) ? _mods[i] : new RaceMods();
        }

        /// <summary>Additive per-stat (Strength..Charisma) deltas for a race.</summary>
        public int[] Deltas(Race race) => For(race).Stats;
        /// <summary>Additive per-resistance (Normal,Fire,Electrical,Poison,Magic) deltas for a race.</summary>
        public int[] ResistDeltas(Race race) => For(race).Resist;
        /// <summary>Additive per-basic-skill / per-tech-skill deltas for a race.</summary>
        public int[] BasicSkillDeltas(Race race) => For(race).BasicSkills;
        public int[] TechSkillDeltas(Race race) => For(race).TechSkills;
        public int Aptitude(Race race) => For(race).Aptitude;
        public int MagickPoints(Race race) => For(race).MagickPoints;
        public int TechPoints(Race race) => For(race).TechPoints;

        /// <summary>Build an <see cref="Effect"/> from any effect.mes entry (stat/resist/skill/aptitude deltas) — e.g. a
        /// spell's EFFECT component referencing effect number <paramref name="num"/>. Null if the entry is empty
        /// or carries no modelled change. Reuses the same parser as the race effects (same effect.mes format).</summary>
        public static Effect BuildEffect(MesFile effects, int num, string name, EffectCause cause, float duration)
        {
            if (effects == null) return null;
            RaceMods m = Parse(effects.Get(num));
            if (!HasAny(m.Stats) && !HasAny(m.Resist) && !HasAny(m.BasicSkills) && !HasAny(m.TechSkills)
                && m.Aptitude == 0 && m.MagickPoints == 0 && m.TechPoints == 0 && m.Modifiers.Count == 0) return null;
            return new Effect
            {
                Id = num,
                Name = name,
                Cause = cause,
                Duration = duration,
                StatDeltas = m.Stats,
                ResistDeltas = m.Resist,
                BasicSkillDeltas = m.BasicSkills,
                TechSkillDeltas = m.TechSkills,
                AptitudeDelta = m.Aptitude,
                MagickPointsDelta = m.MagickPoints,
                TechPointsDelta = m.TechPoints,
                Modifiers = m.Modifiers.ToArray(),
            };
        }

        private static bool HasAny(int[] a) { foreach (int v in a) if (v != 0) return true; return false; }

        private static RaceMods Parse(string text)
        {
            var m = new RaceMods();
            if (string.IsNullOrEmpty(text)) return m;
            string[] tok = text.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            int i = 0;
            while (i < tok.Length)
            {
                string code = tok[i].ToLowerInvariant();
                if (IsNumberOrSign(code)) { i++; continue; } // a stray value — skip
                i++;
                if (i >= tok.Length) break;
                EffectOperation operation = EffectOperation.Add;
                if (string.Equals(tok[i], "min", StringComparison.OrdinalIgnoreCase))
                { operation = EffectOperation.Minimum; i++; }
                else if (string.Equals(tok[i], "max", StringComparison.OrdinalIgnoreCase))
                { operation = EffectOperation.Maximum; i++; }
                else if (tok[i].Length > 0 && (tok[i][0] == '*' || tok[i][0] == '/'))
                {
                    // "badreactionadj *2", "poisonrate *2": the multiply and divide operators.
                    operation = tok[i][0] == '*' ? EffectOperation.Multiply : EffectOperation.Divide;
                    tok[i] = tok[i].Substring(1);
                    if (tok[i].Length == 0) i++;
                }
                int valueStart = i;
                int val = ReadSigned(tok, ref i);
                if (i > valueStart && tok[i - 1].EndsWith("%", StringComparison.Ordinal))
                    operation = EffectOperation.Percent;

                if (operation != EffectOperation.Add)
                {
                    m.Modifiers.Add(new EffectModifier { Attribute = code.ToLowerInvariant(), Operation = operation, Value = val });
                    continue;
                }

                int s = IndexOf(StatCodes, code);
                int r = IndexOf(ResistCodes, code);
                int bs = IndexOf(BasicSkillCodes, code);
                int ts = IndexOf(TechSkillCodes, code);
                if (s >= 0) m.Stats[s] += val;
                else if (r >= 0) m.Resist[r] += val;
                else if (bs >= 0) m.BasicSkills[bs] += val;
                else if (ts >= 0) m.TechSkills[ts] += val;
                else if (string.Equals(code, AptitudeCode, StringComparison.OrdinalIgnoreCase)) m.Aptitude += val;
                else if (string.Equals(code, MagickPointsCode, StringComparison.OrdinalIgnoreCase)) m.MagickPoints += val;
                else if (string.Equals(code, TechPointsCode, StringComparison.OrdinalIgnoreCase)) m.TechPoints += val;
                else
                {
                    // Every other attribute of effect.mes (speed, damage, ac, reaction, badreactionadj,
                    // alignment, beautyreaction, healrate, …) is kept by name for whoever reads it.
                    m.Modifiers.Add(new EffectModifier { Attribute = code, Operation = operation, Value = val });
                }
            }
            return m;
        }

        private static int IndexOf(string[] codes, string code)
        {
            for (int i = 0; i < codes.Length; i++)
                if (string.Equals(code, codes[i], StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static bool IsNumberOrSign(string t)
            => t.Length > 0 && (char.IsDigit(t[0]) || t[0] == '+' || t[0] == '-');

        // Read a value that may be "+1" / "-1" / "1" / "+ 1" / "- 1" (a separate or merged sign token).
        private static int ReadSigned(string[] tok, ref int i)
        {
            if (i >= tok.Length) return 0;
            int sign = 1;
            if (tok[i] == "+" || tok[i] == "-") { if (tok[i] == "-") sign = -1; i++; }
            if (i >= tok.Length) return 0;
            string t = tok[i]; i++;
            if (t.StartsWith("+")) t = t.Substring(1);
            else if (t.StartsWith("-")) { sign = -sign; t = t.Substring(1); }
            if (t.EndsWith("%", StringComparison.Ordinal)) t = t.Substring(0, t.Length - 1);
            return int.TryParse(t, out int v) ? sign * v : 0;
        }
    }
}
