using System.Collections.Generic;
using Arcanum.Formats.Script;

namespace Arcanum.Script
{
    /// <summary>
    /// Executes a parsed <c>.scr</c> script. Ports the engine's execution model (arcanum-ce
    /// <c>script_execute</c> / <c>script_execute_condition</c> / <c>script_execute_action</c>): a flat list of
    /// entries run from a start line, each evaluating a condition and running its <c>action</c> (true) or
    /// <c>els</c> (false); the action returns a control code that advances, jumps, or returns.
    /// <para>World operations and state queries go through <see cref="IScriptHost"/>. Unsupported
    /// opcode values produce warnings; recognizing an opcode does not mean every underlying engine
    /// system has full native parity. See documentation_unity/scripting.md.</para>
    /// </summary>
    public sealed class ScriptVm
    {
        // Control-flow sentinels (engine script.c).
        private const int Next = -1;
        private const int ReturnAndSkipDefault = -2;
        private const int ReturnAndRunDefault = -3;
        private const int MaxIterations = 1000; // engine's runaway guard

        private object[] _loopSet;   // SAT_LOOP_FOR — the focus set being iterated (null = no active loop)
        private int _loopIndex, _loopForLine;
        private int _callDepth;              // SAT_CALL_SCRIPT nesting (guards runaway recursion)
        private const int MaxCallDepth = 16;

        // The file + line currently executing, so control-flow actions (LOOP_FOR) can scan for their LOOP_END.
        private ScriptFile _exFile;
        private int _exLine;

        private readonly IScriptHost _host;
        private readonly IScriptGlobals _globals;
        private readonly HashSet<string> _warned = new HashSet<string>(); // log each unimplemented opcode once

        /// <summary>Warning sink for unimplemented opcodes (the runtime wires Debug.LogWarning). Static so the
        /// assembly stays engine-free (<c>noEngineReferences</c>); null ⇒ silent.</summary>
        public static System.Action<string> Log;

        /// <summary>The dice for <c>SAT_RANDOM</c> (engine <c>random_between</c>). Swap for a seeded instance in tests.</summary>
        public System.Random Rng = new System.Random();

        public ScriptVm(IScriptHost host, IScriptGlobals globals = null)
        {
            _host = host;
            _globals = globals ?? new ScriptGlobals();
        }

        /// <summary>Session-global script state (vars/flags/story/quests). The runtime backs this with the same
        /// GameState/CharacterStory the dialog system uses, so scripts and dialogs share one store.</summary>
        public IScriptGlobals Globals => _globals;

        /// <summary>Runs <paramref name="file"/> from <paramref name="startLine"/>. Returns whether the engine's
        /// <i>default</i> behaviour for the attachment point should still run afterwards (engine <c>run_default</c>)
        /// — e.g. a door whose use-script didn't teleport should still toggle open/closed.</summary>
        public bool Execute(ScriptFile file, ScriptContext ctx, int startLine = 0)
        {
            if (file == null || file.Entries.Count == 0) return true;

            int line = startLine;
            bool runDefault = false;

            for (int iter = 0; iter < MaxIterations; iter++)
            {
                if (line < 0 || line >= file.Entries.Count) break;

                _exFile = file; _exLine = line; // for control-flow actions that need to scan the file
                int next = ExecuteCondition(file.Entries[line], ctx);
                if (next == Next)
                {
                    if (line < file.Entries.Count - 1) line++;
                    else next = ReturnAndSkipDefault; // ran off the end → stop, skip default
                }
                else
                {
                    line = next;
                }

                if (next == ReturnAndSkipDefault || next == ReturnAndRunDefault)
                {
                    if ((file.Flags & 4u) != 0) { ctx.RemoveScript = true; ctx.ScriptNum = 0; } // SF_AUTO_REMOVING
                    runDefault = next == ReturnAndRunDefault;
                    break;
                }
            }
            if (ctx.NextScriptNum is int number)
            {
                ctx.ScriptNum = number;
                ctx.RemoveScript = number == 0;
            }
            return runDefault;
        }

        private int ExecuteCondition(ScriptCondition c, ScriptContext ctx)
        {
            bool met = EvaluateCondition(c, ctx);
            return ExecuteAction(met ? c.Action : c.Els, ctx);
        }

