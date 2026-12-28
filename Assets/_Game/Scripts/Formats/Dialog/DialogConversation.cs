using System;
using System.Collections.Generic;

namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// Runtime state of one conversation — a port of the engine's <c>DialogState</c> machine (dialog.c
    /// <c>sub_412FD0</c> start, <c>sub_413130</c> pick, <c>sub_414810</c> dispatch, <c>sub_414E60</c> /
    /// <c>sub_416840</c> / <c>sub_416C10</c> node display). The UI shows <see cref="NpcText"/> and
    /// <see cref="Options"/>, then calls <see cref="Pick"/> with the chosen option.
    /// <para>
    /// Every option carries an <b>action</b> (the engine's <c>field_17F0</c> / <c>field_1804</c> /
    /// <c>field_1818</c> triple): go to a line, end, or step into an engine-generated sub-dialog — paying
    /// money, apprentice training, rumors, the insult, healing, directions, marking an area, the story
    /// remark, newspapers. The sub-dialogs build their NPC reply and options from the generated-dialog
    /// tables rather than from the <c>.dlg</c>.
    /// </para>
    /// <para>
    /// When the conversation ends, <see cref="EndScriptLine"/> tells the caller whether to hand control
    /// back to the NPC's <c>SAP_DIALOG</c> script (the response-number sign convention, <c>sub_417590</c>):
    /// 0 ⇒ continue the script after the <c>SAT_DIALOG</c> that opened us; a positive value ⇒ jump the
    /// script to that line; −1 ⇒ nothing to run. <see cref="PostAction"/> names a screen to open.
    /// </para>
    /// </summary>
    public sealed class DialogConversation
    {
        // Option actions — the engine's sub_414810 switch, same numbering.
        private const int ActGoTo = 0, ActEnd = 1, ActEndScript = 2, ActBarter = 3, ActPay = 4,
            ActOfferTraining = 5, ActAskTrainingMoney = 6, ActPerformTraining = 7,
            ActAskRumorMoney = 8, ActTellRumor = 9, ActInsult = 10,
            ActOfferHealing = 11, ActOfferMagickHealing = 12, ActOfferPoisonHealing = 13,
            ActAskSkillMoney = 14, ActAskSpellMoney = 15, ActUseSkill = 16, ActUseSpell = 17,
            ActOfferDirections = 18, ActAskDirectionsMoney = 19, ActGiveDirections = 20,
            ActOfferMarkArea = 21, ActAskMarkAreaMoney = 22, ActMarkArea = 23,
            ActCheckStory = 24, ActAskNewspapers = 25, ActTodayNewspaper = 26, ActOlderNewspapers = 27,
            ActAskNewspaperMoney = 28, ActBuyNewspaper = 29, ActWorldMap = 30;

        private const int BasicSkillCount = 12;      // BASIC_SKILL_COUNT
        private const int SkillHeal = 10;            // SKILL_HEAL
        private const int CollegeNecromanticWhite = 12;
        private const int SpellMinorHealing = 60, SpellHaltPoison = 61, SpellMajorHealing = 62, SpellResurrect = 64;
        private const int SocialClassWizard = 2;
        private const int ArmorUnderwear = 0, ArmorBarbarian = 7;
        private const uint SpellInvisible = 0x1, SpellElementalBody = 0x3C, SpellPolymorphed = 0x20000, SpellShrunk = 0x80000;
        private const int LeagueTiles = 3168;
        private const int TrainingCost = 100, NewspaperCost = 2;

        private sealed class Option
        {
            public DialogLine Line;  // what the UI shows (text already resolved) + the authored effect
            public int Action;
            public int Value;
            public int Extra;
            public string Payload;   // the token's parameter text ("$10,1000-1005", "3,10")
        }

        private readonly DialogScript _script;
        private readonly IDialogContext _ctx;
        private readonly List<Option> _options = new List<Option>();
        private string _reply;
        private SpeechId _speech;
        private bool _ended;
        private int _syntheticNum = -100;

        // dialog_ask_money's continuation (field_17F0[2] / field_1804[2]): what happens once the PC pays.
        private int _paidAction, _paidValue;
        // dialog_offer_directions stores the asking price for the area options that follow.
        private int _directionsCost;

        public int CurrentLine { get; private set; }
        private readonly int? _fixedIq;
        public int PlayerIq => _fixedIq ?? _ctx?.Intelligence ?? 20;

        /// <summary>Whom the NPC speaks to: some lines are worded, and some recorded, otherwise for a woman.</summary>
        public bool PcIsMale => _ctx?.PcIsMale ?? true;

        /// <summary>The conversation ended on the NPC's last word (engine end reason 4: an <c>fl</c>
        /// effect, a hostile NPC, an insult taken badly, a greeting that refuses to talk). The line is in
        /// <see cref="NpcText"/>; the host floats it over the NPC and closes at once — there is no option
        /// to pick and no script to resume (<c>dialog_ui_process_option</c> case 4, retail 0x567F57). When
        /// this holds right after construction, no conversation was opened at all
        /// (<c>dialog_ui_start_dialog</c>, dialog_ui.c:164).</summary>
        public bool FinalSay { get; private set; }

        /// <summary>The conversation is over: see <see cref="FinalSay"/>, <see cref="EndScriptLine"/> and
        /// <see cref="PostAction"/> for how.</summary>
        public bool Ended => _ended;

        /// <summary>Valid after <see cref="Pick"/> returns false: the <c>SAP_DIALOG</c> script line to resume
        /// at (0 = right after the opening <c>SAT_DIALOG</c>), or −1 when no script should run.</summary>
        public int EndScriptLine { get; private set; } = -1;

        /// <summary>Valid after <see cref="Pick"/> returns false: a screen the host should open (engine
        /// <c>field_17E8</c> 5–9 — a <c>ce</c>/<c>su</c>/<c>ii</c>/<c>ri</c> order or the <c>l:</c> world-map
        /// option).</summary>
        public DialogPostAction PostAction { get; private set; }

        /// <summary>With a <see cref="PostAction"/>: the NPC's generated "as you wish" acknowledgement, to
        /// float as the closing speech.</summary>
        public SpokenLine ClosingReply { get; private set; }

        public DialogConversation(DialogScript script, int startLine = 1, int? playerIq = null, IDialogContext ctx = null)
        {
            _script = script;
            _fixedIq = playerIq;
            _ctx = ctx;

            // sub_412FD0: a hostile NPC answers with its race-specific insult and the dialog is over.
            if (_ctx != null && !_ctx.NpcIsDead && _ctx.NpcIsHostile)
            {
                CurrentLine = startLine;
                EndWithFinalSay(_ctx.GeneratedNpcRaceLine(1000));
                return;
            }

            ShowNode(startLine, true);
        }

        // The state of a line said without a conversation (dialog_state_init, dialog.c:574): no file for
        // the generic greeting, the script's own file for a line a script floats or prints.
        private DialogConversation(IDialogContext ctx, DialogScript script = null)
        {
            _ctx = ctx;
            _script = script;
        }

        // What the generic greeting is told to leave out for a follower of the one who speaks to it
        // (retail 0x5A0A60): the remarks on the company kept, on spells and on dress.
        private const string FollowerGreeting = "1 0, 2 0, 3 0, 4 0, 5 0, 6 0, 7 0, 8 0";

        /// <summary>The line an NPC answers with when it is spoken to and no conversation comes of it
        /// (dialog.c <c>sub_4132A0</c>, retail 0x4132A0): the generated greeting of a conversation, with
        /// no dialog file behind it. The caller has asked <c>ai_can_speak</c> already. Empty when there is
        /// nothing to say.</summary>
        public static string GenericGreeting(IDialogContext ctx, bool npcFollowsPc)
        {
            var state = new DialogConversation(ctx);
            state.Greeting(npcFollowsPc ? FollowerGreeting : "");
            return state._reply ?? "";
        }

        /// <summary>One line said outside a conversation — what <c>SAT_FLOAT_LINE</c> and
        /// <c>SAT_PRINT_LINE</c> show (dialog.c <c>sub_413A30</c> → <c>sub_416840</c>, retail 0x413A6E):
        /// the line's own effect string runs, the <c>g:</c> / <c>i:</c> tokens give their generated lines,
        /// the text is the one for the PC's gender and its <c>@name@</c> codes are replaced. A line that
        /// is not in the file gives a single blank, as in the engine.</summary>
        public static SpokenLine SayLine(DialogScript script, int line, IDialogContext ctx)
        {
            var state = new DialogConversation(ctx, script);
            state.ShowNode(line, true, false);
            return new SpokenLine(state._reply, state._speech);
        }

        /// <summary>What the NPC is saying now (<c>@name@</c> codes expanded), or null.</summary>
        public string NpcText => DialogText.ForDisplay(_reply);

        /// <summary>The recording of <see cref="NpcText"/>. A line of the dialog names its own; one made up
        /// from the generated tables, a rumor or the greeting of a reputation has none, unless the NPC's
        /// override dialog put its own line in place of the table's (retail 0x416840, 0x418870).</summary>
        public SpeechId Speech => _speech;

        /// <summary>A player option's display text with <c>@name@</c> codes expanded.</summary>
        public string OptionText(DialogLine option) => DialogText.ForDisplay(DialogText.Expand(option.Text, _ctx));

        /// <summary>The player options available now. Never empty while the conversation goes on: when
        /// every authored option is filtered out a generated goodbye is offered, as the engine does
        /// (dialog.c <c>sub_414E60</c>). The list is built once per node, so repeated calls return the
        /// same lines. Empty once the conversation has ended.</summary>
        public List<DialogLine> Options()
        {
            var lines = new List<DialogLine>(_options.Count);
            foreach (Option o in _options) lines.Add(o.Line);
            return lines;
        }

        /// <summary>
        /// Choose an option: run its effect, then its action. Returns false when the conversation ends —
        /// check <see cref="EndScriptLine"/> and <see cref="PostAction"/>.
        /// </summary>
        public bool Pick(DialogLine option)
        {
            if (_script == null || _ended) return false;

            int index = _options.FindIndex(o => o.Line.Num == option.Num);
            if (index < 0) return false;
            Option picked = _options[index];

            // sub_413130: an NPC that can no longer speak (stunned, asleep, killed, in a fight…) ends
            // the conversation with no effect run — an ordinary end (reason 1, retail 0x413192), so the
            // script is resumed after its SAT_DIALOG.
            if (_ctx != null && !_ctx.NpcCanSpeak) return End(0);

            // sub_415BA0: the option's authored effect. It can take the conversation over entirely.
            DialogEffectResult r = DialogScriptEvaluator.RunEffect(picked.Line.Effect, _ctx);

            // A service order (ce/su/ii/ri): the NPC acknowledges, the dialog ends with NO script
            // hand-off, and the host opens the UI (engine dialog_ui_process_option 5/7/8/9).
            if (r.PostAction != DialogPostAction.None)
            {
                PostAction = r.PostAction;
                ClosingReply = r.NpcReply;
                return End(-1);
            }

            // A generated refusal (`et`/`jo`/`uw`): the reply replaces the node's speech; one generated
            // option carries on with the refused option's own action.
            if (r.NpcReply != null)
            {
                SetReply(r.NpcReply);
                _options.Clear();
                AddOption(r.ReturnOptionText ?? "...", picked.Action, picked.Value, picked.Extra);
                return true;
            }

            // A mid-dialog redirect (jo/uw/et success): continue at that line (engine field_17EC + redisplay).
            if (r.ContinueAtLine >= 0 && _script.TryGet(r.ContinueAtLine, out _))
            {
                ShowNode(r.ContinueAtLine, true);
                return !_ended;
            }

            // `fl` (engine end reason 4): that line becomes the NPC's last word — its own effect runs, its
            // text is built — and the dialog is over, with no script hand-off (retail 0x415EA7). A line
            // that is not in the file leaves a blank.
            if (r.FinalSayLine >= 0)
            {
                ShowNode(r.FinalSayLine, true, false);
                return _ended ? false : EndOnCurrentReply();
            }

            // sub_413130: an NPC that turned hostile during the exchange cuts it short with its race's
            // insult. A `co` just carried out is usually such a turn — ai_attack puts the PC on the NPC's
            // enemy list, which makes ai_check_kos answer yes (retail 0x4A9913, ai.c:3467) — but the test
            // is the real one: an NPC the PC leads, one whose SAP_WILL_KOS script says no, or one the
            // attack could not touch goes on to the reply's own response.
            if (_ctx != null && !_ctx.NpcIsDead && _ctx.NpcIsHostile)
                return EndWithFinalSay(_ctx.GeneratedNpcRaceLine(1000));

            var previous = new List<Option>(_options);
            Dispatch(picked.Action, picked.Value, picked.Extra, picked, previous);
            return !_ended;
        }

        // ---- sub_414810 ----

        private void Dispatch(int action, int value, int extra, Option picked, List<Option> previous)
        {
            // Several handlers finish with "whatever the second option of the previous menu did" — the
            // "No" of a money prompt, which holds the way back out (engine field_17F0[1] / field_1804[1]).
            Option back = previous.Count > 1 ? previous[1] : null;
            int backAction = back != null ? back.Action : ActEnd;
            int backValue = back != null ? back.Value : 0;

            switch (action)
            {
                case ActGoTo:
                    if (!_script.TryGet(value, out _)) End(0);
                    else ShowNode(value, true);
                    break;
                case ActEnd: End(0); break;
                case ActEndScript: End(value); break;
                case ActBarter:
                    // dialog_ui_process_option case 3: the trade screen opens — and opening it leaves the
                    // dialog mode, which ends the conversation with no script hand-off (inven_ui.c
                    // sub_572510 → intgame_mode_set(MAIN) → dialog_ui_end_dialog; retail 0x572510,
                    // 0x551B76). The option's response value is never followed.
                    PostAction = DialogPostAction.Barter;
                    End(-1);
                    break;
                case ActPay: Pay(value, backAction, backValue, previous); break;
                case ActOfferTraining: OfferTraining(ParseParams(picked.Payload), value); break;
                case ActAskTrainingMoney:
                {
                    Option last = previous[previous.Count - 1]; // the menu's "forget it"
                    AskMoneyForTraining(value, last.Action, last.Value);
                    break;
                }
                case ActPerformTraining: PerformTraining(value, backAction, backValue); break;
                case ActAskRumorMoney:
                    ParseCostAndList(picked.Payload, out int rumorCost, out List<int> rumors);
                    AskMoneyForRumor(rumorCost, rumors, value);
                    break;
                case ActTellRumor: TellRumor(value, backAction, backValue); break;
                case ActInsult: InsultReply(value, extra, picked, previous); break;
                case ActOfferHealing: OfferHealing(0, value); break;
                case ActOfferMagickHealing: OfferHealing(1, value); break;
                case ActOfferPoisonHealing: OfferHealing(2, value); break;
                case ActAskSkillMoney: AskMoneyForSkill(value, extra); break;
                case ActAskSpellMoney: AskMoneyForSpell(value, extra); break;
                case ActUseSkill: UseSkill(value, backAction, backValue); break;
                case ActUseSpell: UseSpell(value, backAction, backValue); break;
                case ActOfferDirections: OfferDirections(picked.Payload, value, extra, false); break;
                case ActAskDirectionsMoney: AskMoneyForArea(_directionsCost, value, extra, ActGiveDirections); break;
                case ActGiveDirections: GiveDirections(value, backAction, backValue); break;
                case ActOfferMarkArea: OfferDirections(picked.Payload, value, extra, true); break;
                case ActAskMarkAreaMoney: AskMoneyForArea(_directionsCost, value, extra, ActMarkArea); break;
                case ActMarkArea: MarkArea(value, backAction, backValue); break;
                case ActCheckStory: CheckStory(value); break;
                case ActAskNewspapers: AskAboutNewspapers(value); break;
                case ActTodayNewspaper: OfferTodayNewspaper(value); break;
                case ActOlderNewspapers: OfferOlderNewspapers(value); break;
                case ActAskNewspaperMoney:
                {
                    Response(extra, out int a, out int v);
                    AskMoney(NewspaperCost, ActBuyNewspaper, value, a, v);
                    break;
                }
                case ActBuyNewspaper: BuyNewspaper(value, backAction, backValue); break;
                case ActWorldMap:
                    PostAction = DialogPostAction.WorldMap;
                    End(-1);
                    break;
                default: End(0); break;
            }
        }

        // sub_417590: a response value's sign picks the action.
        private static void Response(int response, out int action, out int value)
        {
            if (response > 0)
            {
                action = ActGoTo;
                value = response;
            }
            else if (response < 0)
            {
                action = ActEndScript;
                value = -response;
            }
            else
            {
                action = ActEnd;
                value = 0;
            }
        }

        // ---- sub_414E60 / sub_416840: show a node ----

        // buildOptions = false for a line that is only said (an `fl` parting line, a line a script
        // floats): the engine's sub_413A30 shows the line through sub_416840 alone.
        private void ShowNode(int line, bool runEffects, bool buildOptions = true)
        {
            CurrentLine = line;
            _options.Clear();
            FinalSay = false;

            if (_script == null || !_script.TryGet(line, out DialogLine entry))
            {
                // sub_416840 (retail 0x41686E): a blank reply. The engine leaves the previous node's
                // option slots, emptied, to click; ours offers the generated goodbye.
                SetReply(" ");
                if (buildOptions) OfferGoodbyeOnly();
                return;
            }

            // An NPC line's own effect field runs when the line is DISPLAYED (the crash-site opener
            // carries the first quest + its global flags on line 1's effects, with no other trigger).
            if (runEffects && !string.IsNullOrEmpty(entry.Effect))
                DialogScriptEvaluator.RunEffect(entry.Effect, _ctx, out _);

            string text = entry.Text ?? "";
            if (StartsWithToken(text, 'g'))
            {
                if (!Greeting(text.Substring(2))) return; // the greeting ended or redirected the dialog
            }
            else if (IsToken(text, 'i'))
            {
                SetReply(_ctx?.GeneratedNpcRaceLine(1000));
            }
            else if (StartsWithToken(text, 'm'))
            {
                // "m:$<amount>,<paid response>" — the NPC asks for money outright.
                string p = text.Substring(2);
                int dollar = p.IndexOf('$');
                int comma = p.IndexOf(',', dollar + 1);
                int amount = DlgReader.Atoi(p.Substring(dollar + 1));
                Response(comma >= 0 ? DlgReader.Atoi(p.Substring(comma + 1)) : 0, out int paidA, out int paidV);
                Response(entry.Target, out int noA, out int noV);
                AskMoney(amount, paidA, paidV, noA, noV);
                return;
            }
            else if (StartsWithToken(text, 'r') && Supports(DialogService.Rumors))
            {
                ParseCostAndList(text.Substring(2), out int cost, out List<int> rumors);
                AskMoneyForRumor(cost, rumors, entry.Target);
                return;
            }
            else
            {
                SetReply(new SpokenLine(DialogText.Expand(entry.NpcSpeech(PcIsMale), _ctx), _script.SpeechOf(entry)));
            }

            if (!buildOptions) return;
            foreach (DialogLine raw in _script.OptionsFor(line, PlayerIq, _ctx))
                BuildOption(raw, 0);

            if (_options.Count == 0) OfferGoodbyeOnly();
        }

        private void OfferGoodbyeOnly()
        {
            _options.Clear();
            _options.Add(new Option
            {
                Line = new DialogLine(-1, PcGeneric(400, 499) ?? "Goodbye.", "", 1, "", 0, ""),
                Action = ActEnd,
            });
        }

        // ---- sub_416C10: resolve one option line ----

        private bool BuildOption(DialogLine entry, int depth)
        {
            string text = entry.Text ?? "";
            if (!entry.IsToken)
            {
                Response(entry.Target, out int a, out int v);
                _options.Add(new Option { Line = entry, Action = a, Value = v });
                return true;
            }

            char token = entry.TokenCode;
            string payload = text.Substring(2);
            bool bare = text.Length == 2;
            string display;
            int action, value, extra = 0;
            Response(entry.Target, out action, out value);

            switch (token)
            {
                case 'a' when bare: display = _ctx?.GeneratedPcClassLine(1000); break;
                case 'b' when bare:
                    display = _ctx != null && _ctx.IsNpcFollowingPc ? PcGeneric(1600, 1699) : PcGeneric(300, 399);
                    action = ActBarter;
                    value = entry.Target;
                    break;
                case 'c':
                    display = _ctx != null ? PcGeneric(_ctx.StoryState + 1700, _ctx.StoryState + 1700) : null;
                    action = ActCheckStory;
                    value = entry.Target;
                    break;
                case 'd':
                case 'x':
                {
                    DialogService service = token == 'd' ? DialogService.Directions : DialogService.MarkArea;
                    if (!Supports(service)) return false;
                    ParseCostAndList(payload, out _, out List<int> areas);
                    if (UnknownAreas(areas).Count == 0) return false;
                    display = token == 'd' ? PcGeneric(1300, 1399) : PcGeneric(1400, 1499);
                    action = token == 'd' ? ActOfferDirections : ActOfferMarkArea;
                    value = entry.Target;
                    break;
                }
                case 'e' when bare: display = PcGeneric(400, 499); break;
                case 'f' when bare: display = PcGeneric(800, 899); break;
                case 'h' when bare:
                    if (!Supports(DialogService.Healing)) return false;
                    display = PcGeneric(700, 799);
                    action = ActOfferHealing;
                    value = entry.Target;
                    break;
                case 'i' when bare:
                    display = _ctx?.GeneratedPcClassLine(3000);
                    extra = value;
                    value = action;
                    action = ActInsult;
                    break;
                case 'k' when bare: display = PcGeneric(1500, 1599); break;
                case 'l' when bare:
                    if (!Supports(DialogService.WorldMap)) return false;
                    display = PcGeneric(2300, 2399);
                    action = ActWorldMap;
                    value = entry.Target;
                    break;
                case 'n' when bare: display = PcGeneric(100, 199); break;
                case 'p' when bare:
                    if (!Supports(DialogService.Newspapers)) return false;
                    display = PcGeneric(1900, 1999);
                    action = ActAskNewspapers;
                    value = entry.Target;
                    break;
                case 'q':
                {
                    // Redirect to the quest's line for its current state; that line is resolved in turn.
                    int line = _ctx != null ? _ctx.QuestDialogLine(DlgReader.Atoi(payload)) : -1;
                    if (line == -1 || depth > 8 || !_script.TryGet(line, out DialogLine redirected)) return false;
                    return BuildOption(redirected, depth + 1);
                }
                case 'r':
                    if (!Supports(DialogService.Rumors)) return false;
                    display = _ctx.GeneratedPcClassLine(2000);
                    action = ActAskRumorMoney;
                    value = entry.Target;
                    break;
                case 's' when bare: display = PcGeneric(200, 299); break;
                case 't':
                    if (!Supports(DialogService.Training)) return false;
                    display = PcGeneric(500, 599);
                    action = ActOfferTraining;
                    value = entry.Target;
                    break;
                case 'u':
                {
                    int skill = DlgReader.Atoi(payload);
                    if (!Supports(DialogService.SkillUse) || !_ctx.NpcCanUseSkillOnPc(skill)) return false;
                    AddUseSkillOption(skill, entry.Target, entry);
                    return true;
                }
                case 'w' when bare: display = PcGeneric(1800, 1899); break;
                case 'y' when bare: display = PcGeneric(1, 99); break;
                case 'z':
                    if (!Supports(DialogService.SpellUse)) return false;
                    AddUseSpellOption(DlgReader.Atoi(payload), entry.Target, entry);
                    return true;
                default:
                    // Not a token after all ("Q: what is this?" style text is rare but legal).
                    _options.Add(new Option { Line = entry, Action = action, Value = value });
                    return true;
            }

            if (display == null) return false; // generated tables not loaded — nothing to show
            _options.Add(new Option
            {
                Line = entry.WithText(display),
                Action = action,
                Value = value,
                Extra = extra,
                Payload = payload,
            });
            return true;
        }

        // ---- sub_419260: the generated greeting ("g:" NPC line) ----

        // Returns false when the greeting ended or redirected the dialog (the caller must not build options).
        private bool Greeting(string spec)
        {
            // "<index> <line>" (go to that line) or "<index> fl <line>" (say that line and end), comma
            // separated; a zero line means "skip this check". Retail skips the blanks before the argument
            // (0x4192F1); arcanum-ce lost that loop, which makes its "fl" form unreachable.
            var flags = new int[10];
            var values = new int[10];
            foreach (string part in spec.Split(','))
            {
                string p = part.Trim();
                int space = p.IndexOf(' ');
                if (p.Length == 0 || !char.IsDigit(p[0]) || space < 0) continue;
                int index = DlgReader.Atoi(p);
                if (index < 0 || index >= flags.Length) continue;
                string arg = p.Substring(space).TrimStart();
                if (arg.StartsWith("fl", StringComparison.OrdinalIgnoreCase))
                {
                    flags[index] = 1;
                    values[index] = DlgReader.Atoi(arg.Substring(2));
                }
                else
                {
                    values[index] = DlgReader.Atoi(arg);
                    flags[index] = values[index] != 0 ? 4 : 2;
                }
            }

            SetReply("");
            if (_ctx == null) return true;

            bool wizard = _ctx.NpcSocialClass == SocialClassWizard;
            uint spellFlags = _ctx.PcSpellFlags;
            int armor = _ctx.PcArmorType;

            if ((flags[0] & 2) == 0 && _ctx.NpcIsDead)
                return GreetingOverride(flags[0], values[0], out bool live) ? live : Say(NpcGeneric(1500, 1599));
            if (_ctx.NpcHasSurrendered) return Say(NpcGeneric(3000, 3099));
            if ((flags[1] & 2) == 0 && _ctx.PcHasBadAssociates) return ClassGreeting(1, 18000, !wizard);
            if ((flags[2] & 2) == 0 && (spellFlags & SpellInvisible) != 0) return ClassGreeting(2, 22000, !wizard);
            if ((flags[3] & 2) == 0 && (spellFlags & SpellElementalBody) != 0) return ClassGreeting(3, 19000, !wizard);
            if ((flags[4] & 2) == 0 && (spellFlags & SpellPolymorphed) != 0) return ClassGreeting(4, 20000, !wizard);
            if ((flags[6] & 2) == 0 && (spellFlags & SpellShrunk) != 0)
                return GreetingOverride(flags[6], values[6], out bool live) ? live : Say(_ctx.GeneratedNpcRaceLine(6000));
            if ((flags[7] & 2) == 0 && armor == ArmorUnderwear) return ClassGreeting(7, 16000, false);
            if ((flags[8] & 2) == 0 && armor == ArmorBarbarian) return ClassGreeting(8, 17000, false);
            if ((flags[9] & 2) != 0) return true;
            if (GreetingOverride(flags[9], values[9], out bool continues)) return continues;

            if (Roll(1, 100) <= 20)
            {
                string reputation = _ctx.ReputationGreeting();
                if (!string.IsNullOrEmpty(reputation)) return Say(reputation);
            }

            // reaction_translate: 0 love … 6 hatred.
            int reaction = _ctx.NpcReaction;
            int level = reaction <= 0 ? 6 : reaction <= 20 ? 5 : reaction <= 40 ? 4 : reaction <= 60 ? 3
                : reaction <= 80 ? 2 : reaction <= 100 ? 1 : 0;
            bool met = _ctx.HasMetNpc;
            switch (level)
            {
                case 0: return Say(_ctx.GeneratedNpcClassLine(met ? 11000 : 8000));
                case 1:
                case 2: return Say(_ctx.GeneratedNpcClassLine(met ? 12000 : 9000));
                case 3: return Say(_ctx.GeneratedNpcClassLine(met ? 13000 : 10000));
                case 4:
                case 5: return Say(_ctx.GeneratedNpcRaceLine(met ? 4000 : 2000));
                default: return Say(_ctx.GeneratedNpcRaceLine(met ? 5000 : 3000));
            }

            // (flags, values) per index: 0 dead, 1 bad associates, 2 invisible, 3 elemental body,
            // 4 polymorphed, 6 shrunk, 7 underwear, 8 barbarian armour, 9 the ordinary greeting.
            bool ClassGreeting(int index, int num, bool endsDialog)
            {
                if (GreetingOverride(flags[index], values[index], out bool live)) return live;
                if (endsDialog)
                {
                    EndWithFinalSay(_ctx.GeneratedNpcClassLine(num));
                    return false;
                }

                return Say(_ctx.GeneratedNpcClassLine(num));
            }

            bool Say(SpokenLine line)
            {
                SetReply(line);
                return true;
            }
        }

        // sub_4197D0: a greeting check redirected by the dialog author.
        private bool GreetingOverride(int flags, int line, out bool continues)
        {
            continues = false;
            if ((flags & 1) != 0)
            {
                // "fl": say that line and end.
                ShowNode(line, true, false);
                if (!_ended) EndOnCurrentReply();
                return true;
            }

            if ((flags & 4) != 0)
            {
                ShowNode(line, true);
                return true;
            }

            return false;
        }

        // ---- money (dialog_ask_money / sub_418B30 / sub_418C40) ----

        private void AskMoney(int amount, int paidAction, int paidValue, int noAction, int noValue)
        {
            if (_ctx != null) amount = _ctx.AdjustPrice(amount);
            if (amount == 1) amount = 2;

            SetReply(Format(_ctx?.GeneratedNpcClassLine(1000), amount.ToString()));
            _options.Clear();
            AddOption(PcGeneric(1, 99) ?? "Yes.", ActPay, amount, 0);
            AddOption(PcGeneric(100, 199) ?? "No.", noAction, noValue, 0);
            _paidAction = paidAction;
            _paidValue = paidValue;
        }

        private void Pay(int amount, int backAction, int backValue, List<Option> previous)
        {
            if (_ctx == null || _ctx.Gold < amount)
            {
                Refuse(2000, backAction, backValue);
                return;
            }

            _ctx.PayNpc(amount);
            Dispatch(_paidAction, _paidValue, 0, null, previous);
        }

        // The NPC says a class-specific line; a single "[continue]" option carries on.
        private void Refuse(int num, int action, int value)
        {
            SetReply(_ctx?.GeneratedNpcClassLine(num));
            _options.Clear();
            AddOption(PcGeneric(600, 699) ?? "...", action, value, 0);
        }

        // The NPC is done; the PC thanks it and carries on.
        private void Thank(SpokenLine reply, int action, int value)
        {
            SetReply(reply);
            _options.Clear();
            AddOption(_ctx?.GeneratedPcClassLine(1000) ?? "Thank you.", action, value, 0);
        }

        // ---- training (dialog_offer_training / _ask_money_for_training / _perform_training) ----

        private void OfferTraining(List<int> skills, int backResponse)
        {
            SetReply(_ctx.GeneratedNpcClassLine(3000));
            _options.Clear();
            foreach (int skill in skills)
                AddOption(_ctx.SkillName(skill) ?? "", ActAskTrainingMoney, skill, 0);
            Response(backResponse, out int a, out int v);
            AddOption(PcGeneric(800, 899) ?? "Forget it.", a, v, 0);
        }

        private void AskMoneyForTraining(int skill, int backAction, int backValue)
        {
            if (_ctx.SkillTraining(skill) != 0) Refuse(4000, backAction, backValue);       // already trained
            else if (!_ctx.CanTrainApprentice(skill)) Refuse(5000, backAction, backValue); // not skilled enough
            else AskMoney(TrainingCost, ActPerformTraining, skill, backAction, backValue);
        }

        private void PerformTraining(int skill, int backAction, int backValue)
        {
            _ctx.SetSkillTraining(skill, 1);
            Thank(_ctx.GeneratedNpcClassLine(6000), backAction, backValue);
        }

        // ---- rumors (dialog_ask_money_for_rumor / dialog_tell_rumor) ----

        private void AskMoneyForRumor(int cost, List<int> rumors, int response)
        {
            var fresh = new List<int>();
            foreach (int rumor in rumors)
                if (!_ctx.RumorQuelled(rumor) && !_ctx.RumorKnown(rumor))
                    fresh.Add(rumor);

            Response(response, out int a, out int v);
            if (fresh.Count == 0)
            {
                Refuse(7000, a, v); // "I have no information to impart."
                return;
            }

            int pick = fresh[Roll(0, fresh.Count - 1)];
            if (cost > 0) AskMoney(cost, ActTellRumor, pick, a, v);
            else TellRumor(pick, a, v);
        }

        private void TellRumor(int rumor, int action, int value)
        {
            string text = _ctx.RumorInteractionText(rumor);
            _ctx.SetRumorKnown(rumor);
            Thank(text, action, value);
        }

        // ---- insult (dialog_insult_reply) ----

        private void InsultReply(int action, int value, Option picked, List<Option> previous)
        {
            _ctx.AdjustReaction(-10);
            if (_ctx.NpcReaction > 20) Dispatch(action, value, 0, picked, previous);
            else EndWithFinalSay(_ctx.GeneratedNpcRaceLine(1000)); // "You insolent worm!"
        }

        // ---- healing, skills, spells (dialog_offer_healing … dialog_use_spell) ----

        private void OfferHealing(int menu, int response)
        {
            SetReply(_ctx.GeneratedNpcClassLine(14000));
            _options.Clear();
            int level = _ctx.NpcSpellCollegeLevel(CollegeNecromanticWhite);
            switch (menu)
            {
                case 0:
                    if (Supports(DialogService.SkillUse) && _ctx.NpcCanUseSkillOnPc(SkillHeal))
                        AddUseSkillOption(SkillHeal, response, null);
                    if (level >= 1) AddOption(PcGeneric(1100, 1199) ?? "", ActOfferMagickHealing, response, 0);
                    if (level >= 2) AddOption(PcGeneric(1200, 1299) ?? "", ActOfferPoisonHealing, response, 0);
                    if (level == 5) AddUseSpellOption(SpellResurrect, response, null);
                    break;
                case 1:
                    if (level >= 1) AddUseSpellOption(SpellMinorHealing, response, null);
                    if (level >= 3) AddUseSpellOption(SpellMajorHealing, response, null);
                    break;
                default:
                    if (level >= 2) AddUseSpellOption(SpellHaltPoison, response, null);
                    break;
            }

            Response(response, out int a, out int v);
            AddOption(PcGeneric(800, 899) ?? "Forget it.", a, v, 0);
        }

        private void AddUseSkillOption(int skill, int response, DialogLine? source)
        {
            string text = Format(PcGeneric(900, 999), _ctx.SkillName(skill) ?? "");
            AddOption(text ?? "", ActAskSkillMoney, skill, response, source);
        }

        private void AddUseSpellOption(int spell, int response, DialogLine? source)
        {
            string text = Format(PcGeneric(1000, 1099), _ctx.SpellName(spell) ?? "");
            AddOption(text ?? "", ActAskSpellMoney, spell, response, source);
        }

        private void AskMoneyForSkill(int skill, int response)
        {
            Response(response, out int a, out int v);
            if (_ctx.IsNpcFollowingPc) UseSkill(skill, a, v);
            else AskMoney(_ctx.SkillPrice(skill), ActUseSkill, skill, a, v);
        }

        private void AskMoneyForSpell(int spell, int response)
        {
            Response(response, out int a, out int v);
            if (_ctx.IsNpcFollowingPc) UseSpell(spell, a, v);
            else AskMoney(_ctx.SpellPrice(spell), ActUseSpell, spell, a, v);
        }

        private void UseSkill(int skill, int action, int value)
        {
            _ctx.NpcUseSkillOnPc(skill);
            Thank(_ctx.GeneratedNpcClassLine(15000), action, value); // "It is done."
        }

        private void UseSpell(int spell, int action, int value)
        {
            _ctx.NpcCastSpellOnPc(spell);
            Thank(_ctx.GeneratedNpcClassLine(15000), action, value);
        }

        // ---- directions / mark area (dialog_offer_directions … dialog_mark_area) ----

        private List<int> UnknownAreas(List<int> areas)
        {
            var unknown = new List<int>();
            foreach (int area in areas)
                if (!_ctx.AreaKnown(area))
                    unknown.Add(area);
            return unknown;
        }

        private void OfferDirections(string payload, int response, int offset, bool mark)
        {
            ParseCostAndList(payload, out int cost, out List<int> all);
            List<int> areas = UnknownAreas(all);

            SetReply(mark ? NpcGeneric(500, 599) : NpcGeneric(100, 199));
            _directionsCost = _ctx.IsNpcFollowingPc ? 0 : cost;
            _options.Clear();

            int shown = 0;
            for (; shown < 4 && offset + shown < areas.Count; shown++)
            {
                int area = areas[offset + shown];
                AddOption(_ctx.AreaName(area) ?? "", mark ? ActAskMarkAreaMoney : ActAskDirectionsMoney, area, response);
            }

            if (offset + shown < areas.Count)
            {
                // "[continue]" — the next page of areas. (The engine reads the parameter text from a stale
                // buffer here; we carry it on the option.)
                Option more = AddOption(PcGeneric(600, 699) ?? "...", mark ? ActOfferMarkArea : ActOfferDirections,
                    response, offset + shown);
                more.Payload = payload;
            }
            else
            {
                Response(response, out int a, out int v);
                AddOption(PcGeneric(800, 899) ?? "Forget it.", a, v, 0);
            }
        }

        private void AskMoneyForArea(int cost, int area, int response, int paidAction)
        {
            Response(response, out int a, out int v);
            if (cost > 0) AskMoney(cost, paidAction, area, a, v);
            else if (paidAction == ActMarkArea) MarkArea(area, a, v);
            else GiveDirections(area, a, v);
        }

        private void GiveDirections(int area, int action, int value)
        {
            _ctx.TryAreaBearing(area, out int rotation, out long leagues);
            int range = (leagues < 2 ? 200 : leagues < 100 ? 300 : 400) + 10 * rotation;
            Thank(NpcGeneric(range, range + 9), action, value);
        }

        private void MarkArea(int area, int action, int value)
        {
            _ctx.TryAreaBearing(area, out int rotation, out long leagues);
            int range = (leagues < 2 ? 600 : 700) + 10 * rotation;
            SpokenLine text = NpcGeneric(range, range + 9);
            Thank(leagues < 2 ? text : Format(text, leagues.ToString()), action, value);
            _ctx.MarkAreaKnown(area);
        }

        // ---- story (dialog_check_story) ----

        private void CheckStory(int response)
        {
            Response(response, out int a, out int v);
            Thank(_ctx.GeneratedNpcStoryLine(), a, v);
        }

        // ---- newspapers (dialog_ask_about_buying_newspapers … dialog_buy_newspaper) ----

        private const int NewspaperCurrentSlot = 4;

        private void AskAboutNewspapers(int response)
        {
            SetReply(NpcGeneric(4200, 4299));
            _options.Clear();
            AddOption(PcGeneric(2200, 2299) ?? "", ActAskNewspaperMoney, _ctx.Newspaper(NewspaperCurrentSlot), response);
            AddOption(PcGeneric(2000, 2099) ?? "", ActTodayNewspaper, response, 0);
            AddOption(PcGeneric(2100, 2199) ?? "", ActOlderNewspapers, response, 0);
            Response(response, out int a, out int v);
            AddOption(PcGeneric(800, 899) ?? "Forget it.", a, v, 0);
        }

        private void OfferTodayNewspaper(int response)
        {
            int newspaper = _ctx.Newspaper(NewspaperCurrentSlot);
            string headline = _ctx.NewspaperHeadline(newspaper) ?? "";
            if (headline.Length > 0)
            {
                char last = headline[headline.Length - 1];
                if (last != '.' && last != '?' && last != '!') headline += ".";
                headline += " ";
            }

            SpokenLine question = NpcGeneric(4300, 4399) ?? "";
            SetReply(question.WithText(headline + question.Text)); // "Do you want to buy this newspaper?"
            _options.Clear();
            AddOption(PcGeneric(1, 99) ?? "Yes.", ActAskNewspaperMoney, newspaper, response);
            Response(response, out int a, out int v);
            AddOption(PcGeneric(100, 199) ?? "No.", a, v, 0);
        }

        private void OfferOlderNewspapers(int response)
        {
            var older = new List<int>();
            for (int slot = 0; slot < NewspaperCurrentSlot; slot++)
            {
                int newspaper = _ctx.Newspaper(slot);
                if (newspaper != -1) older.Add(newspaper);
            }

            Response(response, out int a, out int v);
            _options.Clear();
            if (older.Count == 0)
            {
                SetReply(NpcGeneric(4400, 4499)); // "I don't have any older papers."
                AddOption(PcGeneric(600, 699) ?? "...", a, v, 0);
                return;
            }

            SetReply(NpcGeneric(4500, 4599));
            // Each headline option carries this menu's response as its way back (retail 0x41A7E3;
            // arcanum-ce drops the store).
            foreach (int newspaper in older)
                AddOption(_ctx.NewspaperHeadline(newspaper) ?? "", ActAskNewspaperMoney, newspaper, response);
            AddOption(PcGeneric(800, 899) ?? "Forget it.", a, v, 0);
        }

        private void BuyNewspaper(int newspaper, int action, int value)
        {
            _ctx.GiveNewspaper(newspaper);
            Thank(_ctx.GeneratedNpcClassLine(15000), action, value);
        }

        // ---- helpers ----

        private bool Supports(DialogService service) => _ctx != null && _ctx.Supports(service);

        private string PcGeneric(int lo, int hi) => _ctx?.GeneratedPcLine(lo, hi);

        private SpokenLine NpcGeneric(int lo, int hi) => _ctx?.GeneratedNpcLine(lo, hi);

        private int Roll(int lo, int hi) => lo + _random.Next(hi - lo + 1);

        private readonly Random _random = new Random();

        private void SetReply(SpokenLine line)
        {
            _reply = line?.Text ?? "";
            _speech = line?.Speech ?? default;
        }

        private Option AddOption(string text, int action, int value, int extra, DialogLine? source = null)
        {
            // A generated option has no authored effect; one built from an authored token line keeps it.
            DialogLine line = source.HasValue
                ? source.Value.WithText(text)
                : new DialogLine(_syntheticNum--, text, "", 1, "", 0, "");
            var option = new Option { Line = line, Action = action, Value = value, Extra = extra };
            _options.Add(option);
            return option;
        }

        // End reason 4: the NPC has the last word, and the conversation is over. Always false, for Pick.
        private bool EndWithFinalSay(SpokenLine reply)
        {
            SetReply(reply);
            return EndOnCurrentReply();
        }

        private bool EndOnCurrentReply()
        {
            _options.Clear();
            FinalSay = true;
            return End(-1);
        }

        private bool End(int scriptLine)
        {
            // An fl final say ends outright, whatever the last option's response said.
            EndScriptLine = FinalSay ? -1 : scriptLine;
            _ended = true;
            return false;
        }

        private static bool IsToken(string text, char token)
            => text.Length == 2 && char.ToLowerInvariant(text[0]) == token && text[1] == ':';

        private static bool StartsWithToken(string text, char token)
            => text.Length >= 2 && char.ToLowerInvariant(text[0]) == token && text[1] == ':';

        private static SpokenLine Format(SpokenLine line, string arg) => line?.WithText(Format(line.Text, arg));

        // C printf with a single %d / %s argument.
        private static string Format(string format, string arg)
        {
            if (format == null) return null;
            int at = format.IndexOf('%');
            while (at >= 0 && at + 1 < format.Length)
            {
                char c = format[at + 1];
                if (c == 'd' || c == 's') return format.Substring(0, at) + arg + format.Substring(at + 2).Replace("%%", "%");
                at = format.IndexOf('%', at + 2);
            }

            return format;
        }

        // "<junk>$<cost>,<list>" — a price followed by a parameter list.
        private static void ParseCostAndList(string payload, out int cost, out List<int> values)
        {
            payload = payload ?? "";
            int dollar = payload.IndexOf('$');
            cost = dollar >= 0 ? DlgReader.Atoi(payload.Substring(dollar + 1)) : 0;
            int comma = payload.IndexOf(',', dollar + 1);
            values = comma >= 0 ? ParseParams(payload.Substring(comma + 1)) : new List<int>();
        }

        /// <summary>A comma-separated list of numbers and <c>a-b</c> ranges, at most 100 values — engine
        /// <c>dialog_parse_params</c> (0x417F90).</summary>
        internal static List<int> ParseParams(string text)
        {
            var values = new List<int>();
            foreach (string part in (text ?? "").Split(','))
            {
                if (values.Count >= 100) break;
                int dash = part.IndexOf('-');
                if (dash >= 0)
                {
                    int start = DlgReader.Atoi(part.Substring(0, dash));
                    int end = DlgReader.Atoi(part.Substring(dash + 1));
                    for (; start <= end && values.Count < 100; start++) values.Add(start);
                }
                else values.Add(DlgReader.Atoi(part));
            }

            return values;
        }
    }
}
