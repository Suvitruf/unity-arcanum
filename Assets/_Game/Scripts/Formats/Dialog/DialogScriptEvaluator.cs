using System.Collections.Generic;

namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// Evaluates a <c>.dlg</c> line's <c>test</c> (a condition guarding an option) and runs its <c>effect</c>
    /// (consequences when chosen). Ports the engine's runtime mini-language (dialog.c): the string is a list
    /// of 2-letter codes each followed by 1–2 integers; for a test ALL conditions must pass (AND). Comparative
    /// codes use the sign convention: positive arg = "actual ≥ arg", negative = "actual ≤ |arg|".
    ///
    /// Unknown codes reproduce the engine's default branches (dialog.c sub_4150D0 / sub_415BA0): an unknown
    /// TEST fails — the option is hidden; an unknown EFFECT stops the effect string at that token. The shipped
    /// data hits this with author typos (tests `mm`/`st`/`be`/`l9`/`$2`/`$5`, effects `ma`/`ta`/`AD` and the
    /// comment `script-walk away`, read as `sc`, `ri`, then the unknown `pt`). Both are reported through
    /// <see cref="OnUnsupported"/> for visibility.
    /// <para>The codes are matched without regard to case, as the engine's <c>_stricmp</c> does (retail
    /// 0x415179, 0x415C89): the shipped data writes 225 condition and 145 effect codes in capitals
    /// (<c>QU1125 2</c>, <c>MM 42</c>, <c>Re -5</c>).</para>
    /// </summary>
    public static class DialogScriptEvaluator
    {
        /// <summary>Optional sink for unsupported codes (code, arg) — e.g. a debug log. Null = silent.</summary>
        public static System.Action<string, int> OnUnsupported;

        private const int BasicSkillCount = 12; // BASIC_SKILL_COUNT — a `sk` value ≥ this is a tech skill
        private const int SkillHaggle = 9, SkillPersuasion = 11; // BASIC_SKILL_HAGGLE / _PERSUATION

        // What a string that ends in the middle of a code is read as: no engine code, so a test fails
        // (retail 0x415156) and an effect stops (0x415C50).
        private const string BrokenCode = "\0\0";

        public static bool TestPasses(string test, IDialogContext ctx) => TestPasses(test, ctx, false);

        internal static bool TestPasses(string test, IDialogContext ctx, bool allowStatTests)
        {
            if (string.IsNullOrEmpty(test) || ctx == null) return true;
            foreach (Token t in Tokenize(test))
                if (!EvalTest(t, ctx, allowStatTests))
                    return false;
            return true;
        }

        /// <summary>Runs the effect. If it contains an <c>fl</c> (goto), returns that line via
        /// <paramref name="gotoOverride"/> (else -1) so the conversation can jump there.</summary>
        public static void RunEffect(string effect, IDialogContext ctx, out int gotoOverride)
            => gotoOverride = RunEffect(effect, ctx).FinalSayLine;

        /// <summary>Runs the effect and reports everything it directed beyond state mutation (final say,
        /// mid-dialog redirect, generated refusal/acknowledgement reply, post-dialog service UI).</summary>
        public static DialogEffectResult RunEffect(string effect, IDialogContext ctx)
        {
            var result = new DialogEffectResult();
            if (string.IsNullOrEmpty(effect) || ctx == null) return result;
            foreach (Token t in Tokenize(effect))
            {
                if (RunEffect(t, ctx, result)) continue;
                // An unknown action aborts the rest of the effect string — and with it a `co` met earlier:
                // the engine returns before the attack it only noted (retail 0x415CB9, 0x415C50).
                result.Attack = false;
                return result;
            }

            // The attack is made once the whole string has been read, so a parting line named by `fl` is
            // said whichever of the two codes comes first.
            if (result.Attack) ctx.StartCombat();
            return result;
        }

        private static bool EvalTest(Token t, IDialogContext ctx, bool allowStatTests)
        {
            switch (t.Code)
            {
                // basic_skill_level (0…20), the same figure `sk` compares — not the points.
                case "ps": return Cmp(ctx.BasicSkillLevel(SkillPersuasion), t.A);
                case "ha": return Cmp(ctx.BasicSkillLevel(SkillHaggle), t.A);
                case "ch": return Cmp(ctx.Charisma, t.A);
                case "pe": return Cmp(ctx.Perception, t.A);
                case "le": return Cmp(ctx.Level, t.A);
                case "re": return Cmp(ctx.NpcReaction, t.A);
                case "$$": return Cmp(ctx.PartyGold, t.A); // the PC's gold plus the followers'

                // Race gate (engine DIALOG_COND_RA, STAT_RACE): +N → must be race N−1, −N → must not be.
                case "ra": return t.A > 0 ? ctx.PcRace + 1 == t.A : ctx.PcRace + 1 != -t.A;
                case "al": return Cmp(ctx.Alignment, t.A);                                     // alignment ≥/≤
                case "ss": return Cmp(ctx.StoryState, t.A);                                    // story state ≥/≤
                case "ru": return t.A >= 0 ? ctx.RumorKnown(t.A) : !ctx.RumorKnown(-t.A);      // know / not-know rumor
                case "rp": return t.A > 0 ? ctx.HasReputation(t.A) : !ctx.HasReputation(-t.A); // have / not-have rep
                case "me": return t.A == 0 ? !ctx.HasMetNpc : (t.A != 1 || ctx.HasMetNpc);     // met-before gate

                case "gf": return ctx.GlobalFlag(t.A) == t.B;
                case "gv": return ctx.GlobalVar(t.A) == t.B;
                case "pf": return ctx.PcFlag(t.A) == t.B;
                case "pv": return ctx.PcVar(t.A) == t.B;
                case "lf": return ctx.LocalFlag(t.A) == t.B;
                case "lc": return ctx.LocalCounter(t.A) == t.B;
                case "qu": return ctx.Quest(t.A) == t.B;
                case "qb": return ctx.Quest(t.A) <= t.B;
                case "qa": return ctx.Quest(t.A) >= t.B;

                case "in": return t.A >= 0 ? ctx.HasItem(t.A, true) : ctx.HasItem(-t.A, false);
                case "ni": return t.A >= 0 ? !ctx.HasItem(t.A, true) : !ctx.HasItem(-t.A, false);

                // Skill level (engine DIALOG_COND_SK): A = skill value (basic if < BASIC_SKILL_COUNT, else tech),
                // B = required level (sign convention via Cmp).
                case "sk":
                    return t.A < BasicSkillCount
                        ? Cmp(ctx.BasicSkillLevel(t.A), t.B)
                        : Cmp(ctx.TechSkillLevel(t.A - BasicSkillCount), t.B);
                // Skill TRAINING tier (engine DIALOG_COND_TR): A = combined skill index, B = required tier
                // (0–3; negative = at most, the Cmp sign convention) — gates trainer options.
                case "tr": return Cmp(ctx.SkillTraining(t.A), t.B);
                // The NPC's leader is the PC: 0 = must not be, 1 = must be, any other value passes (retail
                // 0x4156BD; arcanum-ce has the two swapped).
                case "fo": return t.A == 0 ? !ctx.IsNpcFollowingPc : t.A != 1 || ctx.IsNpcFollowingPc;
                case "na": return t.A < 0 ? ctx.Alignment <= t.A : ctx.Alignment >= -t.A;  // alignment, sign-reversed vs `al`
                case "ar": return t.A > 0 ? ctx.AreaKnown(t.A) : !ctx.AreaKnown(-t.A);     // area is / isn't known

                // Magick(+)/tech(−) aptitude (engine DIALOG_COND_MA / _TA): ma reads the aptitude, ta its
                // negation — both with the Cmp sign convention (positive arg ≥, negative ≤).
                case "ma": return Cmp(ctx.MagickAptitude, t.A);
                case "ta": return Cmp(-ctx.MagickAptitude, t.A);
                // Spell-college level (DIALOG_COND_SC): A = college; B > 0 = at least B, B <= 0 = at most −B —
                // so `sc A 0` asks for NO spell of the college (retail 0x415AC7).
                case "sc": return t.B > 0 ? ctx.SpellCollegeLevel(t.A) >= t.B : ctx.SpellCollegeLevel(t.A) <= -t.B;
                // Party has a follower named A / lacks the one named −A (DIALOG_COND_PA).
                case "pa": return t.A >= 0 ? ctx.PartyHasMemberNamed(t.A) : !ctx.PartyHasMemberNamed(-t.A);
                // NPC jilted / waiting (DIALOG_COND_WT / _WA): with the flag set only 0 fails, with it clear
                // only 1 does.
                case "wt": return ctx.IsNpcJilted ? t.A != 0 : t.A != 1;
                case "wa": return ctx.IsNpcWaiting ? t.A != 0 : t.A != 1;
                case "rq": return t.A >= 0 ? ctx.RumorQuelled(t.A) : !ctx.RumorQuelled(-t.A);
                // PC's current worldmap area (DIALOG_COND_IA / area_of_object): +N must be in N, −N must not.
                case "ia": return t.A > 0 ? ctx.PcArea == t.A : ctx.PcArea != -t.A;

                // Author typos in the shipped data — NOT in the engine's condition table (off_5A06BC):
                // `mm` (01823citizen.dlg 635–638), `st` (01066thorvalddialogue.dlg 676/677), `be`
                // (01076myrthdialogue.dlg 270). The engine's unknown-condition default fails the test
                // (sub_4150D0 `default: return false`), so these options never show in retail.
                // Only verified stock records opt in to the two missing stat comparisons.
                case "mm": return false;
                case "st": return allowStatTests && Cmp(ctx.Strength, t.A);
                case "be": return allowStatTests && Cmp(ctx.Beauty, t.A);

                default:
                    OnUnsupported?.Invoke(t.Code, t.A);
                    return false; // engine: an unknown condition fails the whole test (the option is hidden)
            }
        }

        /// <summary>Applies one effect token. Returns false when the engine would stop processing the
        /// effect string here (its unknown-action default, sub_415BA0 `default: return`).</summary>
        private static bool RunEffect(Token t, IDialogContext ctx, DialogEffectResult result)
        {
            switch (t.Code)
            {
                case "$$": // +N: gold from nowhere to the PC; −N: the party pays the NPC
                    if (t.A > 0) ctx.Gold += t.A;
                    else if (t.A < 0) ctx.TakePartyGold(-t.A);
                    break;
                case "re": ApplyMode(t, ctx.NpcReaction, ctx.AdjustReaction, ctx.SetReaction); break; // reaction
                case "al": ApplyMode(t, ctx.Alignment, ctx.AdjustAlignment, ctx.SetAlignment); break; // alignment
                case "fl": result.FinalSayLine = t.A; break;                                          // final say + end
                case "co": result.Attack = true; break; // carried out after the last code
                case "fp": ctx.GiveFatePoint(); break;
                case "xp": ctx.GiveXp(t.A); break;        // quest XP (host: quest_get_xp → critter_give_xp)
                case "jo": FollowGate(t, ctx, result, false); break;
                case "nk": ctx.KillNpc(); break;          // kill the speaking NPC
                case "ss": ctx.SetStoryState(t.A); break; // global story milestone
                case "ru": ctx.SetRumorKnown(t.A); break; // learn a rumor
                case "tr": ctx.SetSkillTraining(t.A, t.B); break; // trainer grants a training tier
                case "mm": ctx.MarkAreaKnown(t.A); break; // reveal a world-map area
                case "rq": ctx.SetRumorQuelled(t.A); break;        // rumor_qstate_set (no un-quell exists)
                case "or": ctx.SetNpcOrigin(t.A); break;           // critter_origin_set
                case "np": ctx.EnqueueNewspaper(t.A, t.B != 0); break; // newspaper_enqueue(num, priority)
                case "wa": ctx.NpcWaitHere(); break;               // ai_npc_wait — wait-here order
                case "sc": ctx.NpcStayClose(); break;              // critter_stay_close
                case "so": ctx.NpcSpreadOut(); break;              // critter_spread_out
                case "rp":
                    if (t.A > 0) ctx.AddReputation(t.A);
                    else ctx.RemoveReputation(-t.A);
                    break;

                case "uw": FollowGate(t, ctx, result, true); break;

                // Service orders — the NPC acknowledges (generic 2100–2199), the dialog ends, and the
                // host opens the matching UI (engine field_17E8 5/7/8/9 → dialog_ui_process_option).
                case "ce": ServiceOrder(ctx, result, DialogPostAction.CharacterSheet); break;
                case "su": ServiceOrder(ctx, result, DialogPostAction.Schematics); break;
                case "ii": ServiceOrder(ctx, result, DialogPostAction.IdentifyItems); break;
                case "ri": ServiceOrder(ctx, result, DialogPostAction.RepairItems); break;

                case "et": ExpertTrainingGate(t, ctx, result); break;

                case "gf": ctx.SetGlobalFlag(t.A, t.B); break;
                case "gv": ctx.SetGlobalVar(t.A, t.B); break;
                case "pf": ctx.SetPcFlag(t.A, t.B); break;
                case "pv": ctx.SetPcVar(t.A, t.B); break;
                case "lf": ctx.SetLocalFlag(t.A, t.B); break;
                case "lc": ctx.SetLocalCounter(t.A, t.B); break;
                case "qu": ctx.SetQuest(t.A, t.B); break;

                case "in": ctx.TransferItem(t.A >= 0 ? t.A : -t.A, t.A >= 0); break; // +PC→NPC / −NPC→PC
                case "lv": ctx.DisbandNpc(); break;                                  // NPC leaves the party (critter_disband)

                // Author typos in the shipped data — NOT in the engine's action table (off_5A0750): the
                // debug trainer dialog (01511trainer.dlg 151–160) "sets" aptitude with nonexistent
                // `ma`/`ta` effects. The engine's unknown-action default stops the effect string
                // (sub_415BA0 `default: return`), so they do nothing in retail.
                case "ma":
                case "ta": return false;

                default:
                    OnUnsupported?.Invoke(t.Code, t.A);
                    return false; // engine: an unknown action aborts the rest of the effect string
            }
            return true;
        }

        // A ce/su/ii/ri service order: the dialog ends (the option's response target is NOT followed) and
        // the UI opens. The engine also prepares the NPC's "as you wish" line (generic 2100–2199) but
        // never says it — the reply is kept for hosts that want it.
        private static void ServiceOrder(IDialogContext ctx, DialogEffectResult result, DialogPostAction action)
        {
            result.PostAction = action;
            result.NpcReply = ctx.GeneratedNpcLine(2100, 2199) ?? "As you wish.";
        }

        // `jo/uw <force> <line>`: admission first, then follow/unwait and redirect, or a generated refusal.
        private static void FollowGate(Token t, IDialogContext ctx, DialogEffectResult result, bool unwait)
        {
            bool force = t.A != 0;
            int reason = ctx.CheckNpcFollow(force);
            if (reason == 0)
            {
                if (unwait) ctx.NpcUnwait(force);
                else ctx.RecruitNpc(force);
                result.ContinueAtLine = t.B;
                return;
            }
            // dialog_copy_npc_wont_follow_msg (dialog.c:751), followed by the selected option's
            // original target and a generic PC acknowledgement (600..699).
            int range = reason switch
            {
                1 => 1600,
                2 => 1700,
                3 => 1800,
                4 => 2600,
                5 => 2700,
                6 => 2800,
                7 => 2900,
                _ => 0,
            };
            result.NpcReply = range != 0 ? ctx.GeneratedNpcLine(range, range + 99) ?? "" : "";
            result.ReturnOptionText = ctx.GeneratedPcLine(600, 699) ?? "...";
        }

        // `et <skill> <line>` is a pure gate: effective level >=9 and Apprentice training.
        // Its refusal option retains the selected response's authored target, like follower refusals.
        private static void ExpertTrainingGate(Token t, IDialogContext ctx, DialogEffectResult result)
        {
            const int expertMinLevel = 9;   // skill_level_training_tbl[TRAINING_EXPERT]
            const int apprentice = 1;       // TRAINING_APPRENTICE
            int level = t.A < BasicSkillCount
                ? ctx.BasicSkillLevel(t.A)
                : ctx.TechSkillLevel(t.A - BasicSkillCount);

            if (level < expertMinLevel)
                result.NpcReply = ctx.GeneratedNpcLine(6200, 6299) ?? "You haven't the skill for expert training yet.";
            else if (ctx.SkillTraining(t.A) < apprentice)
                result.NpcReply = ctx.GeneratedNpcLine(6300, 6399) ?? "You need apprentice training first.";
            else
            {
                result.ContinueAtLine = t.B;
                return;
            }

            result.ReturnOptionText = ctx.GeneratedPcLine(600, 699) ?? "I see.";
        }

        // positive arg → actual ≥ arg; negative arg → actual ≤ |arg| (engine sign convention).
        private static bool Cmp(int actual, int arg) => arg >= 0 ? actual >= arg : actual <= -arg;

        // `al`/`re` operator semantics: +/− adjust by (signed) value, >/< clamp-set toward value, else set.
        private static void ApplyMode(Token t, int current, System.Action<int> adjust, System.Action<int> set)
        {
            switch (t.Op)
            {
                case '+':
                case '-': adjust(t.A); break;
                case '>':
                    if (current < t.A) set(t.A);
                    break;
                case '<':
                    if (current > t.A) set(t.A);
                    break;
                default: set(t.A); break;
            }
        }

        private readonly struct Token
        {
            public readonly string Code;
            public readonly int A;
            public readonly int B;
            public readonly char Op;

            public Token(string code, int a, int b, char op)
            {
                Code = code;
                A = a;
                B = b;
                Op = op;
            }
        }

        // Scan code (2 chars, alpha or '$'), an optional operator (+ > <, or '-' as a sign), then 1–2 ints.
        private static IEnumerable<Token> Tokenize(string s)
        {
            int i = 0, n = s.Length;
            while (i < n)
            {
                while (i < n && !IsCodeChar(s[i])) i++; // skip to a code start
                if (i >= n) yield break;
                if (i + 1 >= n)
                {
                    yield return new Token(BrokenCode, 0, 0, '=');
                    yield break;
                }

                string code = LowerCode(s[i], s[i + 1]);
                i += 2;
                char op = '='; // '=' set, '+'/'-' adjust, '>'/'<' clamp-set (used by `al`/`re`)
                int j = i;
                while (j < n && s[j] == ' ') j++;
                if (j < n && (s[j] == '+' || s[j] == '>' || s[j] == '<' || s[j] == '-')) op = s[j];
                int a = ReadInt(s, ref i, out bool gotA); // ReadInt skips +/>/< and consumes a leading '-'
                int b = ReadInt(s, ref i, out _);
                yield return new Token(code, gotA ? a : 0, b, op);
            }
        }

        private static bool IsCodeChar(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '$';

        // The two characters of a code, capitals folded as _stricmp folds them (ASCII letters only).
        private static string LowerCode(char first, char second)
        {
            if (first >= 'A' && first <= 'Z') first = (char)(first + 32);
            if (second >= 'A' && second <= 'Z') second = (char)(second + 32);
            return new string(new[] { first, second });
        }

        // Reads an optional signed integer at i (skipping leading spaces/punctuation but NOT letters, which
        // start the next code). Advances i past it; sets got=false if no number was found before a code/end.
        private static int ReadInt(string s, ref int i, out bool got)
        {
            int n = s.Length;
            while (i < n && !char.IsDigit(s[i]) && s[i] != '-')
            {
                if (IsCodeChar(s[i]))
                {
                    got = false;
                    return 0;
                } // next code reached → no number here

                i++;
            }

            if (i >= n)
            {
                got = false;
                return 0;
            }

            int sign = 1;
            if (s[i] == '-')
            {
                sign = -1;
                i++;
            }

            int v = 0;
            bool any = false;
            while (i < n && char.IsDigit(s[i]))
            {
                v = v * 10 + (s[i] - '0');
                i++;
                any = true;
            }

            got = any;
            return any ? sign * v : 0;
        }
    }
}
