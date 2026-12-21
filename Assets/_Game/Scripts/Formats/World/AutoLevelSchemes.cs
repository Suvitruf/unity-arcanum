using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>What one entry of an auto-level rule raises (the engine's token tables, level.c).</summary>
    public enum AutoLevelKind { Stat, BasicSkill, TechSkill, College, Tech, Misc }

    /// <summary>One "raise X to at least N" step of an auto-level rule. <see cref="Index"/> is the engine
    /// enum value inside the kind (STAT_*, BASIC_SKILL_*, TECH_SKILL_*, COLLEGE_*, TECH_*; misc 0 = max hit
    /// points, 1 = max fatigue).</summary>
    public readonly struct AutoLevelEntry
    {
        public readonly AutoLevelKind Kind;
        public readonly int Index;
        public readonly int Target;

        public AutoLevelEntry(AutoLevelKind kind, int index, int target)
        {
            Kind = kind;
            Index = index;
            Target = target;
        }

        public override string ToString() => $"{Kind}[{Index}] {Target}";
    }

    /// <summary>A parsed auto-level rule: the entries in the order the engine walks them.</summary>
    public sealed class AutoLevelRule
    {
        public IReadOnlyList<AutoLevelEntry> Entries { get; }

        /// <summary>The text stopped at a token the engine does not know (or a name without a value).
        /// The engine processes the entries before it and then reports the rule as not completed.</summary>
        public bool StopsAtUnknownToken { get; }

        public AutoLevelRule(IReadOnlyList<AutoLevelEntry> entries, bool stopsAtUnknownToken)
        {
            Entries = entries;
            StopsAtUnknownToken = stopsAtUnknownToken;
        }
    }

    /// <summary>
    /// The auto-level schemes — how the engine spends a critter's character points on its own (level.c).
    /// A scheme is a number stored in <c>OBJ_F_CRITTER_AUTO_LEVEL_SCHEME</c>: 1–49 come from
    /// <c>rules/userlevel.mes</c>, 50–199 from <c>rules/gamelevel.mes</c>, 0 means "no scheme"
    /// (<c>auto_level_scheme_rule</c>, 0x4A6E40). A rule is a list of <c>name value</c> pairs separated
    /// by commas, each meaning "raise this to at least that".
    /// </summary>
    public sealed class AutoLevelSchemes
    {
        /// <summary>The scheme an NPC continues with once its own is fully bought (level.c:772).</summary>
        public const int StandardNpcScheme = 70;

        private const int FirstGameScheme = 50, LastScheme = 199;

        // level.c token tables — the index is the engine enum value.
        private static readonly string[] Stats = { "st", "dx", "cn", "be", "in", "pe", "wp", "ch" };
        private static readonly string[] BasicSkills =
        {
            "bow", "dodge", "melee", "throwing", "backstab", "pickpocket", "prowling", "spottrap", "gambling",
            "haggle", "heal", "persuasion",
        };
        private static readonly string[] TechSkills = { "repair", "firearms", "picklock", "armtrap" };
        private static readonly string[] Colleges =
        {
            "conveyance", "divination", "air", "earth", "fire", "water", "force", "mental", "meta", "morph",
            "nature", "necro_evil", "necro_good", "phantasm", "summoning", "temporal",
        };
        private static readonly string[] Techs =
        {
            "anatomical", "chemistry", "electric", "explosives", "gun_smithy", "mechanical", "smithy",
            "therapeutics",
        };
        private static readonly string[] Misc = { "maxhps", "maxfatigue" };

        // Matched in this order (auto_level_process_rule, 0x4A7340).
        private static readonly (AutoLevelKind Kind, string[] Names)[] Tables =
        {
            (AutoLevelKind.Stat, Stats), (AutoLevelKind.BasicSkill, BasicSkills), (AutoLevelKind.TechSkill, TechSkills),
            (AutoLevelKind.College, Colleges), (AutoLevelKind.Tech, Techs), (AutoLevelKind.Misc, Misc),
        };

        private readonly MesFile _game, _user, _gameNames, _userNames;
        private readonly List<int> _named = new List<int>();
        public IReadOnlyList<int> Named => _named;
        private readonly Dictionary<int, AutoLevelRule> _rules = new Dictionary<int, AutoLevelRule>();

        public AutoLevelSchemes(MesFile gameLevel, MesFile userLevel = null, MesFile gameNames = null, MesFile userNames = null)
        {
            _game = gameLevel;
            _user = userLevel;
            _gameNames = gameNames;
            _userNames = userNames;
            for (int id = 0; id <= LastScheme; id++)
                if (Name(id) != null) _named.Add(id);
        }

        public string Name(int id)
        {
            if (id < 0 || id > LastScheme) return null;
            return (id > 0 && id < FirstGameScheme ? _userNames : _gameNames)?.Get(id);
        }

        /// <summary>The rule text of a scheme, or null when the scheme is 0, out of range or not listed.</summary>
        public string RuleText(int scheme)
        {
            if (scheme <= 0 || scheme > LastScheme) return null;
            return (scheme < FirstGameScheme ? _user : _game)?.Get(scheme);
        }

        /// <summary>The parsed rule of a scheme, or null when it has none.</summary>
        public AutoLevelRule Rule(int scheme)
        {
            if (_rules.TryGetValue(scheme, out AutoLevelRule rule)) return rule;
            string text = RuleText(scheme);
            rule = text != null ? Parse(text) : null;
            _rules[scheme] = rule;
            return rule;
        }

        /// <summary>
        /// Splits a rule the way the engine does: the name ends at a space, the value at a comma, and the
        /// value is read with <c>atoi</c>. So <c>dx 20 pickpocket 20</c> (a missing comma) is one entry —
        /// <c>dx 20</c> — that swallows the rest, and <c>melee 4,force 2</c> works without the space.
        /// </summary>
        public static AutoLevelRule Parse(string text)
        {
            var entries = new List<AutoLevelEntry>();
            int pos = 0, length = text?.Length ?? 0;
            while (true)
            {
                while (pos < length && text[pos] == ' ') pos++;
                if (pos >= length) return new AutoLevelRule(entries, false);
                int start = pos;
                while (pos < length && text[pos] != ' ') pos++;
                string name = text.Substring(start, pos - start);
                if (pos < length) pos++; // the delimiter that ended the name

                while (pos < length && text[pos] == ',') pos++;
                if (pos >= length) return new AutoLevelRule(entries, true); // a name with no value
                start = pos;
                while (pos < length && text[pos] != ',') pos++;
                int target = Atoi(text, start, pos);
                if (pos < length) pos++;

                if (!TryMatch(name, out AutoLevelKind kind, out int index)) return new AutoLevelRule(entries, true);
                entries.Add(new AutoLevelEntry(kind, index, target));
            }
        }

        private static bool TryMatch(string name, out AutoLevelKind kind, out int index)
        {
            foreach ((AutoLevelKind tableKind, string[] names) in Tables)
            {
                for (int i = 0; i < names.Length; i++)
                {
                    if (!string.Equals(name, names[i], StringComparison.OrdinalIgnoreCase)) continue;
                    kind = tableKind;
                    index = i;
                    return true;
                }
            }
            kind = AutoLevelKind.Stat;
            index = -1;
            return false;
        }

        // C atoi: leading white space, an optional sign, then digits; anything else ends the number.
        private static int Atoi(string text, int start, int end)
        {
            int i = start;
            while (i < end && (text[i] == ' ' || (text[i] >= '\t' && text[i] <= '\r'))) i++;
            bool negative = false;
            if (i < end && (text[i] == '+' || text[i] == '-')) negative = text[i++] == '-';
            int value = 0;
            while (i < end && text[i] >= '0' && text[i] <= '9') value = unchecked(value * 10 + (text[i++] - '0'));
            return negative ? -value : value;
        }
    }
}