        private bool EvaluateCondition(ScriptCondition c, ScriptContext ctx)
        {
            switch ((Sct)c.Type)
            {
                case Sct.True:
                    return true;
                case Sct.Eq:
                    return GetValue(c.OpType[0], c.OpValue[0], ctx) == GetValue(c.OpType[1], c.OpValue[1], ctx);
                case Sct.Le:
                    return GetValue(c.OpType[0], c.OpValue[0], ctx) <= GetValue(c.OpType[1], c.OpValue[1], ctx);
                case Sct.GlobalFlag:
                    return _globals.GetFlag(GetValue(c.OpType[0], c.OpValue[0], ctx)) != 0;
                case Sct.LocalFlag:
                    return (ctx.LocalFlags & (1u << GetValue(c.OpType[0], c.OpValue[0], ctx))) != 0;

                // Object state (op[0] = focus set). Resolve the set and count matches: true when ≥1 matches and
                // either all match or op[0] is an "any-of" SFO (engine: matched != 0 && (matched == cnt || sfo_is_any)).
                case Sct.ObjIsOpen: return EvalObjSet(c, ctx, _host.IsOpen);
                case Sct.ObjIsDead: return EvalDead(c, ctx);
                case Sct.ObjIsSwitchedOff: return EvalObjSet(c, ctx, _host.IsSwitchedOff);
                case Sct.ObjFollowingPc: // native compares two singular focus operands, including retained wait leaders
                    return _host.IsFollowingPc(GetObj(c.OpType[0], c.OpValue[0], ctx), GetObj(c.OpType[1], c.OpValue[1], ctx));
                case Sct.ObjIsInCombat: return EvalObjSet(c, ctx, _host.IsInCombat);
                case Sct.ObjIsAnimal: return EvalObjSet(c, ctx, _host.IsAnimal);
                case Sct.ObjIsUndead: return EvalObjSet(c, ctx, _host.IsUndead);
                case Sct.HasGold: // op0=set, op1=amount
                {
                    int amount = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.GetGold(o) >= amount);
                }
                case Sct.ObjIsAtLocation: // op0=set, op1=x, op2=y
                {
                    int x = GetValue(c.OpType[1], c.OpValue[1], ctx), y = GetValue(c.OpType[2], c.OpValue[2], ctx);
                    return EvalObjSet(c, ctx, o => _host.IsAtTile(o, x, y));
                }
                case Sct.ObjWithinRange: // op0=set, op1=range, op2=x, op3=y
                {
                    int range = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    int x = GetValue(c.OpType[2], c.OpValue[2], ctx), y = GetValue(c.OpType[3], c.OpValue[3], ctx);
                    return EvalObjSet(c, ctx, o => _host.IsWithinRange(o, x, y, range));
                }
                case Sct.ObjIsNamed: // op0=set, op1=name index
                {
                    int name = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.IsNamed(o, name));
                }
                case Sct.KnowsSpell: // op0=set, op1=spell id
                {
                    int spl = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.KnowsSpell(o, spl));
                }
                case Sct.ObjMetPcBefore: return EvalObjSet(c, ctx, _host.HasMetPc); // reaction_met_before
                case Sct.ObjIsInDialog: return EvalObjSet(c, ctx, _host.IsInDialog);
                case Sct.Daytime: return _host.IsDaytime(); // game_time_is_day
                case Sct.ObjIsInvulnerable: return EvalObjSet(c, ctx, _host.IsInvulnerable); // OF_INVULNERABLE (script.c:1091)
                case Sct.SectorIsBlocked: // op0=x, op1=y — VALUES (script.c:1361)
                    return _host.SectorIsBlocked(GetValue(c.OpType[0], c.OpValue[0], ctx), GetValue(c.OpType[1], c.OpValue[1], ctx));
                case Sct.MonstergenDisabled: // op0=generator id (script.c:1375)
                    return _host.MonsterGeneratorDisabled(GetValue(c.OpType[0], c.OpValue[0], ctx));
                case Sct.MasteredSpellCollege: // op0=set, op1=college → spell_mastery_get == college (script.c:1427)
                {
                    int college = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.GetSpellMastery(o) == college);
                }
                case Sct.ObjHasItemNamed: // op0=set, op1=item name index
                {
                    int name = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.HasItemNamed(o, name));
                }
                case Sct.ObjIsMonsterOfType: // op0=set, op1=species
                {
                    int specie = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.IsMonsterOfType(o, specie));
                }
                case Sct.ObjIsWieldingItem: // op0=set, op1=item name index (worn slots)
                {
                    int name = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.IsWieldingItemNamed(o, name));
                }
                case Sct.RumorKnown: // op0=pc obj (single), op1=rumor
                {
                    int rumor = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    object o = GetObj(c.OpType[0], c.OpValue[0], ctx);
                    return o != null && _host.RumorKnown(o, rumor);
                }
                case Sct.RumorQuelled: // op0=rumor VALUE, global state (script.c:1302)
                    return _host.RumorQuelled(GetValue(c.OpType[0], c.OpValue[0], ctx));
                case Sct.ObjHasBless:
                {
                    int id = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.HasBlessing(o, id));
                }
                case Sct.ObjHasCurse:
                {
                    int id = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.HasCurse(o, id));
                }
                case Sct.ObjHasReputation:
                {
                    int id = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.HasReputation(o, id));
                }
                case Sct.WaitingForLeader: return EvalObjSet(c, ctx, _host.IsWaitingForLeader);
                case Sct.ObjJilted: return EvalObjSet(c, ctx, _host.IsJilted);
                case Sct.ObjHasSurrendered: return EvalObjSet(c, ctx, _host.HasSurrendered);
                case Sct.Prowling: return EvalObjSet(c, ctx, _host.IsProwling);
                case Sct.Identified: return EvalObjSet(c, ctx, _host.IsIdentified);
                case Sct.ObjIsPolymorphed: return EvalObjSet(c, ctx, o => (_host.GetSpellFlags(o) & 0x20000) != 0);
                case Sct.ObjIsShrunk: return EvalObjSet(c, ctx, o => (_host.GetSpellFlags(o) & 0x80000) != 0);
                case Sct.ObjHasBodySpell: return EvalObjSet(c, ctx, o => (_host.GetSpellFlags(o) & 0x3c) != 0);
                case Sct.ObjIsInvisible: return EvalObjSet(c, ctx, o => (_host.GetSpellFlags(o) & 0x1) != 0);
                case Sct.ObjHasMirrorImage: return EvalObjSet(c, ctx, o => (_host.GetSpellFlags(o) & 0x40000) != 0);
                case Sct.ObjIsInfluencedBySpell:
                {
                    int id = GetValue(c.OpType[1], c.OpValue[1], ctx);
                    return EvalObjSet(c, ctx, o => _host.IsInfluencedBySpell(o, id));
                }
                // Two-object AI checks (single objects, not sets — engine uses script_get_obj).
                case Sct.ObjCanSeeObj:
                    return CheckPair(c, ctx, _host.CanSeeObj);
                case Sct.ObjCanHearObj:
                    return CheckPair(c, ctx, _host.CanHearObj);
                case Sct.ObjCanOpenContainer:
                    return CheckPair(c, ctx, _host.CanOpenContainer);
                case Sct.CanOpenPortal: // op0=actor, op1=portal, op2=direction
                {
                    object actor = GetObj(c.OpType[0], c.OpValue[0], ctx);
                    object portal = GetObj(c.OpType[1], c.OpValue[1], ctx);
                    int dir = GetValue(c.OpType[2], c.OpValue[2], ctx);
                    return actor != null && portal != null && _host.CanOpenPortal(actor, portal, dir);
                }

                // Quest state. PC quest: op0 = object set, op1 = quest, op2 = state; global: op0 = quest, op1 = state.
                case Sct.PcQuestState:
                    return EvalPcQuestState(c, ctx);
                case Sct.GlobalQuestState:
                    return _globals.GetGlobalQuestState(GetValue(c.OpType[0], c.OpValue[0], ctx)) == GetValue(c.OpType[1], c.OpValue[1], ctx);

                case Sct.ObjIsBusted:
                    return EvalObjSet(c, ctx, _host.IsBusted);
                case Sct.ObjHasMaxFollowers:
                    return EvalObjSet(c, ctx, _host.HasMaximumFollowers);
                case Sct.ObjHasBadAssociates:
                    return EvalObjSet(c, ctx, _host.HasBadAssociates);
                case Sct.ItemsAreBeingRewielded:
                    return _host.ItemsAreBeingRewielded();

                // Any remaining unimplemented condition defaults to true so the common unconditional
                // door/teleport scripts still fire; a guarded script may take a wrong branch until ported.
                // (The full SCT_* table is covered — this is a safety net for data that names an unknown code.)
                default:
                    WarnOnce($"condition {(Sct)c.Type} (assumed TRUE)");
                    return true;
            }
        }

        // A two-object AI check (SEE/HEAR/OPEN — engine resolves each op to a single object via script_get_obj).
        private bool CheckPair(ScriptCondition c, ScriptContext ctx, System.Func<object, object, bool> pred)
        {
            object a = GetObj(c.OpType[0], c.OpValue[0], ctx);
            object b = GetObj(c.OpType[1], c.OpValue[1], ctx);
            return a != null && b != null && pred(a, b);
        }

        private int ExecuteAction(ScriptAction a, ScriptContext ctx)
        {
            switch ((Sat)a.Type)
            {
                case Sat.DoNothing: return Next;
                case Sat.ReturnAndSkipDefault: return ReturnAndSkipDefault;
                case Sat.ReturnAndRunDefault: return ReturnAndRunDefault;
                case Sat.Goto: return GetValue(a.OpType[0], a.OpValue[0], ctx); // op[0] = target line

                // ── assignment / arithmetic: set_value(op0, get(op1) OP get(op2)) ──
                case Sat.AssignNum:
                    SetValue(a.OpType[0], a.OpValue[0], ctx, GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.Add:
                    SetValue(a.OpType[0], a.OpValue[0], ctx,
                        GetValue(a.OpType[1], a.OpValue[1], ctx) + GetValue(a.OpType[2], a.OpValue[2], ctx));
                    return Next;
                case Sat.Subtract:
                    SetValue(a.OpType[0], a.OpValue[0], ctx,
                        GetValue(a.OpType[1], a.OpValue[1], ctx) - GetValue(a.OpType[2], a.OpValue[2], ctx));
                    return Next;
                case Sat.Multiply:
                    SetValue(a.OpType[0], a.OpValue[0], ctx,
                        GetValue(a.OpType[1], a.OpValue[1], ctx) * GetValue(a.OpType[2], a.OpValue[2], ctx));
                    return Next;
                case Sat.Divide:
                {
                    int divisor = GetValue(a.OpType[2], a.OpValue[2], ctx); // (engine guards /0; its decompile adds, the intent divides)
                    if (divisor != 0)
                        SetValue(a.OpType[0], a.OpValue[0], ctx, GetValue(a.OpType[1], a.OpValue[1], ctx) / divisor);
                    return Next;
                }

                // ── critter / world side-effects (host-backed) ──
                case Sat.AdjustGold: // op0=obj, op1=amount (engine item_gold_transfer)
                    _host.AdjustGold(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.AddReputation: // op0=pc, op1=reputation number (engine reputation_add)
                    _host.AddReputation(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.RemoveReputation: // op0=pc, op1=reputation number (engine reputation_remove)
                    _host.RemoveReputation(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                // Blessings/curses take the VALUE first, the target second (engine script.c
                // SAT_ADD_BLESSING: op0 = bless/curse number, op1 = the focus object).
                case Sat.AddBlessing: // engine bless_add
                    _host.AddBlessing(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.RemoveBlessing: // engine bless_remove
                    _host.RemoveBlessing(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.AddCurse: // engine curse_add
                    _host.AddCurse(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.RemoveCurse: // engine curse_remove
                    _host.RemoveCurse(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.GiveQuestXp: // op0=pc, op1=xp level (engine critter_give_xp(quest_get_xp(level)))
                    _host.GiveQuestXp(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.CritterFollow: // op0=follower, op1=immediate leader; native script follow is forced
                    _host.CritterFollow(GetObj(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.CritterDisband: // op0=critter → leaves the party
                    _host.CritterDisband(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.GetArea: // op0=obj, op1=dest (engine area_of_object — Virgil's arrival scripts
                                  // check which worldmap area they've walked into)
                    SetValue(a.OpType[1], a.OpValue[1], ctx, _host.GetArea(GetObj(a.OpType[0], a.OpValue[0], ctx)));
                    return Next;
                case Sat.GetLocation: // op0=obj, op1=dest x, op2=dest y (engine OBJ_F_LOCATION)
                {
                    (int lx, int ly) = _host.GetLocation(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    SetValue(a.OpType[1], a.OpValue[1], ctx, lx);
                    SetValue(a.OpType[2], a.OpValue[2], ctx, ly);
                    return Next;
                }
                case Sat.DistanceBetween: // op0=obj1, op1=obj2, op2=dest (engine object_dist)
                    SetValue(a.OpType[2], a.OpValue[2], ctx,
                        _host.DistanceBetween(GetObj(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx)));
                    return Next;
                case Sat.ActionWaitForLeader:
                    _host.ActionWaitForLeader(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.ActionUseItem:
                    _host.ActionUseItem(GetObj(a.OpType[0], a.OpValue[0], ctx),
                        GetObj(a.OpType[1], a.OpValue[1], ctx), GetObj(a.OpType[2], a.OpValue[2], ctx),
                        GetValue(a.OpType[3], a.OpValue[3], ctx), GetValue(a.OpType[4], a.OpValue[4], ctx));
                    return Next;
                case Sat.ActionTryToSteal100Coins:
                    _host.ActionStealCoins(GetObj(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.StartSchematicUi:
                    _host.StartSchematicUi(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.ActionWalkTo: // op0=obj, op1=x, op2=y (engine anim_goal_walk_near_tile)
                case Sat.ActionRunTo:  // op0=obj, op1=x, op2=y (engine anim_goal_run_near_tile)
                    _host.ActionMoveTo(GetObj(a.OpType[0], a.OpValue[0], ctx),
                        GetValue(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[2], a.OpValue[2], ctx),
                        (Sat)a.Type == Sat.ActionRunTo);
                    return Next;
                case Sat.GetObjectType: // op0=obj, op1=dest (engine OBJ_F_TYPE — the crash-site Virgil
                                        // heartbeat loops the vicinity for an object of type 15 = PC)
                    SetValue(a.OpType[1], a.OpValue[1], ctx, _host.GetObjectType(GetObj(a.OpType[0], a.OpValue[0], ctx)));
                    return Next;
                case Sat.GetMagictechAdjustment: // op0=value, op1=item, op2=source, op3=target, op4=dest —
                                                 // result = value·(100 − ratio)/100, the target's counter-
                                                 // aptitude shaving the item's effect (script.c 0x44CBB7)
                {
                    int value = GetValue(a.OpType[0], a.OpValue[0], ctx);
                    int ratio = _host.MagictechAdjustmentRatio(GetObj(a.OpType[1], a.OpValue[1], ctx),
                        GetObj(a.OpType[2], a.OpValue[2], ctx), GetObj(a.OpType[3], a.OpValue[3], ctx));
                    SetValue(a.OpType[4], a.OpValue[4], ctx, value * (100 - ratio) / 100);
                    return Next;
                }
                case Sat.GetMagictechAdjustmentEx: // op0=value, op1=item, op2=source, op3=dest — result =
                                                   // (value·effectiveness + 50)/100, rounded (script.c)
                {
                    int value = GetValue(a.OpType[0], a.OpValue[0], ctx);
                    int effectiveness = _host.ItemEffectivePowerRatio(GetObj(a.OpType[1], a.OpValue[1], ctx),
                        GetObj(a.OpType[2], a.OpValue[2], ctx));
                    SetValue(a.OpType[3], a.OpValue[3], ctx, (value * effectiveness + 50) / 100);
                    return Next;
                }
                case Sat.ChangeArtNum: // op0=obj, op1=num (engine tig_art_num_set + frame 0, kept only
                                       // when the new art exists)
                    _host.ChangeArtNum(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                // Written-UI starts (script.c:2098/2104/2574): op0 = num (text start line, or the
                // interface art for IMAGE), op1 = the PC to show it to. START_WRITTEN_UI, despite the
                // generic name, is hardwired to PLAQUE.
                case Sat.WrittenUiStartBook:
                case Sat.WrittenUiStartImage:
                case Sat.StartWrittenUi:
                {
                    int num = GetValue(a.OpType[0], a.OpValue[0], ctx);
                    object pc = GetObj(a.OpType[1], a.OpValue[1], ctx);
                    var type = (Sat)a.Type == Sat.WrittenUiStartBook ? Formats.Text.WrittenType.Book
                        : (Sat)a.Type == Sat.WrittenUiStartImage ? Formats.Text.WrittenType.Image
                        : Formats.Text.WrittenType.Plaque;
                    _host.ShowWritten(pc, (int)type, num);
                    return Next;
                }
                case Sat.SetWrittenStart: // op0=obj (must be WRITTEN), op1=start — NOTE the reversed
                                          // operand order vs the starts above (script.c:2344)
                    _host.SetWrittenStart(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.SetDayStandpoint:   // op0=npc, op1=x, op2=y (OBJ_F_NPC_STANDPOINT_DAY = location_make)
                case Sat.SetNightStandpoint: // op0=npc, op1=x, op2=y
                    _host.SetStandpoint(GetObj(a.OpType[0], a.OpValue[0], ctx),
                        (Sat)a.Type == Sat.SetNightStandpoint,
                        GetValue(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[2], a.OpValue[2], ctx));
                    return Next;
                case Sat.SetDayStandpointEx:   // op0=npc, op1=x, op2=y, op3=map operand (map = op3 − 4999,
                case Sat.SetNightStandpointEx: // the MapList key encoding — script.c:2802)
                    _host.SetStandpoint(GetObj(a.OpType[0], a.OpValue[0], ctx),
                        (Sat)a.Type == Sat.SetNightStandpointEx,
                        GetValue(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[2], a.OpValue[2], ctx),
                        GetValue(a.OpType[3], a.OpValue[3], ctx) - 4999);
                    return Next;
                case Sat.GetStat: // op0=stat, op1=obj, op2=dest var
                    SetValue(a.OpType[2], a.OpValue[2], ctx,
                        _host.GetStat(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx)));
                    return Next;
                case Sat.GetSkill: // op0=skill, op1=obj, op2=dest var
                    SetValue(a.OpType[2], a.OpValue[2], ctx,
                        _host.GetSkill(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx)));
                    return Next;
                case Sat.Random: // op0=lower, op1=upper (inclusive), op2=dest var
                {
                    int lo = GetValue(a.OpType[0], a.OpValue[0], ctx), hi = GetValue(a.OpType[1], a.OpValue[1], ctx);
                    SetValue(a.OpType[2], a.OpValue[2], ctx, hi >= lo ? Rng.Next(lo, hi + 1) : lo);
                    return Next;
                }

                // The attachee NPC opens its dialog with the triggerer (the PC); op0 = the .dlg starting line.
                // The current script line rides along so the dialog can hand control BACK to this script when
                // it ends (engine dialog_ui_execute_script: response 0 → script_line+1, negative → that line).
                // Engine returns RETURN_AND_SKIP_DEFAULT — the conversation takes over.
                case Sat.Dialog:
                    if (ctx.Triggerer == null || _host.GetObjectType(ctx.Triggerer) != ObjTypePc) return ReturnAndSkipDefault;
                    ctx.FlushLocals?.Invoke();
                    _host.StartDialog(GetObj((byte)Sfo.Attachee, 0, ctx), GetValue(a.OpType[0], a.OpValue[0], ctx),
                        ctx.ScriptNum, _exLine);
                    return ReturnAndSkipDefault;

                // ── combat / magick (host-backed) ──
                case Sat.Attack: // op0=attackers, op1=target
                {
                    object target = GetObj(a.OpType[1], a.OpValue[1], ctx);
                    foreach (object attacker in ResolveSet(a.OpType[0], a.OpValue[0], ctx)) _host.Attack(attacker, target);
                    return Next;
                }
                case Sat.Damage: // op0=obj, op1=amount, op2=damage type; the triggerer is whose behalf
                                 // the script acts on (kill credit — see IScriptHost.Damage)
                    _host.Damage(GetObj(a.OpType[0], a.OpValue[0], ctx),
                        GetValue(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[2], a.OpValue[2], ctx),
                        ctx.Triggerer);
                    return Next;
                case Sat.HealHp: // op0=obj, op1=amount
                    _host.HealHp(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.HealFatigue: // op0=obj, op1=amount
                    _host.HealFatigue(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.HealPoison: // script.c:2693: op0=focus SET, op1=value
                {
                    int amount = GetValue(a.OpType[1], a.OpValue[1], ctx);
                    foreach (object obj in ResolveSet(a.OpType[0], a.OpValue[0], ctx))
                        _host.HealPoison(obj, amount);
                    return Next;
                }
                case Sat.CastSpell: // op0=source, op1=spell id, op2=target
                    _host.CastSpell(GetObj(a.OpType[0], a.OpValue[0], ctx),
                        GetValue(a.OpType[1], a.OpValue[1], ctx), GetObj(a.OpType[2], a.OpValue[2], ctx));
                    return Next;
                case Sat.CastSpellOn: // op0=spell id, op1=target; native anonymous invocation
                    _host.CastSpellOn(null, GetValue(a.OpType[0], a.OpValue[0], ctx),
                        GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;

                // ── world / story (host-backed) ──
                case Sat.MarkMapLocation: // op0=area, op1=pc obj → area_set_known
                    _host.MarkMapLocation(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.SetRumor: // op0=rumor, op1=obj → rumor_known_set
                    _host.SetRumor(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.UnfogTownmap: // op0=town map → townmap_set_known
                    _host.UnfogTownmap(GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.QuellRumor: // op0=rumor, op1=obj → rumor_qstate_set (PC only)
                    _host.QuellRumor(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                // Run another object's attachment-point script (engine sub_44B170): op0=attachee, op1=SAP,
                // op2=line, op3=triggerer. Used by tile/cutscene scripts to open a dialog (SAP_DIALOG @ line).
                case Sat.CallScriptEx:
                {
                    object callee = GetObj(a.OpType[0], a.OpValue[0], ctx);
                    int point = GetValue(a.OpType[1], a.OpValue[1], ctx);
                    // A script that gave its slot away and calls that slot means the new script (1872, lines 0-1).
                    // Retail writes the slot only after the run, so there it calls itself for ever.
                    if (ctx.NextScriptNum is int next && point == ctx.AttachmentPoint && ReferenceEquals(callee, ctx.Attachee))
                        _host.SetSapScript(callee, point, next);
                    _host.RunObjectScript(GetObj(a.OpType[3], a.OpValue[3], ctx), callee, point, GetValue(a.OpType[2], a.OpValue[2], ctx));
                    return Next;
                }

                // Delayed script calls (engine script.c:1981 → TIMEEVENT_TYPE_SCRIPT on the game clock):
                // op0=script#, op1=line, op2=triggerer, op3=attachee, op4=seconds. IN's operand is scaled
                // ×8 into game time by the engine (= real seconds of unpaused play); AT's is a target game
                // second-of-day. The host owns the clock math + queue.
                case Sat.CallScriptIn:
                case Sat.CallScriptAt:
                    _host.ScheduleScriptCall(GetValue(a.OpType[0], a.OpValue[0], ctx),
                        GetValue(a.OpType[1], a.OpValue[1], ctx),
                        GetObj(a.OpType[2], a.OpValue[2], ctx), GetObj(a.OpType[3], a.OpValue[3], ctx),
                        GetValue(a.OpType[4], a.OpValue[4], ctx), (Sat)a.Type == Sat.CallScriptAt);
                    return Next;
                case Sat.RemoveScriptCall: // op0=script#, op1=attachee — cancels the FIRST matching pending call
                    _host.RemoveScriptCall(GetValue(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;

                // Creation / transfer (engine script.c:1855/1951/2110/2671).
                case Sat.CreateObject: // op0=proto# (value), op1=anchor object
                    _host.CreateObject(GetValue(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.CreateItem: // op0=proto#, op1=parent (item lands in its inventory)
                    _host.CreateItem(GetValue(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.TransferItem: // op0=item OBJ_F_NAME, op1=from, op2=to
                    _host.TransferItemNamed(GetValue(a.OpType[0], a.OpValue[0], ctx),
                        GetObj(a.OpType[1], a.OpValue[1], ctx), GetObj(a.OpType[2], a.OpValue[2], ctx));
                    return Next;
                case Sat.DestroyItemNamed: // op0=item OBJ_F_NAME, op1=holder
                    _host.DestroyItemNamed(GetValue(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;

                // Sound / eye-candy (engine script.c:2249-2296, 2508-2664).
                case Sat.PlaySound: // op0=sound id (snd table), non-positional
                    _host.PlaySound(GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.PlaySoundOn: // op0=sound id, op1=object (positional)
                    _host.PlaySoundOn(GetValue(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.PlaySoundScheme: // op0=music scheme idx, op1=ambient scheme idx
                    _host.PlaySoundScheme(GetValue(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.PlaySpellEyeCandy: // op0=fx (spell·10+component), op1=object
                    _host.PlaySpellEyeCandy(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.StopSpellEyeCandy:
                    _host.StopSpellEyeCandy(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.PlayScriptEyeCandy: // op0=ScriptEyeCandy.mes entry, op1=object
                    _host.PlayScriptEyeCandy(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.StopScriptEyeCandy:
                    _host.StopScriptEyeCandy(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;

                // Reaction (engine script.c:1719-1740): op0=npc, op1=pc.
                case Sat.GetReaction: // op2 = destination
                    SetValue(a.OpType[2], a.OpValue[2], ctx,
                        _host.GetReaction(GetObj(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx)));
                    return Next;
                case Sat.SetReaction: // implemented as adj(target − current); NOTE the operand read below
                {
                    object npc = GetObj(a.OpType[0], a.OpValue[0], ctx);
                    object pc = GetObj(a.OpType[1], a.OpValue[1], ctx);
                    // Faithful retail bug (script.c:1729, carried by arcanum-ce): the target value is read
                    // as op_type[2] with op_VALUE[1] — shipped scripts were authored against this.
                    int target = GetValue(a.OpType[2], a.OpValue[1], ctx);
                    _host.AdjustReaction(npc, pc, target - _host.GetReaction(npc, pc));
                    return Next;
                }
                case Sat.AdjustReaction: // op2 = signed delta
                    _host.AdjustReaction(GetObj(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx),
                        GetValue(a.OpType[2], a.OpValue[2], ctx));
                    return Next;

                // effect.mes effects (engine script.c:2209-2228): op0 = target focus SET (may expand to the
                // whole party), op1 = effect number, op2 = EFFECT_CAUSE_* literal.
                case Sat.AddEffect:
                {
                    int effect = GetValue(a.OpType[1], a.OpValue[1], ctx);
                    int cause = GetValue(a.OpType[2], a.OpValue[2], ctx);
                    foreach (object o in ResolveSet(a.OpType[0], a.OpValue[0], ctx))
                        _host.AddEffect(o, effect, cause);
                    return Next;
                }
                case Sat.RemoveEffect: // removes ONE stacked instance per target
                {
                    int effect = GetValue(a.OpType[1], a.OpValue[1], ctx);
                    foreach (object o in ResolveSet(a.OpType[0], a.OpValue[0], ctx))
                        _host.RemoveEffect(o, effect);
                    return Next;
                }

                // ── flags ──
                case Sat.SetLocalFlag:
                    ctx.LocalFlags |= 1u << GetValue(a.OpType[0], a.OpValue[0], ctx);
                    return Next;
                case Sat.ClearLocalFlag:
                    ctx.LocalFlags &= ~(1u << GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.SetGlobalFlag:
                    _globals.SetFlag(GetValue(a.OpType[0], a.OpValue[0], ctx), 1);
                    return Next;
                case Sat.ClearGlobalFlag:
                    _globals.SetFlag(GetValue(a.OpType[0], a.OpValue[0], ctx), 0);
                    return Next;

                // ── story state ──
                case Sat.GetStoryState:
                    SetValue(a.OpType[0], a.OpValue[0], ctx, _globals.StoryState);
                    return Next;
                case Sat.SetStoryState:
                    _globals.SetStoryState(GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;

                // ── object assignment + quest state ──
                case Sat.AssignObj: // op[0]=target focus slot, op[1]=source focus
                    SetObj(a.OpType[0], a.OpValue[0], ctx, GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.SetPcQuestState: // op[0]=pc set, op[1]=quest, op[2]=state; the attachee is the NPC (script.c:1601)
                {
                    int quest = GetValue(a.OpType[1], a.OpValue[1], ctx);
                    int state = GetValue(a.OpType[2], a.OpValue[2], ctx);
                    foreach (object obj in QuestTargets(a.OpType[0], a.OpValue[0], ctx))
                        if (IsQuestPc(obj))
                            _globals.SetPcQuestState(quest, state, ctx.Attachee);
                    return Next;
                }
                case Sat.SetQuestGlobalState: // op[0]=quest, op[1]=state
                    _globals.SetGlobalQuestState(GetValue(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;

                // ── object state (host) — op[0] = focus object ──
                case Sat.ToggleState: // toggle OF_OFF (self-gating NPCs hide themselves)
                    _host.ToggleOff(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.Kill:
                    _host.Kill(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.RemoveThisScript: // engine state->script_num = 0 — detach this script from the object
                    ctx.NextScriptNum = 0;
                    return Next;
                case Sat.ChangeThisScriptToScript: // engine state->script_num = op0 — the slot's next script;
                                                   // this run goes on with its own .dlg. The crash-site duel swaps
                                                   // Virgil's dialog slot 1324↔1715 this way.
                    ctx.NextScriptNum = GetValue(a.OpType[0], a.OpValue[0], ctx);
                    return Next;
                case Sat.ChangeScript: // op0=obj, op1=SAP slot, op2=new script num (script.c:2380). Targeting
                                       // THIS invocation's own (attachee, slot) swaps the running script —
                                       // exactly CHANGE_THIS_SCRIPT_TO_SCRIPT; anything else writes the
                                       // target object's slot through the host.
                {
                    object target = GetObj(a.OpType[0], a.OpValue[0], ctx);
                    int sap = GetValue(a.OpType[1], a.OpValue[1], ctx);
                    int num = GetValue(a.OpType[2], a.OpValue[2], ctx);
                    if (ReferenceEquals(target, ctx.Attachee) && sap == ctx.AttachmentPoint)
                        ctx.NextScriptNum = num;
                    else
                        _host.SetSapScript(target, sap, num);
                    return Next;
                }

                // ── portals / locks (host) — op[0] = focus object ──
                case Sat.ToggleOpenClosed:
                    _host.TogglePortal(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.SetLockState:
                    _host.SetLocked(GetObj(a.OpType[0], a.OpValue[0], ctx),
                        GetValue(a.OpType[1], a.OpValue[1], ctx) != 0);
                    return Next;

                // ── messages (host): a line of the script's own .dlg ──
                case Sat.FloatLine: // op[0]=line, op[1]=npc focus
                    if (ctx.ScriptNum != 0 && _host.HasNearbyPlayer(ctx.Triggerer))
                    {
                        int lineNumber = GetValue(a.OpType[0], a.OpValue[0], ctx);
                        foreach (object speaker in ResolveSet(a.OpType[1], a.OpValue[1], ctx))
                            _host.FloatLine(speaker, ctx.ScriptNum, lineNumber);
                    }
                    return Next;
                case Sat.PrintLine: // op[0]=line, op[1]=the message's kind; attributed to the attachee
                    if (ctx.ScriptNum != 0)
                        _host.PrintLine(ctx.Attachee, ctx.ScriptNum, GetValue(a.OpType[0], a.OpValue[0], ctx),
                            GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;

                // ── teleport (host) ──
                case Sat.Teleport:
                    // op[0]=obj, op[1]=map (5000+ key), op[2]=x, op[3]=y.
                    _host.Teleport(GetObj(a.OpType[0], a.OpValue[0], ctx),
                        GetValue(a.OpType[1], a.OpValue[1], ctx) - 4999,
                        GetValue(a.OpType[2], a.OpValue[2], ctx), GetValue(a.OpType[3], a.OpValue[3], ctx));
                    return Next;
                case Sat.FadeAndTeleport:
                    // op0=game seconds, op1=sound, op2=movie, op3=teleported obj, op4=map (5000+ key),
                    // op5=x, op6=y (script.c:2405; map = op4 − 4999).
                    _host.FadeAndTeleport(GetValue(a.OpType[0], a.OpValue[0], ctx),
                        GetValue(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[2], a.OpValue[2], ctx),
                        GetObj(a.OpType[3], a.OpValue[3], ctx),
                        GetValue(a.OpType[4], a.OpValue[4], ctx) - 4999,
                        GetValue(a.OpType[5], a.OpValue[5], ctx), GetValue(a.OpType[6], a.OpValue[6], ctx));
                    return Next;
                case Sat.Fade: // op0=game seconds, op1=sound, op2=movie, op3=fade-in delay (script.c:2444)
                    _host.Fade(GetValue(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx),
                        GetValue(a.OpType[2], a.OpValue[2], ctx), GetValue(a.OpType[3], a.OpValue[3], ctx));
                    return Next;

                // FOR-loops iterate a focus-object SET (engine script_resolve_focus_obj — nearby critters,
                // party members, …). We don't resolve that set yet (it needs world spatial queries), so we treat
                // LOOP_FOR iterates a focus-object set (engine sub_44BC60): each pass sets SFO_CURRENT_LOOPED_OBJECT
                // to the next element; LOOP_END back-jumps until the set is exhausted; LOOP_BREAK exits early. Loops
                // don't nest (the engine errors on that), so one loop state suffices. An empty set skips the body.
                case Sat.LoopFor:
                    _loopSet = _host.ResolveFocus(a.OpType[0], a.OpValue[0], ctx);
                    _loopForLine = _exLine;
                    _loopIndex = 0;
                    if (_loopSet == null || _loopSet.Length == 0) { _loopSet = null; ctx.CurrentLoopedObject = null; return SkipPastLoopEnd(); }
                    ctx.CurrentLoopedObject = _loopSet[0];
                    return Next;
                case Sat.LoopEnd:
                    if (_loopSet == null) return Next; // no active loop
                    _loopIndex++;
                    if (_loopIndex < _loopSet.Length) { ctx.CurrentLoopedObject = _loopSet[_loopIndex]; return _loopForLine + 1; }
                    _loopSet = null; ctx.CurrentLoopedObject = null;
                    return Next; // set exhausted → continue past LOOP_END
                case Sat.LoopBreak:
                    _loopSet = null; ctx.CurrentLoopedObject = null;
                    return SkipPastLoopEnd();

                // Run a sub-script now (engine sub_44B030): op0=script#, op1=start line, op2/op3=triggerer/attachee
                // sets — once per (triggerer × attachee) pair, with a fresh context. Re-entrant: save/restore the
                // execution + loop state, and guard nesting depth so a recursive script can't blow the stack.
                case Sat.CallScript:
                {
                    if (_callDepth >= MaxCallDepth) { WarnOnce("CALL_SCRIPT depth"); return Next; }
                    int subNum = GetValue(a.OpType[0], a.OpValue[0], ctx);
                    ScriptFile sub = _host.GetScript(subNum);
                    if (sub == null) return Next;
                    int startLine = GetValue(a.OpType[1], a.OpValue[1], ctx);
                    object[] trigs = ResolveCallTargets(a.OpType[2], a.OpValue[2], ctx);
                    object[] atts = ResolveCallTargets(a.OpType[3], a.OpValue[3], ctx);
                    ScriptFile sf = _exFile; int sl = _exLine; object[] lp = _loopSet; int li = _loopIndex, lf = _loopForLine;
                    _callDepth++;
                    try
                    {
                        // One temporary header per CALL_SCRIPT, shared by its triggerer/attachee pairs.
                        uint flags = sub.HeaderFlags;
                        uint counters = sub.HeaderCounters;
                        if (trigs != null && atts != null)
                            foreach (object trig in trigs)
                                foreach (object att in atts)
                                {
                                    _loopSet = null;
                                    var nested = new ScriptContext
                                    {
                                        Triggerer = trig,
                                        Attachee = att,
                                        AttachmentPoint = ctx.AttachmentPoint,
                                        ScriptNum = subNum,
                                        LocalFlags = flags,
                                        LocalCounters = counters,
                                    };
                                    Execute(sub, nested, startLine);
                                    flags = nested.LocalFlags;
                                    counters = nested.LocalCounters;
                                }
                    }
                    finally
                    {
                        _callDepth--;
                        _exFile = sf; _exLine = sl; _loopSet = lp; _loopIndex = li; _loopForLine = lf;
                    }
                    return Next;
                }

                // ── the object/world tail batch (July 2026 — operand shapes from script.c, see documentation_unity/scripting.md) ──
                case Sat.Destroy: // op0=obj → object_destroy (script.c:2126)
                    _host.DestroyObject(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.ToggleItemInventoryDisplay: // op0=item → toggle OIF_NO_DISPLAY (script.c:2680)
                    _host.ToggleItemNoDisplay(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.ToggleSectorBlocked: // op0=x, op1=y — VALUES, the sector containing that tile (script.c:2519)
                    _host.ToggleSectorBlocked(GetValue(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.GiveSpellMasteryInCollege: // op0=critter, op1=college → spell_mastery_set (script.c:2563)
                    _host.GiveSpellMastery(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.TransformAttacheeIntoBasicPrototype: // op0=proto; always the attachee, which the
                                                              // engine re-points at the new object (script.c:1804)
                    ctx.Attachee = _host.TransformToProto(ctx.Attachee, GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.GetHitPoints: // op0=obj → op1=current, op2=max (script.c:2531)
                {
                    (int cur, int max) = _host.GetHitPoints(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    SetValue(a.OpType[1], a.OpValue[1], ctx, cur);
                    SetValue(a.OpType[2], a.OpValue[2], ctx, max);
                    return Next;
                }
                case Sat.GetFatiguePoints: // op0=obj → op1=current, op2=max (script.c:2537)
                {
                    (int cur, int max) = _host.GetFatiguePoints(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    SetValue(a.OpType[1], a.OpValue[1], ctx, cur);
                    SetValue(a.OpType[2], a.OpValue[2], ctx, max);
                    return Next;
                }
                // Clock getters — result written into op0 (script.c:2368/2374/2514/2363).
                case Sat.GetCurrentHour:
                    SetValue(a.OpType[0], a.OpValue[0], ctx, _host.GetCurrentHour());
                    return Next;
                case Sat.GetCurrentMinute:
                    SetValue(a.OpType[0], a.OpValue[0], ctx, _host.GetCurrentMinute());
                    return Next;
                case Sat.GetHoursSinceStartup:
                    SetValue(a.OpType[0], a.OpValue[0], ctx, _host.GetHoursSinceStartup());
                    return Next;
                case Sat.GetDaySinceStartup: // 1-based
                    SetValue(a.OpType[0], a.OpValue[0], ctx, _host.GetDaySinceStartup());
                    return Next;
                case Sat.ApplyUnresistableDamage: // op0=target SET, op1=damage, op2=type — CDF_IGNORE_RESISTANCE (script.c:2776)
                {
                    int dmg = GetValue(a.OpType[1], a.OpValue[1], ctx), type = GetValue(a.OpType[2], a.OpValue[2], ctx);
                    foreach (object o in ResolveSet(a.OpType[0], a.OpValue[0], ctx))
                        _host.DamageUnresistable(o, dmg, type, ctx.Triggerer);
                    return Next;
                }
                case Sat.GrantOneFatePoint: // op0=pc → STAT_FATE_POINTS + 1 (script.c:2597)
                    _host.GrantFatePoint(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.CastUnresistableSpell: // op0=spell, op1=target
                    _host.CastSpellWithOptions(null, GetValue(a.OpType[0], a.OpValue[0], ctx),
                        GetObj(a.OpType[1], a.OpValue[1], ctx), false, true);
                    return Next;
                case Sat.CastFreeSpell:                    // op0=source, op1=spell, op2=target (script.c:2605)
                case Sat.ActionCastUnresistableSpell:      // same shape, +UNRESISTABLE (script.c:2631)
                case Sat.ActionCastFreeUnresistableSpell:  // same shape, +FREE+UNRESISTABLE (script.c:2642)
                    _host.CastSpellWithOptions(GetObj(a.OpType[0], a.OpValue[0], ctx),
                        GetValue(a.OpType[1], a.OpValue[1], ctx), GetObj(a.OpType[2], a.OpValue[2], ctx),
                        (Sat)a.Type != Sat.ActionCastUnresistableSpell, (Sat)a.Type != Sat.CastFreeSpell);
                    return Next;
                case Sat.StopSpell: // op0=spell, op1=obj → magictech_stop_spell (script.c:2720)
                    _host.StopSpell(GetValue(a.OpType[0], a.OpValue[0], ctx), GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.AdjustStat: // op0=stat, op1=obj, op2=delta → stat_base_set clamped (script.c:2767)
                    _host.AdjustStat(GetObj(a.OpType[1], a.OpValue[1], ctx),
                        GetValue(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[2], a.OpValue[2], ctx));
                    return Next;
                case Sat.SetPcQuestUnbotched: // op0=pc set, op1=quest → quest_unbotch for each PC (script.c:2616)
                {
                    int quest = GetValue(a.OpType[1], a.OpValue[1], ctx);
                    foreach (object obj in QuestTargets(a.OpType[0], a.OpValue[0], ctx))
                        if (IsQuestPc(obj))
                            _globals.UnbotchPcQuest(quest);
                    return Next;
                }
                case Sat.SetRotation: // op0=obj, op1=rotation (script.c:2737)
                    _host.SetRotation(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.SetFaction: // op0=obj, op1=faction (script.c:2745)
                    _host.SetFaction(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                // Critter/item getters — op0=obj, result into op1.
                case Sat.GetFaction:
                    SetValue(a.OpType[1], a.OpValue[1], ctx, _host.GetFaction(GetObj(a.OpType[0], a.OpValue[0], ctx)));
                    return Next;
                case Sat.GetOrigin:
                    SetValue(a.OpType[1], a.OpValue[1], ctx, _host.GetOrigin(GetObj(a.OpType[0], a.OpValue[0], ctx)));
                    return Next;
                case Sat.GetSocialClass:
                    SetValue(a.OpType[1], a.OpValue[1], ctx, _host.GetSocialClass(GetObj(a.OpType[0], a.OpValue[0], ctx)));
                    return Next;
                case Sat.GetArmor: // the paper-doll armor nibble of the CURRENT art id, not an item field
                    SetValue(a.OpType[1], a.OpValue[1], ctx, _host.GetArmorAppearance(GetObj(a.OpType[0], a.OpValue[0], ctx)));
                    return Next;
                case Sat.GetArmorCoverage: // −1 unless an ARMOR item
                    SetValue(a.OpType[1], a.OpValue[1], ctx, _host.GetArmorCoverage(GetObj(a.OpType[0], a.OpValue[0], ctx)));
                    return Next;
                case Sat.GetWeaponType: // wielded weapon art subtype; 1 = unarmed
                    SetValue(a.OpType[1], a.OpValue[1], ctx, _host.GetWeaponType(GetObj(a.OpType[0], a.OpValue[0], ctx)));
                    return Next;
                case Sat.Rename: // op0=obj, op1=name index (script.c:2330)
                    _host.Rename(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.DrainCharges: // op0=QTY, op1=obj — value first, reversed vs most (script.c:2751)
                    _host.DrainCharges(GetObj(a.OpType[1], a.OpValue[1], ctx), GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.TouchArt: // op0=art id → tig_art_touch, a cache preload (script.c:2654). Our art
                                   // loads on demand, so the faithful port is a real no-op.
                    return Next;
                case Sat.GetScrollDistance: // result into op0 — PERCEPTION/2 + 3 (scroll.c:555)
                    SetValue(a.OpType[0], a.OpValue[0], ctx, _host.GetScrollDistance());
                    return Next;
                case Sat.ToggleInvulnerability: // op0=target SET → toggle OF_INVULNERABLE (script.c:2028)
                    foreach (object o in ResolveSet(a.OpType[0], a.OpValue[0], ctx))
                        _host.ToggleInvulnerable(o);
                    return Next;
                case Sat.ToggleMonsterGenerator: // op0=generator id (script.c:2548)
                    _host.ToggleMonsterGenerator(GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.QueueNewspaper: // op0=paper, op1=priority (script.c:2266)
                    _host.QueueNewspaper(GetValue(a.OpType[0], a.OpValue[0], ctx),
                        GetValue(a.OpType[1], a.OpValue[1], ctx) != 0);
                    return Next;
                case Sat.FloatNewspaperHeadline: // op1=npc — op0 is unused (retail 0x4494e2)
                    _host.FloatNewspaperHeadline(GetObj(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.SetAutolevelScheme: // op0=target SET, op1=scheme (script.c:2789)
                {
                    int scheme = GetValue(a.OpType[1], a.OpValue[1], ctx);
                    foreach (object o in ResolveSet(a.OpType[0], a.OpValue[0], ctx))
                        _host.SetAutolevelScheme(o, scheme);
                    return Next;
                }
                case Sat.ActionStopAttacking: // op0=obj → ai_stop_attacking (script.c:2543)
                    _host.StopAttacking(GetObj(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.ActionPerformAnimation: // op0=obj, op1=anim index → anim_goal_animate (script.c:2086)
                    _host.PerformAnimation(GetObj(a.OpType[0], a.OpValue[0], ctx), GetValue(a.OpType[1], a.OpValue[1], ctx));
                    return Next;
                case Sat.ActionBecomeProne: // op0=target SET → anim_goal_make_knockdown (script.c:2336)
                    foreach (object o in ResolveSet(a.OpType[0], a.OpValue[0], ctx))
                        _host.BecomeProne(o);
                    return Next;

                // Endgame slideshow (engine gameslide.c).
                case Sat.QueueSlide: // op0 = rules/slide.mes entry (gameslide_add)
                    _host.QueueSlide(GetValue(a.OpType[0], a.OpValue[0], ctx));
                    return Next;
                case Sat.EndGameAndPlaySlides: // no operands — play the queue, end the game
                    _host.EndGameAndPlaySlides();
                    return Next;

                // Object-typed / game-system actions (doors, messages, quests, …) aren't ported yet.
                default:
                    WarnOnce($"action {(Sat)a.Type}");
                    return Next;
            }
        }

        // Returns the line just after the matching LOOP_END (engine sub_44BC60), so a loop we can't iterate is
        // skipped cleanly. Loops don't nest (the engine errors on that), so the first LOOP_END is the match.
        // If none is found (malformed), stop the script safely rather than risk a runaway.
        private int SkipPastLoopEnd()
        {
            if (_exFile == null) return Next;
            for (int i = _exLine + 1; i < _exFile.Entries.Count; i++)
            {
                ScriptCondition e = _exFile.Entries[i];
                if ((e.Action != null && e.Action.Type == (int)Sat.LoopEnd) ||
                    (e.Els != null && e.Els.Type == (int)Sat.LoopEnd))
                    return i + 1;
            }
            return ReturnAndSkipDefault;
        }

        // ── operand resolution (engine script_get_value / script_set_value) ──

        private int GetValue(byte opType, int opValue, ScriptContext ctx)
        {
            switch ((Svt)opType)
            {
                case Svt.Number: return opValue;
                case Svt.GlVar: return _globals.GetVar(opValue);
                case Svt.GlFlag: return _globals.GetFlag(opValue);
                case Svt.LcVar: return (uint)opValue < (uint)ctx.LocalVars.Length ? ctx.LocalVars[opValue] : 0;
                case Svt.Counter: return (int)((ctx.LocalCounters >> (8 * (opValue & 3))) & 0xFF);
                // The operand packs (SFO<<16)|index; single PC, so the focus is ignored and we use the low index.
                case Svt.PcVar: return _globals.GetPcVar(opValue & 0xFFFF);
                case Svt.PcFlag: return _globals.GetPcFlag(opValue & 0xFFFF);
                default:
                    return opValue;
            }
        }

        private void SetValue(byte opType, int opValue, ScriptContext ctx, int value)
        {
            switch ((Svt)opType)
            {
                case Svt.GlVar: _globals.SetVar(opValue, value); break;
                case Svt.GlFlag: _globals.SetFlag(opValue, value); break;
                case Svt.LcVar:
                    if ((uint)opValue < (uint)ctx.LocalVars.Length) ctx.LocalVars[opValue] = value;
                    break;
                case Svt.Counter:
                {
                    int shift = 8 * (opValue & 3);
                    ctx.LocalCounters = (ctx.LocalCounters & ~(0xFFu << shift)) | (((uint)value & 0xFF) << shift);
                    break;
                }
                case Svt.Number: break; // a literal target is unreachable (engine notes the same)
                case Svt.PcVar: _globals.SetPcVar(opValue & 0xFFFF, value); break;
                case Svt.PcFlag: _globals.SetPcFlag(opValue & 0xFFFF, value); break;
            }
        }

        // Resolve an object operand (op_type is an Sfo focus type, not a Svt) to a single object — engine
        // script_get_obj returns the first of the set. Local-object slots live in the context; everything else
        // (triggerer/attachee/extra/player/vicinity) the host resolves.
        private object GetObj(byte sfoType, int sfoValue, ScriptContext ctx)
        {
            if ((Sfo)sfoType == Sfo.LocalObject)
                return (uint)sfoValue < (uint)ctx.LocalObjects.Length ? ctx.LocalObjects[sfoValue] : null;
            if ((Sfo)sfoType == Sfo.CurrentLoopedObject) return ctx.CurrentLoopedObject;
            object[] objs = _host.ResolveFocus(sfoType, sfoValue, ctx);
            return objs != null && objs.Length > 0 ? objs[0] : null;
        }

        // The ends of a CALL_SCRIPT, also the test for the dead. A single object that is not there still counts as one, the
        // null handle, and the script runs with it (script_resolve_focus_obj 0x44B4E0, sub_44B030): the ending slides of 997 hang on
        // calls made without either object. An empty list runs nothing.
        private object[] ResolveCallTargets(byte sfoType, int sfoValue, ScriptContext ctx)
        {
            object[] found = ResolveSet(sfoType, sfoValue, ctx);
            if (found.Length > 0) return found;
            switch ((Sfo)sfoType)
            {
                case Sfo.Triggerer:
                case Sfo.Attachee:
                case Sfo.ExtraObject:
                case Sfo.LocalObject:
                case Sfo.CurrentLoopedObject:
                case Sfo.Player:
                    return new object[] { null };
                default:
                    return found;
            }
        }

        // Resolves an object operand to its full focus SET (engine script_resolve_focus_obj).
        private object[] ResolveSet(byte sfoType, int sfoValue, ScriptContext ctx)
        {
            if ((Sfo)sfoType == Sfo.LocalObject)
            {
                object lo = (uint)sfoValue < (uint)ctx.LocalObjects.Length ? ctx.LocalObjects[sfoValue] : null;
                return lo != null ? new[] { lo } : System.Array.Empty<object>();
            }
            if ((Sfo)sfoType == Sfo.CurrentLoopedObject)
                return ctx.CurrentLoopedObject != null ? new[] { ctx.CurrentLoopedObject } : System.Array.Empty<object>();
            return _host.ResolveFocus(sfoType, sfoValue, ctx) ?? System.Array.Empty<object>();
        }

        private const int ObjTypePc = 15; // OBJ_TYPE_PC

        // The quest opcodes act on PCs only (quest.c checks OBJ_F_TYPE): quest_state_set and quest_unbotch do
        // nothing for any other object, and quest_state_get answers with the GLOBAL state instead. An object
        // the host cannot type (−1) stands for the PC, as does a missing operand — the engine would read a
        // null handle there, so no script relies on it.
        private bool IsQuestPc(object obj)
        {
            if (obj == null) return true;
            int type = _host.GetObjectType(obj);
            return type == ObjTypePc || type < 0;
        }

        private static readonly object[] NoQuestTarget = { null };

        // The objects a quest opcode acts on. A LIST focus with no members stays empty, as in the engine
        // (script_resolve_focus_obj: "every follower" of a PC with none ⇒ the condition fails and the set
        // does nothing); a single-object focus that resolves to nothing stands for the PC.
        private object[] QuestTargets(byte sfoType, int sfoValue, ScriptContext ctx)
        {
            object[] set = ResolveSet(sfoType, sfoValue, ctx);
            if (set.Length != 0) return set;
            switch ((Sfo)sfoType)
            {
                case Sfo.Triggerer:
                case Sfo.Attachee:
                case Sfo.ExtraObject:
                case Sfo.Player:
                case Sfo.LocalObject:
                case Sfo.CurrentLoopedObject:
                    return NoQuestTarget;
                default:
                    return set;
            }
        }

        // SCT_PC_QUEST_STATE (script.c:649): every object of op[0]'s set must be in the state — or one of
        // them for an "any-of" set.
        private bool EvalPcQuestState(ScriptCondition c, ScriptContext ctx)
        {
            int quest = GetValue(c.OpType[1], c.OpValue[1], ctx);
            int state = GetValue(c.OpType[2], c.OpValue[2], ctx);
            object[] set = QuestTargets(c.OpType[0], c.OpValue[0], ctx);
            int matched = 0;
            foreach (object obj in set)
            {
                int current = IsQuestPc(obj) ? _globals.GetPcQuestState(quest) : _globals.GetGlobalQuestState(quest);
                if (current == state) matched++;
            }

            return matched != 0 && (matched == set.Length || SfoIsAny(c.OpType[0]));
        }

        // An object condition over op[0]'s focus set: true when ≥1 element matches and either all match or op[0] is
        // an "any-of" SFO (engine: matched != 0 && (matched == cnt || sfo_is_any)).
        private bool EvalObjSet(ScriptCondition c, ScriptContext ctx, System.Func<object, bool> pred)
        {
            object[] set = ResolveSet(c.OpType[0], c.OpValue[0], ctx);
            if (set.Length == 0) return false;
            int matched = 0;
            for (int i = 0; i < set.Length; i++) if (set[i] != null && pred(set[i])) matched++;
            return matched != 0 && (matched == set.Length || SfoIsAny(c.OpType[0]));
        }

        // critter_is_dead (0x45D8D0) counts an absent object as dead, so an empty single focus matches.
        private bool EvalDead(ScriptCondition c, ScriptContext ctx)
        {
            object[] set = ResolveCallTargets(c.OpType[0], c.OpValue[0], ctx);
            int matched = 0;
            foreach (object obj in set) if (obj == null || _host.IsDead(obj)) matched++;
            return matched != 0 && (matched == set.Length || SfoIsAny(c.OpType[0]));
        }

        // The "any-of" focus types (engine script.h sfo_is_any): match ⇒ true if ≥1; the rest require all to match.
        private static bool SfoIsAny(byte sfoType)
        {
            switch ((Sfo)sfoType)
            {
                case Sfo.AnyFollower:
                case Sfo.AnyoneInParty:
                case Sfo.AnyoneInTeam:
                case Sfo.AnyoneInGroup:
                case Sfo.AnyoneInVicinity:
                case Sfo.AnySceneryInVicinity:
                case Sfo.AnyContainerInVicinity:
                case Sfo.AnyPortalInVicinity:
                case Sfo.AnyItemInVicinity:
                    return true;
                default:
                    return false;
            }
        }

        // Assign an object into a focus slot (engine script_set_obj). Only the context-side slots are settable.
        private void SetObj(byte sfoType, int sfoValue, ScriptContext ctx, object obj)
        {
            switch ((Sfo)sfoType)
            {
                case Sfo.Triggerer: ctx.Triggerer = obj; break;
                case Sfo.Attachee: ctx.Attachee = obj; break;
                case Sfo.ExtraObject: ctx.Extra = obj; break;
                case Sfo.LocalObject:
                    if ((uint)sfoValue < (uint)ctx.LocalObjects.Length) ctx.LocalObjects[sfoValue] = obj;
                    break;
                default:
                    WarnOnce($"set focus {(Sfo)sfoType}");
                    break;
            }
        }

        private void WarnOnce(string what)
        {
            if (_warned.Add(what))
                Log?.Invoke($"[ScriptVm] unimplemented {what} — treated as default (see documentation_unity/scripting.md).");
        }
    }
}
