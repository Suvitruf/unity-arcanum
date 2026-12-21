using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Magick
{
    /// <summary>
    /// Parses the original spell <i>rules</i> from <c>rules/spelllist.mes</c> (the magictech tables) into
    /// <see cref="Spell"/> objects — so the catalog is the real game's, not hand-authored. Ports the engine
    /// layout (magictech.c <c>sub_450090</c>):
    /// <list type="bullet">
    /// <item><c>mes/spell.mes[n]</c> = spell name; college = <c>n/5</c>, level = <c>n%5 + 1</c> (16 colleges × 5 = 80).</item>
    /// <item><c>rules/spelllist.mes</c> keyed <c>1000 + 50·n</c>: <c>+0</c> = targeting/AoE
    ///   (<c>magictech_build_aoe_info</c> — the plain <c>AoE:</c> list is OR'd with the per-action
    ///   <c>[Begin]AoE:</c> list), <c>+1</c> = the stats header (<c>sub_4578F0</c>:
    ///   <c>IQ/Cost/Maintain/Duration/DurationStatInfo/Resist/Range/Info</c>), <c>+2</c> = anim/missile,
    ///   <c>+4</c> = AI info, <c>+5..+48</c> = up to 44 effect components (<c>magictech_build_effect_info</c>).</item>
    /// <item><c>rules/magictech.mes[10 + i]</c> = the display name of component type <c>i</c>, so <c>Type:&lt;name&gt;</c>
    ///   resolves to the <c>MTC_*</c> index (Damage = 6, Effect = 9, Heal = 12, Summon = 18).</item>
    /// </list>
    /// Complex values are the engine's <c>(a @ b)</c> pairs (<c>tig_str_parse_named_complex_value</c>);
    /// <c>Resist:</c> pairs a <c>stat_*</c> key name with a save modifier (<c>stat_lookup_keys_tbl</c>, stat.c).
    /// </summary>
    public sealed partial class SpellRulesResolver
    {
        public const int MagickSpellCount = 80;     // 16 colleges × 5 levels
        public const int CatalogCount = 223;
        private const int RulesBase = 1000;         // spelllist.mes key base (engine a3)
        private const int Stride = 50;              // keys per spell
        private const int AoeOffset = 0;            // +0 = AoE/target params (Tgt_Self / Tgt_Object…)
        private const int HeaderOffset = 1;         // +1 = IQ/Cost/Maintain/Duration/Resist/Range/Info
        private const int AiOffset = 4;             // +4 = AI info (AI_Offensive / No_Resist)
        private const int CompFirst = 5, CompCount = 44; // +5..+48 = effect components
        private const int CompNameBase = 10;        // magictech.mes key of component-type-name index 0
        private const int MtcDamage = 6, MtcEffect = 9, MtcHeal = 12, MtcMovement = 15, MtcObjFlag = 16, MtcSummon = 18; // magictech.h MTC_* order

        // The authored Dmg_Magic name maps to native DAMAGE_TYPE_FATIGUE (index4), not HP damage.
        // Acid uses normal damage before its separate equipment-corrosion procedure.
        private static readonly int[] EngineDmgToOurs = { 0, 1, 2, 3, 4, 0 };
        private const int OurDamageTypeCount = 5;
        private static readonly string[] DmgTypeKeys =
            { "Dmg_Normal", "Dmg_Poison", "Dmg_Electrical", "Dmg_Fire", "Dmg_Magic", "Dmg_Acid" };

        // The engine's stat key names for the 8 primaries (stat.c stat_lookup_keys_tbl) — the "Resist:" stat.
        private static readonly string[] StatKeys =
        {
            "stat_strength", "stat_dexterity", "stat_constitution", "stat_beauty",
            "stat_intelligence", "stat_perception", "stat_willpower", "stat_charisma"
        };

        private readonly MesFile _spellNames, _spellList;
        private readonly string[] _typeNames = new string[25]; // component type index → name (from magictech.mes)

        public SpellRulesResolver(MesFile spellNames, MesFile spellList, MesFile magictech)
        {
            _spellNames = spellNames;
            _spellList = spellList;
            if (magictech != null)
                for (int i = 0; i < _typeNames.Length; i++) _typeNames[i] = magictech.Get(CompNameBase + i)?.Trim();
        }

        /// <summary>Build every magick spell whose name resolves (the full catalog).</summary>
        public List<Spell> BuildAll()
        {
            var list = new List<Spell>();
            for (int n = 0; n < MagickSpellCount; n++)
            {
                Spell s = Build(n, out _);
                if (s != null) list.Add(s);
            }
            return list;
        }

        /// <summary>The full native catalog: learnable spells, item effects and technological powers.</summary>
        public List<Spell> BuildCatalog()
        {
            var list = new List<Spell>();
            for (int n = 0; n < CatalogCount; n++)
            {
                Spell spell = Build(n, out _);
                if (spell != null) list.Add(spell);
            }
            return list;
        }

        /// <summary>Build one spell by number, or null if it has no name. <paramref name="unmodelled"/> counts
        /// components whose type is absent from the native component-name table.</summary>
        public Spell Build(int num, out int unmodelled)
        {
            unmodelled = 0;
            if (num < 0 || num >= CatalogCount) return null;
            string name = _spellNames?.Get(num);
            if (string.IsNullOrEmpty(name)) return null;

            var s = new Spell
            {
                Id = num,
                Name = name.Trim(),
                College = (MagickCollege)(num / 5),
                Level = num % 5 + 1,
                MinWillpower = num < MagickSpellCount ? SpellRules.DefaultWillpowerByLevel[num % 5] : 0,
                IsTech = num >= 140,
            };

            int key = RulesBase + Stride * num + (num >= 140 ? 2000 : 0);
            bool aggressiveInfo = false;
            string header = _spellList?.Get(key + HeaderOffset);
            if (header != null)
            {
                if (num < MagickSpellCount) s.MinWillpower = ParseNamed(header, "IQ:", s.MinWillpower);
                s.AiOffensive = ParseNamed(header, "AI_Offensive:", -1);
                if (ParseComplex(header, "AI_Defensive:", out int aiDef, out int aiDef2))
                {
                    s.AiDefensive = aiDef;
                    s.AiDefensive2 = aiDef2;
                }
                s.AiSummon = ParseNamed(header, "AI_Summon:", -1);
                s.AiHealLight = ParseNamed(header, "AI_HealingLight:", -1);
                s.AiHealMedium = ParseNamed(header, "AI_HealingMedium:", -1);
                s.AiHealHeavy = ParseNamed(header, "AI_HealingHeavy:", -1);
                s.AiFatigueRecover = ParseNamed(header, "AI_FatigueRecover:", -1);
                s.FatigueCost = ParseNamed(header, "Cost:", 0);
                s.Range = ParseNamed(header, "Range:", 99); // engine default when "Range:" is absent

                if (ParseComplex(header, "Maintain:", out int mCost, out int mPeriod))
                {
                    s.MaintainCost = mCost;
                    s.MaintainPeriod = mPeriod;
                }
                if (ParseComplex(header, "Duration:", out int dPeriod, out int dStat))
                {
                    s.DurationPeriod = dPeriod;
                    s.DurationStat = dStat;
                    if (dStat != -1 && ParseComplex(header, "DurationStatInfo:", out int dLevel, out int dMod))
                    {
                        s.DurationLevel = dLevel;
                        s.DurationModifier = dMod;
                    }
                }
                s.DurationTriggerCount = ParseNamed(header, "DurationTriggerCount:", 0);

                if (ParseComplexStr(header, "Resist:", out string resistStat, out int resistValue))
                {
                    s.ResistStat = StatIndex(resistStat);
                    s.ResistValue = resistValue;
                }

                // "Info: aggressive" (engine MAGICTECH_AGGRESSIVE) — the spell is hostile to cast.
                string info = NamedToken(header, "Info:");
                aggressiveInfo = string.Equals(info, "aggressive", StringComparison.OrdinalIgnoreCase);
            }

            s.NoResist = ParseNamed(_spellList?.Get(key + AiOffset), "No_Resist:", 0) > 0;
            ParseProgram(s, key);

            int[] dmgMin = null, dmgMax = null;
            for (int k = 0; k < CompCount; k++)
            {
                string entry = _spellList?.Get(key + CompFirst + k);
                if (string.IsNullOrEmpty(entry)) break;
                int type = ComponentType(entry);
                if (ParseStage(entry) != SpellStage.Begin) continue;
                if (type == MtcDamage)
                {
                    ParseRange(entry, "Dmg:", out int lo, out int hi);
                    if (hi > 0)
                    {
                        if (dmgMin == null) { dmgMin = new int[OurDamageTypeCount]; dmgMax = new int[OurDamageTypeCount]; }
                        int t = EngineDmgToOurs[MatchDmgType(entry)];
                        dmgMin[t] += lo;
                        dmgMax[t] += hi;
                        if (HasScaledFlag(entry)) s.DamageScaled = true;
                    }
                }
                else if (type == MtcHeal)
                {
                    ParseRange(entry, "Dmg:", out int lo, out int hi);
                    s.HealMin += lo;
                    s.HealMax += hi;
                    if (HasScaledFlag(entry)) s.HealScaled = true;
                }
                else if (type == MtcEffect)
                {
                    // Only the Add side matters ([End] repeats the component with Remove to undo it).
                    if (s.EffectNum < 0 && IsAddComponent(entry))
                    {
                        s.EffectNum = EffectComponentNum(entry); // effect.mes number (buff/curse)
                        s.EffectCount = Math.Max(1, ParseNamed(entry, "Count:", 1));
                    }
                }
                else if (type == MtcSummon)
                {
                    if (s.SummonProto < 0) s.SummonProto = ParseNamed(entry, "Proto:", -1);
                }
                else if (type == MtcObjFlag)
                {
                    // "…Type: ObjFlag, obj_f_spell_flags, OSF_X, FLAG_ON": the [Begin]/FLAG_ON side sets the
                    // flag; the [End]/FLAG_OFF side undoes it. The three we act on: OSF_SPOKEN_WITH_DEAD
                    // (Conjure Spirit — a dead target becomes a talkable spirit), OSF_CHARMED (Charm) and
                    // OSF_MIND_CONTROLLED (Dominate Will / Control Beast) — see magictech.c:4072-4104.
                    if (entry.IndexOf("FLAG_ON", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (entry.IndexOf("OSF_SPOKEN_WITH_DEAD", StringComparison.OrdinalIgnoreCase) >= 0)
                            s.RaisesSpirit = true;
                        else if (entry.IndexOf("OSF_MIND_CONTROLLED", StringComparison.OrdinalIgnoreCase) >= 0)
                            s.SetsMindControlled = true;
                        else if (entry.IndexOf("OSF_CHARMED", StringComparison.OrdinalIgnoreCase) >= 0)
                            s.SetsCharmed = true;
                    }
                }
                else if (type == MtcMovement)
                {
                    // "…Type: Movement, Move_Location: Teleport_Tile" (Teleportation): pick a KNOWN worldmap
                    // area, then teleport (magictech.c:2665 → ui_wmap_select).
                    if (string.Equals(NamedToken(entry, "Move_Location:"), "Teleport_Tile", StringComparison.OrdinalIgnoreCase))
                        s.TeleportsViaWorldmap = true;
                }
                else if (type < 0) unmodelled++;
            }

            s.DamageMin = dmgMin;
            s.DamageMax = dmgMax;

            // Target type from the +0 line. The engine ORs the plain "AoE:" flag list into every action and
            // the "[Begin]AoE:" list into the BEGIN action (magictech_build_aoe_info) — the union is what the
            // targeting UI reads (spell_ui: target_params[BEGIN]). Later action lists ([End]AoE:/[Callback]AoE:)
            // must NOT leak into targeting, so only the plain + [Begin]-prefixed fields count.
            string aoeEntry = _spellList?.Get(key + AoeOffset);
            string beginAoe = BeginTargetSegment(aoeEntry);
            bool tileTarget = beginAoe != null && beginAoe.IndexOf("Tgt_Tile", StringComparison.OrdinalIgnoreCase) >= 0;
            bool selfTarget = beginAoe != null && beginAoe.IndexOf("Tgt_Self", StringComparison.OrdinalIgnoreCase) >= 0;
            s.Target = beginAoe == null ? (dmgMin != null ? SpellTarget.Other : SpellTarget.Self)
                : tileTarget ? SpellTarget.Location
                : selfTarget ? SpellTarget.Self
                : SpellTarget.Other;
            s.AoeRadius = s.StageTargets[(int)SpellStage.Begin].Radius;
            s.Filters = ParseTargetFilters(beginAoe);

            // Offensive (→ makes the target hostile): "Info: aggressive" or any direct damage.
            s.Offensive = aggressiveInfo || Eq(NamedToken(header, "Info:"), "may_be_aggressive");
            return s;
        }

        // The [Begin] AoE flag tokens → our TargetFilter set. Exact token matches (the No_ variants contain
        // their positive counterparts as substrings, so a Contains() check would misread them).
        private static TargetFilter ParseTargetFilters(string beginAoe)
        {
            if (string.IsNullOrEmpty(beginAoe)) return TargetFilter.None;
            TargetFilter f = TargetFilter.None;
            foreach (string raw in beginAoe.Split(' ', ',', '\t', '|'))
            {
                string tok = raw.Trim();
                if (tok.Length == 0) continue;
                if (Eq(tok, "Tgt_Obj_No_Self")) f |= TargetFilter.NoSelf;
                else if (Eq(tok, "Tgt_Obj_ST_Critter_Animal")) f |= TargetFilter.RequireAnimal;
                else if (Eq(tok, "Tgt_Obj_No_ST_Critter_Animal")) f |= TargetFilter.ExcludeAnimal;
                else if (Eq(tok, "Tgt_Obj_ST_Critter_Undead")) f |= TargetFilter.RequireUndead;
                else if (Eq(tok, "Tgt_Obj_No_ST_Critter_Undead")) f |= TargetFilter.ExcludeUndead;
                else if (Eq(tok, "Tgt_Obj_No_ST_Critter_Mechanical")) f |= TargetFilter.ExcludeMechanical;
                else if (Eq(tok, "Tgt_Obj_ST_Critter_Dead")) f |= TargetFilter.RequireDead;
                else if (Eq(tok, "Tgt_Obj_No_ST_Critter_Dead")) f |= TargetFilter.ExcludeDead;
                else if (Eq(tok, "Tgt_Obj_ST_Critter_Good")) f |= TargetFilter.RequireGood;
                else if (Eq(tok, "Tgt_Obj_No_T_PC")) f |= TargetFilter.ExcludePc;
            }
            return f;
        }

        private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // The part of the +0 line that feeds BEGIN targeting: the plain and "[Begin]"-prefixed fields only —
        // "[End]AoE: Tgt_Object" and friends are dropped so they can't leak into target selection.
        private static string BeginTargetSegment(string entry)
        {
            if (string.IsNullOrEmpty(entry)) return null;
            var sb = new System.Text.StringBuilder(entry.Length);
            foreach (string field in entry.Split(','))
            {
                string f = field.TrimStart();
                if (f.StartsWith("[", StringComparison.Ordinal) &&
                    !f.StartsWith("[Begin]", StringComparison.OrdinalIgnoreCase))
                    continue;
                sb.Append(field).Append(',');
            }
            return sb.ToString();
        }

        private static int StatIndex(string statKey)
        {
            if (statKey == null) return -1;
            for (int i = 0; i < StatKeys.Length; i++)
                if (string.Equals(StatKeys[i], statKey, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // The MTC_* index of a component entry's "Type:<name>", matched against the names from magictech.mes.
        private int ComponentType(string entry)
        {
            string val = NamedToken(entry, "Type:");
            if (val == null) return -1;
            for (int t = 0; t < _typeNames.Length; t++)
                if (!string.IsNullOrEmpty(_typeNames[t]) && string.Equals(_typeNames[t], val, StringComparison.OrdinalIgnoreCase))
                    return t;
            return -1;
        }

        // "…, Type: Effect, 161, Add, Count: 4" → whether this is the Add side (the [End] action repeats the
        // component with Remove to undo it).
        private static bool IsAddComponent(string entry)
        {
            return entry.IndexOf("Remove", StringComparison.OrdinalIgnoreCase) < 0;
        }

        // "[Begin], …, Type: Effect, 161, Add, …" → the effect.mes number (161) — the field right after "Type: <name>".
        private static int EffectComponentNum(string entry)
        {
            int i = entry.IndexOf("Type:", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return -1;
            int c = entry.IndexOf(',', i + 5); // end of the "Type: <name>" field
            if (c < 0) return -1;
            int p = c + 1;
            int v = ReadInt(entry, ref p);
            return v > 0 ? v : -1;
        }

        // Whether a Dmg_Flags: list contains the Scaled flag (amount driven by aptitude instead of a roll).
        private static bool HasScaledFlag(string entry)
        {
            int i = entry.IndexOf("Dmg_Flags:", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return false;
            int c = entry.IndexOf(',', i);
            string field = c >= 0 ? entry.Substring(i, c - i) : entry.Substring(i);
            return field.IndexOf("Scaled", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static int MatchDmgType(string entry)
        {
            string val = NamedToken(entry, "DmgType:");
            if (val != null)
                for (int t = 0; t < DmgTypeKeys.Length; t++)
                    if (string.Equals(DmgTypeKeys[t], val, StringComparison.OrdinalIgnoreCase)) return t;
            return 0;
        }

        // The first occurrence of "Key:" that starts its own word — so "Cost:" can't match inside
        // "ChargeBeginCost:" (the mes keys share suffixes). -1 if absent.
        private static int FindKey(string entry, string key)
        {
            int i = -1;
            while ((i = entry.IndexOf(key, i + 1, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                if (i == 0 || entry[i - 1] == ',' || char.IsWhiteSpace(entry[i - 1])) return i;
            }
            return -1;
        }

        // The comma-delimited token following a "Key:" label, trimmed (null if absent).
        private static string NamedToken(string entry, string key)
        {
            if (string.IsNullOrEmpty(entry)) return null;
            int i = FindKey(entry, key);
            if (i < 0) return null;
            int p = i + key.Length;
            while (p < entry.Length && (entry[p] == ' ' || entry[p] == '\t')) p++;
            int c = entry.IndexOf(',', p);
            return (c >= 0 ? entry.Substring(p, c - p) : entry.Substring(p)).Trim();
        }

        // "Key: (a @ b)" → the int pair (engine tig_str_parse_named_complex_value; parens optional).
        private static bool ParseComplex(string entry, string key, out int a, out int b)
        {
            a = b = 0;
            if (string.IsNullOrEmpty(entry)) return false;
            int i = FindKey(entry, key);
            if (i < 0) return false;
            int p = i + key.Length;
            SkipSpacesAndParen(entry, ref p);
            int start = p;
            a = ReadInt(entry, ref p);
            if (p == start) return false;
            while (p < entry.Length && (entry[p] == ' ' || entry[p] == '\t' || entry[p] == '@')) p++;
            b = ReadInt(entry, ref p);
            return true;
        }

        // "Key: (name @ b)" → a string key + int pair (engine tig_str_parse_named_complex_str_value).
        private static bool ParseComplexStr(string entry, string key, out string a, out int b)
        {
            a = null; b = 0;
            if (string.IsNullOrEmpty(entry)) return false;
            int i = FindKey(entry, key);
            if (i < 0) return false;
            int p = i + key.Length;
            SkipSpacesAndParen(entry, ref p);
            int start = p;
            while (p < entry.Length && (char.IsLetterOrDigit(entry[p]) || entry[p] == '_')) p++;
            if (p == start) return false;
            a = entry.Substring(start, p - start);
            while (p < entry.Length && (entry[p] == ' ' || entry[p] == '\t' || entry[p] == '@')) p++;
            b = ReadInt(entry, ref p);
            return true;
        }

        private static void SkipSpacesAndParen(string s, ref int p)
        {
            while (p < s.Length && (s[p] == ' ' || s[p] == '\t' || s[p] == '(')) p++;
        }

        // "Dmg: a-b" / "Dmg: a" → the raw range (the engine rolls or aptitude-scales it at cast time).
        private static void ParseRange(string entry, string key, out int lo, out int hi)
        {
            lo = hi = 0;
            int i = FindKey(entry, key);
            if (i < 0) return;
            int p = i + key.Length;
            lo = ReadInt(entry, ref p);
            while (p < entry.Length && (entry[p] == ' ' || entry[p] == '\t')) p++;
            hi = lo;
            if (p < entry.Length && (entry[p] == '-' || entry[p] == 'd'))
            { p++; int v = ReadInt(entry, ref p); if (v > 0) hi = v; }
        }

        private static int ParseNamed(string entry, string key, int fallback)
        {
            if (string.IsNullOrEmpty(entry)) return fallback;
            int i = FindKey(entry, key);
            if (i < 0) return fallback;
            int p = i + key.Length;
            while (p < entry.Length && (entry[p] == ' ' || entry[p] == '\t' || entry[p] == '(')) p++;
            int start = p;
            int v = ReadInt(entry, ref p);
            return p > start ? v : fallback;
        }

        private static int ReadInt(string s, ref int p)
        {
            while (p < s.Length && (s[p] == ' ' || s[p] == '\t')) p++;
            int start = p;
            if (p < s.Length && (s[p] == '-' || s[p] == '+')) p++;
            while (p < s.Length && char.IsDigit(s[p])) p++;
            return p > start && int.TryParse(s.Substring(start, p - start), out int v) ? v : 0;
        }
    }
}
