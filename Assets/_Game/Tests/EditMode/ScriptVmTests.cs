using Arcanum.Formats.Script;
using Arcanum.Script;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>
    /// Exercises the script VM (<see cref="ScriptVm"/> + <see cref="ScriptGlobals"/>) — operand resolution,
    /// conditions, the value/flag/arithmetic actions, control flow, and the teleport host call. Scripts are
    /// built in-memory from <see cref="ScriptFile"/>/<see cref="ScriptCondition"/>/<see cref="ScriptAction"/>
    /// (no <c>.scr</c> bytes), so this validates execution semantics, not parsing. See documentation_unity/scripting.md.
    /// </summary>
    public sealed class ScriptVmTests
    {
        private sealed class StubHost : IScriptHost
        {
            public int Calls;
            public int Map = int.MinValue, X, Y;
            public object TeleportTarget;
            public void Teleport(object obj, int mapId, int x, int y)
            {
                Calls++;
                TeleportTarget = obj;
                Map = mapId;
                X = x;
                Y = y;
            }

            // Phase 2: focus resolution returns a configurable object (or a set, for loops / any-every).
            public object Resolved;
            public System.Func<int, int, object[]> ResolveByOperand;
            public object[] ResolvedSet;
            public object[] ResolveFocus(int sfoType, int sfoValue, ScriptContext ctx)
                => ResolveByOperand?.Invoke(sfoType, sfoValue) ?? ResolvedSet ?? (Resolved != null ? new[] { Resolved } : System.Array.Empty<object>());

            public System.Func<object, int> TypeOf; // OBJ_F_TYPE of a focus object (15 = PC, 16 = NPC)
            public int GetObjectType(object obj) => TypeOf?.Invoke(obj) ?? (Equals(obj, "PC") ? 15 : -1);

            public object WaitActor, SchematicActor;
            public int WaitCalls, SchematicCalls, UseCalls, StealCalls;
            public (object source, object item, object target, int skill, int modifier) Used;
            public (object thief, object victim) Stolen;
            public bool Rewielding;
            public void ActionWaitForLeader(object actor) { WaitActor = actor; WaitCalls++; }
            public void StartSchematicUi(object actor) { SchematicActor = actor; SchematicCalls++; }
            public void ActionUseItem(object source, object item, object target, int skill, int modifier)
            { Used = (source, item, target, skill, modifier); UseCalls++; }
            public void ActionStealCoins(object thief, object victim) { Stolen = (thief, victim); StealCalls++; }
            public bool ItemsAreBeingRewielded() => Rewielding;

            public int ToggleCalls; public object Toggled;
            public void TogglePortal(object obj) { ToggleCalls++; Toggled = obj; }

            public object LockTarget; public bool LockState; public int LockCalls;
            public void SetLocked(object obj, bool locked) { LockCalls++; LockTarget = obj; LockState = locked; }

            public bool OpenResult; public bool IsOpen(object obj) => OpenResult;
            public bool DeadResult; public bool IsDead(object obj) => DeadResult;
            public int FateGrants; public void GrantFatePoint(object obj) => FateGrants++;

            public int FloatCalls; public object FloatObj; public int FloatScript, FloatLineNum;
            public bool Nearby = true;
            public bool HasNearbyPlayer(object triggerer) => Nearby;
            public void FloatLine(object obj, int scriptNum, int lineNum) { FloatCalls++; FloatObj = obj; FloatScript = scriptNum; FloatLineNum = lineNum; }
            public int PrintCalls; public object PrintObj; public int PrintLineNum, PrintKind;
            public void PrintLine(object obj, int scriptNum, int lineNum, int messageKind)
            {
                PrintCalls++;
                PrintObj = obj;
                PrintLineNum = lineNum;
                PrintKind = messageKind;
            }

            public int ToggleOffCalls; public object ToggledOff;
            public void ToggleOff(object obj) { ToggleOffCalls++; ToggledOff = obj; }
            public int KillCalls; public object Killed;
            public void Kill(object obj) { KillCalls++; Killed = obj; }

            // Object-state condition queries — configurable results.
            public int GoldResult; public int GetGold(object obj) => GoldResult;
            public bool SwitchedOffResult; public bool IsSwitchedOff(object obj) => SwitchedOffResult;
            public bool FollowingResult; public bool IsFollowingPc(object obj) => FollowingResult;
            public object FollowQueryActor, FollowQueryLeader;
            public bool IsFollowingPc(object obj, object leader)
            { FollowQueryActor = obj; FollowQueryLeader = leader; return FollowingResult; }
            public bool InCombatResult; public bool IsInCombat(object obj) => InCombatResult;
            public bool AtTileResult; public bool IsAtTile(object obj, int x, int y) => AtTileResult;
            public bool WithinRangeResult; public bool IsWithinRange(object obj, int x, int y, int range) => WithinRangeResult;
            public bool NamedResult; public bool IsNamed(object obj, int name) => NamedResult;
            public bool AnimalResult; public bool IsAnimal(object obj) => AnimalResult;
            public bool UndeadResult; public bool IsUndead(object obj) => UndeadResult;

            // Critter/world actions — record the calls.
            public int GoldDelta; public object GoldObj; public void AdjustGold(object obj, int amount) { GoldObj = obj; GoldDelta += amount; }
            public int FollowCalls; public object Followed; public void CritterFollow(object obj) { FollowCalls++; Followed = obj; }
            public object FollowLeader;
            public void CritterFollow(object follower, object leader) { CritterFollow(follower); FollowLeader = leader; }
            public int DisbandCalls; public object Disbanded; public void CritterDisband(object obj) { DisbandCalls++; Disbanded = obj; }
            public int StatResult; public int GetStat(object obj, int stat) => StatResult;
            public int SkillResult; public int GetSkill(object obj, int skill) => SkillResult;
            public bool KnowsSpellResult; public bool KnowsSpell(object obj, int spell) => KnowsSpellResult;
            public int DialogCalls; public object DialogObj; public int DialogLine; public int DialogScriptNum, DialogScriptLine;
            public bool MetPc, InDialog, Daytime = true; public int HasItemName = -1;
            public bool HasMetPc(object obj) => MetPc;
            public bool IsInDialog(object obj) => InDialog;
            public bool IsDaytime() => Daytime;
            public bool HasItemNamed(object obj, int nameId) => nameId == HasItemName;
            public int MonsterSpecie = -1; public bool IsMonsterOfType(object obj, int specie) => specie == MonsterSpecie;
            public int WieldingName = -1; public bool IsWieldingItemNamed(object obj, int nameId) => nameId == WieldingName;
            public int KnownRumor = -1; public bool RumorKnown(object obj, int rumorId) => rumorId == KnownRumor;
            public int LastQuelledRumorQuery = int.MinValue;
            public bool RumorQuelled(int rumorId) { LastQuelledRumorQuery = rumorId; return rumorId == QuelledRumor; }
            public object ConditionMatch;
            public int ConditionId;
            public readonly System.Collections.Generic.List<(Sct condition, object obj, int id)> ConditionQueries
                = new System.Collections.Generic.List<(Sct, object, int)>();
            private bool QueryCondition(Sct condition, object obj, int id = -1)
            {
                ConditionQueries.Add((condition, obj, id));
                return ReferenceEquals(obj, ConditionMatch) && (id < 0 || id == ConditionId);
            }
            public bool HasBlessing(object obj, int id) => QueryCondition(Sct.ObjHasBless, obj, id);
            public bool HasCurse(object obj, int id) => QueryCondition(Sct.ObjHasCurse, obj, id);
            public bool HasReputation(object obj, int id) => QueryCondition(Sct.ObjHasReputation, obj, id);
            public bool IsWaitingForLeader(object obj) => QueryCondition(Sct.WaitingForLeader, obj);
            public bool IsJilted(object obj) => QueryCondition(Sct.ObjJilted, obj);
            public bool HasSurrendered(object obj) => QueryCondition(Sct.ObjHasSurrendered, obj);
            public bool IsProwling(object obj) => QueryCondition(Sct.Prowling, obj);
            public bool IsIdentified(object obj) => QueryCondition(Sct.Identified, obj);
            public bool HasBadAssociates(object obj) => QueryCondition(Sct.ObjHasBadAssociates, obj);
            public bool HasMaximumFollowers(object obj) => QueryCondition(Sct.ObjHasMaxFollowers, obj);
            public bool IsBusted(object obj) => QueryCondition(Sct.ObjIsBusted, obj);
            public bool IsInfluencedBySpell(object obj, int id) => QueryCondition(Sct.ObjIsInfluencedBySpell, obj, id);
            public uint SpellFlagBits;
            public uint GetSpellFlags(object obj) => ReferenceEquals(obj, ConditionMatch) ? SpellFlagBits : 0;
            public bool CanOpen = true; public bool CanOpenPortal(object a, object p, int dir) => CanOpen;
            public bool CanOpenContainer(object a, object c) => CanOpen;
            public bool CanSee = true; public bool CanSeeObj(object a, object b) => CanSee;
            public bool CanHearObj(object a, object b) => CanSee;
            public void StartDialog(object obj, int dialogLine, int scriptNum, int scriptLine) { DialogCalls++; DialogObj = obj; DialogLine = dialogLine; DialogScriptNum = scriptNum; DialogScriptLine = scriptLine; }

            // Combat / magick actions — record the calls.
            public int AttackCalls; public readonly System.Collections.Generic.List<object> Attackers = new(); public object Attacker, AttackTarget; public void Attack(object a, object t) { AttackCalls++; Attackers.Add(a); Attacker = a; AttackTarget = t; }
            public int DamageAmount, DamageType; public object DamageObj, DamageAttacker;
            public void Damage(object obj, int amount, int type, object attacker = null) { DamageObj = obj; DamageAmount = amount; DamageType = type; DamageAttacker = attacker; }
            public int HealHpAmount; public void HealHp(object obj, int amount) { HealHpAmount += amount; }
            public int HealFatigueAmount; public void HealFatigue(object obj, int amount) { HealFatigueAmount += amount; }
            public readonly System.Collections.Generic.List<(object obj, int amount)> PoisonHeals
                = new System.Collections.Generic.List<(object, int)>();
            public void HealPoison(object obj, int amount) => PoisonHeals.Add((obj, amount));
            public int CastSpellNum; public object CastSource, CastTarget; public void CastSpell(object s, int spell, object t) { CastSpellNum = spell; CastSource = s; CastTarget = t; }
            public bool CastWasFree, CastWasUnresistable;
            public void CastSpellOn(object source, int spell, object target) => CastSpell(source, spell, target);
            public void CastSpellWithOptions(object source, int spell, object target, bool free, bool unresistable)
            {
                CastSpell(source, spell, target);
                CastWasFree = free;
                CastWasUnresistable = unresistable;
            }
            public int MarkedArea = int.MinValue; public void MarkMapLocation(object pc, int area) => MarkedArea = area;
            public int SetRumorId = int.MinValue; public void SetRumor(object pc, int rumor) => SetRumorId = rumor;
            public int UnfoggedMap = int.MinValue; public void UnfogTownmap(int map) => UnfoggedMap = map;
            public int QuelledRumor = int.MinValue; public void QuellRumor(object pc, int rumor) => QuelledRumor = rumor;
            public int CallExSap = int.MinValue, CallExLine; public object CallExAttachee;
            public void RunObjectScript(object triggerer, object attachee, int sap, int line) { CallExSap = sap; CallExLine = line; CallExAttachee = attachee; }
            public Arcanum.Formats.Script.ScriptFile ScriptResult; public Arcanum.Formats.Script.ScriptFile GetScript(int num) => ScriptResult;

            // Delayed calls / creation / sound / fx / reaction / effects — record the calls.
            public readonly System.Collections.Generic.List<(int num, int line, object trig, object att, int seconds, bool at)> Scheduled
                = new System.Collections.Generic.List<(int, int, object, object, int, bool)>();
            public void ScheduleScriptCall(int scriptNum, int line, object triggerer, object attachee, int seconds, bool atTimeOfDay)
                => Scheduled.Add((scriptNum, line, triggerer, attachee, seconds, atTimeOfDay));
            public (int num, object att) RemovedCall = (int.MinValue, null);
            public void RemoveScriptCall(int scriptNum, object attachee) => RemovedCall = (scriptNum, attachee);
            public (int proto, object near) Created = (int.MinValue, null);
            public void CreateObject(int proto, object nearObj) => Created = (proto, nearObj);
            public (int proto, object parent) CreatedItem = (int.MinValue, null);
            public void CreateItem(int proto, object parent) => CreatedItem = (proto, parent);
            public (int name, object from, object to) Transferred = (int.MinValue, null, null);
            public void TransferItemNamed(int nameId, object from, object to) => Transferred = (nameId, from, to);
            public (int name, object holder) DestroyedNamed = (int.MinValue, null);
            public void DestroyItemNamed(int nameId, object holder) => DestroyedNamed = (nameId, holder);
            public int PlayedSound = int.MinValue; public void PlaySound(int soundId) => PlayedSound = soundId;
            public (int id, object obj) PlayedSoundOn = (int.MinValue, null);
            public void PlaySoundOn(int soundId, object obj) => PlayedSoundOn = (soundId, obj);
            public (int music, int ambient) Scheme = (int.MinValue, int.MinValue);
            public void PlaySoundScheme(int musicScheme, int ambientScheme) => Scheme = (musicScheme, ambientScheme);
            public readonly System.Collections.Generic.List<(object obj, int fx, bool spell, bool play)> Fx
                = new System.Collections.Generic.List<(object, int, bool, bool)>();
            public void PlaySpellEyeCandy(object obj, int fx) => Fx.Add((obj, fx, true, true));
            public void StopSpellEyeCandy(object obj, int fx) => Fx.Add((obj, fx, true, false));
            public void PlayScriptEyeCandy(object obj, int num) => Fx.Add((obj, num, false, true));
            public void StopScriptEyeCandy(object obj, int num) => Fx.Add((obj, num, false, false));
            public int Reaction = 50; public int GetReaction(object npc, object pc) => Reaction;
            public readonly System.Collections.Generic.List<int> ReactionDeltas = new System.Collections.Generic.List<int>();
            public void AdjustReaction(object npc, object pc, int delta) => ReactionDeltas.Add(delta);
            public readonly System.Collections.Generic.List<(object obj, int effect, int cause)> EffectsAdded
                = new System.Collections.Generic.List<(object, int, int)>();
            public void AddEffect(object obj, int effectNum, int cause) => EffectsAdded.Add((obj, effectNum, cause));
            public int AdjustRatio; public int PowerRatio = 100;
            public int MagictechAdjustmentRatio(object item, object source, object target) => AdjustRatio;
            public int ItemEffectivePowerRatio(object item, object source) => PowerRatio;
            public object ArtNumObj; public int ArtNumValue = -1;
            public void ChangeArtNum(object obj, int num) { ArtNumObj = obj; ArtNumValue = num; }
            public readonly System.Collections.Generic.List<(bool night, int x, int y, int? map)> Standpoints
                = new System.Collections.Generic.List<(bool, int, int, int?)>();
            public void SetStandpoint(object obj, bool night, int x, int y, int? map = null) => Standpoints.Add((night, x, y, map));
            public readonly System.Collections.Generic.List<(object obj, int sap, int num)> SapScripts
                = new System.Collections.Generic.List<(object, int, int)>();
            public void SetSapScript(object obj, int sap, int num) => SapScripts.Add((obj, sap, num));
            public readonly System.Collections.Generic.List<(object pc, int type, int num)> Writtens
                = new System.Collections.Generic.List<(object, int, int)>();
            public void ShowWritten(object pc, int writtenType, int num) => Writtens.Add((pc, writtenType, num));
            public object WrittenStartObj; public int WrittenStartValue = -1;
            public void SetWrittenStart(object obj, int start) { WrittenStartObj = obj; WrittenStartValue = start; }
            public readonly System.Collections.Generic.List<(object obj, int effect)> EffectsRemoved
                = new System.Collections.Generic.List<(object, int)>();
            public void RemoveEffect(object obj, int effectNum) => EffectsRemoved.Add((obj, effectNum));
            public readonly System.Collections.Generic.List<int> QueuedSlides = new System.Collections.Generic.List<int>();
            public void QueueSlide(int slide) => QueuedSlides.Add(slide);
            public int EndGameCalls; public void EndGameAndPlaySlides() => EndGameCalls++;
            public (int secs, int sound, int movie, int delay) Faded = (int.MinValue, 0, 0, 0);
            public void Fade(int seconds, int soundId, int movieId, int delaySeconds) => Faded = (seconds, soundId, movieId, delaySeconds);
            public (int secs, int sound, int movie, object obj, int map, int x, int y) FadeTeleported = (int.MinValue, 0, 0, null, 0, 0, 0);
            public void FadeAndTeleport(int seconds, int soundId, int movieId, object obj, int mapId, int x, int y)
                => FadeTeleported = (seconds, soundId, movieId, obj, mapId, x, y);
            public (object obj, int qty) Drained = (null, int.MinValue);
            public void DrainCharges(object obj, int qty) => Drained = (obj, qty);
            public (int cur, int max) HitPoints = (37, 50);
            public (int current, int max) GetHitPoints(object obj) => HitPoints;
            public (int current, int max) GetFatiguePoints(object obj) => (11, 20);
            public int GetCurrentHour() => 13;
            public int GetHoursSinceStartup() => 49;
            public object DestroyedObj; public void DestroyObject(object obj) => DestroyedObj = obj;
            public object TransformedTo; public int TransformProto = int.MinValue;
            public object TransformToProto(object obj, int proto) { TransformProto = proto; return TransformedTo ?? obj; }
            public readonly System.Collections.Generic.List<(int x, int y)> SectorToggles = new System.Collections.Generic.List<(int, int)>();
            public void ToggleSectorBlocked(int x, int y) => SectorToggles.Add((x, y));
            public bool SectorBlocked; public bool SectorIsBlocked(int x, int y) => SectorBlocked;
            public int Mastery = -1; public int GetSpellMastery(object obj) => Mastery;
        }

        private static readonly (Svt t, int v) Focus = ((Svt)0, 0); // an object operand (op_type read as Sfo, not Svt)
        private static (Svt t, int v) Obj(Sfo sfo, int v = 0) => ((Svt)(int)sfo, v); // object operand of a specific Sfo

        // ── builders ──
        private static ScriptAction Act(Sat type, params (Svt t, int v)[] ops)
        {
            var a = new ScriptAction { Type = (int)type };
            for (int i = 0; i < ops.Length && i < 8; i++) { a.OpType[i] = (byte)ops[i].t; a.OpValue[i] = ops[i].v; }
            return a;
        }

        private static ScriptAction Nop() => new ScriptAction { Type = (int)Sat.DoNothing };

        [Test]
        public void SkillActionsResolveValueOperandsAndUseSingleObjectPerOperand()
        {
            object actor = new object(), item = new object(), target = new object(), ignored = new object();
            object[] objects = { actor, item, target };
            var host = new StubHost { ResolveByOperand = (type, value) => new[] { objects[value], ignored } };
            RunOn(File(
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 7), (Svt.Number, 10)), Nop()),
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 8), (Svt.Number, -13)), Nop()),
                Cond(Sct.True, Act(Sat.ActionUseItem, Obj(Sfo.Triggerer, 0), Obj(Sfo.Triggerer, 1),
                    Obj(Sfo.Triggerer, 2), (Svt.GlVar, 7), (Svt.GlVar, 8)), Nop()),
                Cond(Sct.True, Act(Sat.ActionTryToSteal100Coins, Obj(Sfo.Triggerer, 0), Obj(Sfo.Triggerer, 2)), Nop())), host);
            Assert.AreEqual((actor, item, target, 10, -13), host.Used);
            Assert.AreEqual((actor, target), host.Stolen);
            Assert.AreEqual(1, host.UseCalls);
            Assert.AreEqual(1, host.StealCalls);
        }

        [Test]
        public void WaitAndSchematicDispatchOneActorWithoutFocusExpansion()
        {
            object first = new object();
            var host = new StubHost { ResolvedSet = new[] { first, new object() } };
            RunOn(File(Cond(Sct.True, Act(Sat.ActionWaitForLeader, Focus), Nop()),
                Cond(Sct.True, Act(Sat.StartSchematicUi, Focus), Nop())), host);
            Assert.AreSame(first, host.WaitActor);
            Assert.AreSame(first, host.SchematicActor);
            Assert.AreEqual(1, host.WaitCalls);
            Assert.AreEqual(1, host.SchematicCalls);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RewieldConditionUsesHostExecutionState(bool rewielding)
        {
            var host = new StubHost { Rewielding = rewielding };
            RunOn(File(Cond(Sct.ItemsAreBeingRewielded, Act(Sat.StartSchematicUi, Focus), Nop())), host);
            Assert.AreEqual(rewielding ? 1 : 0, host.SchematicCalls);
        }

        private static ScriptCondition Cond(Sct type, ScriptAction action, ScriptAction els, params (Svt t, int v)[] ops)
        {
            var c = new ScriptCondition { Type = (int)type, Action = action, Els = els };
            for (int i = 0; i < ops.Length && i < 8; i++) { c.OpType[i] = (byte)ops[i].t; c.OpValue[i] = ops[i].v; }
            return c;
        }

        private static ScriptFile File(params ScriptCondition[] entries)
        {
            var f = new ScriptFile();
            f.Entries.AddRange(entries);
            return f;
        }

        // Run a file on a fresh VM/ctx; expose the globals it mutated.
        private static (bool runDefault, ScriptGlobals globals, ScriptContext ctx, StubHost host) Run(ScriptFile file)
        {
            var host = new StubHost();
            var globals = new ScriptGlobals();
            var ctx = new ScriptContext();
            bool rd = new ScriptVm(host, globals).Execute(file, ctx);
            return (rd, globals, ctx, host);
        }

        // Run a file on a VM with a pre-configured host (so tests can set condition results / focus sets).
        private static (ScriptGlobals globals, ScriptContext ctx) RunOn(ScriptFile file, StubHost host)
        {
            var globals = new ScriptGlobals();
            var ctx = new ScriptContext();
            new ScriptVm(host, globals).Execute(file, ctx);
            return (globals, ctx);
        }

        // ── ScriptGlobals ──

        [Test]
        public void Globals_VarsRoundTrip_AndIgnoreOutOfRange()
        {
            var g = new ScriptGlobals();
            g.SetVar(5, 42);
            Assert.That(g.GetVar(5), Is.EqualTo(42));
            Assert.That(g.GetVar(1), Is.EqualTo(0));
            Assert.DoesNotThrow(() => { g.SetVar(-1, 1); g.SetVar(999999, 1); });
            Assert.That(g.GetVar(-1), Is.EqualTo(0));
            Assert.That(g.GetVar(999999), Is.EqualTo(0));
        }

        [Test]
        public void Globals_FlagsAreBitPackedAcrossWords()
        {
            var g = new ScriptGlobals();
            g.SetFlag(0, 1);
            g.SetFlag(33, 1);   // second 32-bit word
            g.SetFlag(3199, 1); // last flag (word 99)
            Assert.That(g.GetFlag(0), Is.EqualTo(1));
            Assert.That(g.GetFlag(33), Is.EqualTo(1));
            Assert.That(g.GetFlag(3199), Is.EqualTo(1));
            Assert.That(g.GetFlag(1), Is.EqualTo(0));
            g.SetFlag(33, 0);
            Assert.That(g.GetFlag(33), Is.EqualTo(0));
            Assert.That(g.GetFlag(0), Is.EqualTo(1)); // unrelated flag untouched
        }

        [Test]
        public void Globals_StoryStateOnlyAdvances()
        {
            var g = new ScriptGlobals();
            g.SetStoryState(5);
            Assert.That(g.StoryState, Is.EqualTo(5));
            g.SetStoryState(3); // lower is ignored
            Assert.That(g.StoryState, Is.EqualTo(5));
            g.SetStoryState(7);
            Assert.That(g.StoryState, Is.EqualTo(7));
        }

        // ── operands + arithmetic ──

        [Test]
        public void AssignNum_WritesGlobalVarFromLiteral()
        {
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 3), (Svt.Number, 42)), Nop())));
            Assert.That(g.GetVar(3), Is.EqualTo(42));
        }

        [Test]
        public void Arithmetic_AddSubtractMultiplyDivide_OverGlobalVars()
        {
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 10)), Nop()),
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 1), (Svt.Number, 3)), Nop()),
                Cond(Sct.True, Act(Sat.Add, (Svt.GlVar, 2), (Svt.GlVar, 0), (Svt.GlVar, 1)), Nop()),
                Cond(Sct.True, Act(Sat.Subtract, (Svt.GlVar, 3), (Svt.GlVar, 0), (Svt.GlVar, 1)), Nop()),
                Cond(Sct.True, Act(Sat.Multiply, (Svt.GlVar, 4), (Svt.GlVar, 0), (Svt.GlVar, 1)), Nop()),
                Cond(Sct.True, Act(Sat.Divide, (Svt.GlVar, 5), (Svt.GlVar, 0), (Svt.GlVar, 1)), Nop())));
            Assert.That(g.GetVar(2), Is.EqualTo(13));
            Assert.That(g.GetVar(3), Is.EqualTo(7));
            Assert.That(g.GetVar(4), Is.EqualTo(30));
            Assert.That(g.GetVar(5), Is.EqualTo(3)); // integer 10/3
        }

        [Test]
        public void Divide_ByZero_IsGuarded_LeavesTargetUnchanged()
        {
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 2), (Svt.Number, 99)), Nop()),
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 5)), Nop()),
                Cond(Sct.True, Act(Sat.Divide, (Svt.GlVar, 2), (Svt.GlVar, 0), (Svt.GlVar, 1)), Nop()))); // GlVar1 == 0
            Assert.That(g.GetVar(2), Is.EqualTo(99));
        }

        [Test]
        public void LoopFor_SkipsBody_AndResumesAfterLoopEnd()
        {
            // The focus-object set isn't resolved yet, so LOOP_FOR must skip its body (zero iterations) and
            // continue past LOOP_END — never running the body on a wrong/absent loop object.
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.LoopFor), Nop()),                                    // 0: loop start
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 1), (Svt.Number, 7)), Nop()), // 1: body (skipped)
                Cond(Sct.True, Act(Sat.LoopEnd), Nop()),                                    // 2: loop end
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 2), (Svt.Number, 99)), Nop()))); // 3: after loop

            Assert.That(g.GetVar(1), Is.EqualTo(0));  // body skipped
            Assert.That(g.GetVar(2), Is.EqualTo(99)); // resumed after LOOP_END
        }

        [Test]
        public void Counters_PackInto8BitSlices()
        {
            var (_, _, ctx, _) = Run(File(
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.Counter, 0), (Svt.Number, 200)), Nop()),
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.Counter, 1), (Svt.Number, 5)), Nop())));
            Assert.That((int)(ctx.LocalCounters & 0xFF), Is.EqualTo(200));
            Assert.That((int)((ctx.LocalCounters >> 8) & 0xFF), Is.EqualTo(5));
        }

        // ── conditions ──

        [Test]
        public void Eq_RunsActionWhenEqual_ElseEls()
        {
            var (_, gt, _, _) = Run(File(Cond(Sct.Eq,
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                (Svt.Number, 5), (Svt.Number, 5))));
            Assert.That(gt.GetVar(0), Is.EqualTo(1));

            var (_, gf, _, _) = Run(File(Cond(Sct.Eq,
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                (Svt.Number, 5), (Svt.Number, 6))));
            Assert.That(gf.GetVar(0), Is.EqualTo(2));
        }

        [Test]
        public void Le_ComparesOperandsInOrder()
        {
            var (_, le, _, _) = Run(File(Cond(Sct.Le,
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                (Svt.Number, 3), (Svt.Number, 5))));
            Assert.That(le.GetVar(0), Is.EqualTo(1)); // 3 <= 5

            var (_, gt, _, _) = Run(File(Cond(Sct.Le,
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                (Svt.Number, 6), (Svt.Number, 5))));
            Assert.That(gt.GetVar(0), Is.EqualTo(2)); // 6 <= 5 is false → els
        }

        [Test]
        public void GlobalFlag_SetThenTested_ThenCleared()
        {
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.SetGlobalFlag, (Svt.Number, 50)), Nop()),
                Cond(Sct.GlobalFlag,
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                    (Svt.Number, 50))));
            Assert.That(g.GetFlag(50), Is.EqualTo(1));
            Assert.That(g.GetVar(0), Is.EqualTo(1));

            var (_, g2, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.SetGlobalFlag, (Svt.Number, 50)), Nop()),
                Cond(Sct.True, Act(Sat.ClearGlobalFlag, (Svt.Number, 50)), Nop()),
                Cond(Sct.GlobalFlag,
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                    (Svt.Number, 50))));
            Assert.That(g2.GetFlag(50), Is.EqualTo(0));
            Assert.That(g2.GetVar(0), Is.EqualTo(2));
        }

        [Test]
        public void LocalFlag_SetThenTested()
        {
            var (_, g, ctx, _) = Run(File(
                Cond(Sct.True, Act(Sat.SetLocalFlag, (Svt.Number, 3)), Nop()),
                Cond(Sct.LocalFlag,
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                    (Svt.Number, 3))));
            Assert.That(ctx.LocalFlags & (1u << 3), Is.Not.EqualTo(0u));
            Assert.That(g.GetVar(0), Is.EqualTo(1));
        }

        // ── story state actions ──

        [Test]
        public void StoryState_SetThenGetIntoVar()
        {
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.SetStoryState, (Svt.Number, 7)), Nop()),
                Cond(Sct.True, Act(Sat.GetStoryState, (Svt.GlVar, 0)), Nop())));
            Assert.That(g.StoryState, Is.EqualTo(7));
            Assert.That(g.GetVar(0), Is.EqualTo(7));
        }

        // ── object-state conditions / critter+combat actions / loops / call-script ──

        [Test]
        public void ObjIsInCombat_BranchesOnHostResult()
        {
            var host = new StubHost { Resolved = new object(), InCombatResult = true };
            var (g, _) = RunOn(File(Cond(Sct.ObjIsInCombat,
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                Obj(Sfo.Triggerer))), host);
            Assert.That(g.GetVar(0), Is.EqualTo(1)); // in combat → true branch
        }

        [Test]
        public void HasGold_TrueWhenAtLeastAmount()
        {
            var host = new StubHost { Resolved = new object(), GoldResult = 100 };
            var (g, _) = RunOn(File(Cond(Sct.HasGold,
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)), Nop(),
                Obj(Sfo.Triggerer), (Svt.Number, 50))), host);
            Assert.That(g.GetVar(0), Is.EqualTo(1)); // 100 >= 50
        }

        [Test]
        public void AdjustGold_PassesAmountToHost()
        {
            var host = new StubHost { Resolved = new object() };
            RunOn(File(Cond(Sct.True, Act(Sat.AdjustGold, Obj(Sfo.Triggerer), (Svt.Number, 25)), Nop())), host);
            Assert.That(host.GoldDelta, Is.EqualTo(25));
        }

        [Test]
        public void GetStat_WritesHostStatToVar()
        {
            var host = new StubHost { Resolved = new object(), StatResult = 14 };
            var (g, _) = RunOn(File(Cond(Sct.True,
                Act(Sat.GetStat, (Svt.Number, 0), Obj(Sfo.Triggerer), (Svt.GlVar, 0)), Nop())), host);
            Assert.That(g.GetVar(0), Is.EqualTo(14));
        }

        [Test]
        public void GetMagictechAdjustment_AppliesEngineFormula()
        {
            // result = value·(100 − ratio)/100 (script.c SAT_GET_MAGICTECH_ADJUSTMENT).
            var host = new StubHost { Resolved = new object(), AdjustRatio = 25 };
            var (g, _) = RunOn(File(Cond(Sct.True,
                Act(Sat.GetMagictechAdjustment, (Svt.Number, 40), Obj(Sfo.Triggerer), Obj(Sfo.Triggerer),
                    Obj(Sfo.Attachee), (Svt.GlVar, 0)), Nop())), host);
            Assert.That(g.GetVar(0), Is.EqualTo(30));
        }

        [Test]
        public void GetMagictechAdjustmentEx_AppliesEngineFormula()
        {
            // result = (value·effectiveness + 50)/100, rounded (SAT_GET_MAGICTECH_ADJUSTMENT_EX).
            var host = new StubHost { Resolved = new object(), PowerRatio = 150 };
            var (g, _) = RunOn(File(Cond(Sct.True,
                Act(Sat.GetMagictechAdjustmentEx, (Svt.Number, 10), Obj(Sfo.Triggerer), Obj(Sfo.Triggerer),
                    (Svt.GlVar, 0)), Nop())), host);
            Assert.That(g.GetVar(0), Is.EqualTo(15));
        }

        [Test]
        public void ChangeArtNum_PassesObjectAndNumToHost()
        {
            var host = new StubHost { Resolved = new object() };
            RunOn(File(Cond(Sct.True,
                Act(Sat.ChangeArtNum, Obj(Sfo.Triggerer), (Svt.Number, 7)), Nop())), host);
            Assert.That(host.ArtNumObj, Is.SameAs(host.Resolved));
            Assert.That(host.ArtNumValue, Is.EqualTo(7));
        }

        [Test]
        public void ChangeScript_WritesOtherSlotThroughHost()
        {
            var host = new StubHost { Resolved = new object() };
            RunOn(File(Cond(Sct.True,
                Act(Sat.ChangeScript, Obj(Sfo.Triggerer), (Svt.Number, 19), (Svt.Number, 777)), Nop())), host);
            Assert.That(host.SapScripts, Is.EqualTo(
                new System.Collections.Generic.List<(object, int, int)> { (host.Resolved, 19, 777) }));
        }

        [Test]
        public void ChangeScript_OnOwnRunningSlotSwapsScriptNumLikeChangeThis()
        {
            // Engine script.c:2380: targeting THIS invocation's (attachee, slot) rewrites state->script_num
            // instead of the object's slot array — the caller persists it like CHANGE_THIS_SCRIPT.
            var self = new object();
            var host = new StubHost { Resolved = self };
            var ctx = new ScriptContext { Attachee = self, AttachmentPoint = 19, ScriptNum = 100 };
            new ScriptVm(host).Execute(File(Cond(Sct.True,
                Act(Sat.ChangeScript, Obj(Sfo.Attachee), (Svt.Number, 19), (Svt.Number, 888)), Nop())), ctx);
            Assert.That(ctx.ScriptNum, Is.EqualTo(888));
            Assert.That(host.SapScripts, Is.Empty);
        }

        [Test]
        public void ChangeThisScript_KeepsItsOwnDialogUntilTheRunIsOver()
        {
            // Nasrudin's answer to Virgil (1872): the slot goes back to 1108, the lines still come from 1872 (0x447320).
            var npc = new object();
            var host = new StubHost { Resolved = npc, Nearby = true };
            var ctx = new ScriptContext { Triggerer = "PC", Attachee = npc, AttachmentPoint = 9, ScriptNum = 1872 };
            new ScriptVm(host).Execute(File(
                Cond(Sct.True, Act(Sat.ChangeThisScriptToScript, (Svt.Number, 1108)), Nop()),
                Cond(Sct.True, Act(Sat.FloatLine, (Svt.Number, 1), Obj(Sfo.Attachee)), Nop())), ctx);
            Assert.That(host.FloatScript, Is.EqualTo(1872));
            Assert.That(ctx.ScriptNum, Is.EqualTo(1108));
        }

        [Test]
        public void ChangeThisScript_ThenCallingItsOwnSlotRunsTheNewScript()
        {
            var npc = new object();
            var host = new StubHost { Resolved = npc };
            var ctx = new ScriptContext { Triggerer = "PC", Attachee = npc, AttachmentPoint = 9, ScriptNum = 1872 };
            new ScriptVm(host).Execute(File(
                Cond(Sct.True, Act(Sat.ChangeThisScriptToScript, (Svt.Number, 1108)), Nop()),
                Cond(Sct.True, Act(Sat.CallScriptEx, Obj(Sfo.Attachee), (Svt.Number, 9), (Svt.Number, 0), Obj(Sfo.Triggerer)), Nop())), ctx);
            Assert.That(host.SapScripts, Is.EqualTo(new System.Collections.Generic.List<(object, int, int)> { (npc, 9, 1108) }));
        }

        [Test]
        public void QueueSlideAndEndGame_Dispatch()
        {
            var (_, _, _, host) = Run(File(
                Cond(Sct.True, Act(Sat.QueueSlide, (Svt.Number, 37)), Nop()),
                Cond(Sct.True, Act(Sat.QueueSlide, (Svt.Number, 38)), Nop()),
                Cond(Sct.True, Act(Sat.EndGameAndPlaySlides), Nop())));
            Assert.That(host.QueuedSlides, Is.EqualTo(new[] { 37, 38 }));
            Assert.That(host.EndGameCalls, Is.EqualTo(1));
        }

        [TestCase(Sfo.Triggerer, Sfo.Attachee, 1)]
        [TestCase(Sfo.Triggerer, Sfo.EveryoneInVicinity, 0)]
        public void ACallWithoutObjectsRuns_AnEmptyListDoesNot(Sfo triggerer, Sfo attachee, int queued)
        {
            // The game ends without a triggerer or an attachee: 997 calls 2928, which queues the slides.
            var host = new StubHost { ScriptResult = File(Cond(Sct.True, Act(Sat.QueueSlide, (Svt.Number, 46)), Nop())) };
            var file = File(Cond(Sct.True,
                Act(Sat.CallScript, (Svt.Number, 2928), (Svt.Number, 0), Obj(triggerer), Obj(attachee)), Nop()));
            new ScriptVm(host).Execute(file, new ScriptContext { ScriptNum = 997 });
            Assert.That(host.QueuedSlides.Count, Is.EqualTo(queued));
        }

        [TestCase(Sfo.Attachee, true)]
        [TestCase(Sfo.EveryoneInVicinity, false)]
        public void AnAbsentObjectIsDead_AnEmptyListIsNot(Sfo focus, bool isDead)
        {
            var host = new StubHost();
            new ScriptVm(host).Execute(File(Cond(Sct.ObjIsDead, Act(Sat.QueueSlide, (Svt.Number, 1)), Nop(), Obj(focus))),
                new ScriptContext());
            Assert.That(host.QueuedSlides.Count, Is.EqualTo(isDead ? 1 : 0));
        }

        [Test]
        public void Fade_PassesAllFourOperands()
        {
            // op0=game seconds, op1=sound, op2=movie, op3=fade-in delay (script.c:2444).
            var (_, _, _, host) = Run(File(Cond(Sct.True,
                Act(Sat.Fade, (Svt.Number, 5), (Svt.Number, 6001), (Svt.Number, 2), (Svt.Number, 30)), Nop())));
            Assert.That(host.Faded, Is.EqualTo((5, 6001, 2, 30)));
        }

        [Test]
        public void FadeAndTeleport_ConvertsMapKeyAndPassesObj()
        {
            // op0..2 fx, op3 obj, op4 map key 5000+ (→ −4999), op5/6 tile (script.c:2405).
            var host = new StubHost { Resolved = new object() };
            RunOn(File(Cond(Sct.True, Act(Sat.FadeAndTeleport,
                (Svt.Number, 3), (Svt.Number, 0), (Svt.Number, 0), Obj(Sfo.Triggerer),
                (Svt.Number, 5024), (Svt.Number, 400), (Svt.Number, 500)), Nop())), host);
            Assert.That(host.FadeTeleported.map, Is.EqualTo(25));
            Assert.That(host.FadeTeleported.obj, Is.SameAs(host.Resolved));
            Assert.That((host.FadeTeleported.secs, host.FadeTeleported.x, host.FadeTeleported.y), Is.EqualTo((3, 400, 500)));
        }

        [Test]
        public void DrainCharges_ReadsValueFirstObjectSecond()
        {
            // Reversed operand order: op0 = qty, op1 = obj (script.c:2751).
            var host = new StubHost { Resolved = new object() };
            RunOn(File(Cond(Sct.True,
                Act(Sat.DrainCharges, (Svt.Number, 4), Obj(Sfo.Triggerer)), Nop())), host);
            Assert.That(host.Drained.obj, Is.SameAs(host.Resolved));
            Assert.That(host.Drained.qty, Is.EqualTo(4));
        }

        [Test]
        public void GetHitPoints_WritesCurrentAndMax()
        {
            // op0=obj → op1=current, op2=max (script.c:2531); results land in global vars 1/2.
            var host = new StubHost { Resolved = new object(), HitPoints = (37, 50) };
            var (g, _) = RunOn(File(Cond(Sct.True,
                Act(Sat.GetHitPoints, Obj(Sfo.Triggerer), (Svt.GlVar, 1), (Svt.GlVar, 2)), Nop())), host);
            Assert.That(g.GetVar(1), Is.EqualTo(37));
            Assert.That(g.GetVar(2), Is.EqualTo(50));
        }

        [Test]
        public void ClockGetters_WriteIntoOp0()
        {
            var host = new StubHost();
            var (g, _) = RunOn(File(
                Cond(Sct.True, Act(Sat.GetCurrentHour, (Svt.GlVar, 1)), Nop()),
                Cond(Sct.True, Act(Sat.GetHoursSinceStartup, (Svt.GlVar, 2)), Nop()),
                Cond(Sct.True, Act(Sat.GetDaySinceStartup, (Svt.GlVar, 3)), Nop())), host);
            Assert.That(g.GetVar(1), Is.EqualTo(13));
            Assert.That(g.GetVar(2), Is.EqualTo(49));
            Assert.That(g.GetVar(3), Is.EqualTo(1)); // interface default: day 1 (1-based)
        }

        [Test]
        public void SetPcQuestUnbotched_RevertsOnlyBotched()
        {
            var host = new StubHost();
            var globals = new ScriptGlobals();
            globals.SetPcQuestState(70, 3); // ACHIEVED
            globals.SetPcQuestState(70, 6); // BOTCHED — for the PC and globally
            Assert.That(globals.GetPcQuestState(70), Is.EqualTo(6));
            new ScriptVm(host, globals).Execute(File(Cond(Sct.True,
                Act(Sat.SetPcQuestUnbotched, Focus, (Svt.Number, 70)), Nop())), new ScriptContext());
            Assert.That(globals.GetPcQuestState(70), Is.EqualTo(3)); // back to the state it was botched in
            Assert.That(globals.GetGlobalQuestState(70), Is.EqualTo(2)); // and open again for everybody

            globals.SetPcQuestState(71, 4); // COMPLETED stays terminal
            new ScriptVm(host, globals).Execute(File(Cond(Sct.True,
                Act(Sat.SetPcQuestUnbotched, Focus, (Svt.Number, 71)), Nop())), new ScriptContext());
            Assert.That(globals.GetPcQuestState(71), Is.EqualTo(4));
        }

        [Test]
        public void TransformAttachee_RepointsContextAttachee()
        {
            var host = new StubHost { TransformedTo = new object() };
            var ctx = new ScriptContext { Attachee = new object() };
            new ScriptVm(host).Execute(File(Cond(Sct.True,
                Act(Sat.TransformAttacheeIntoBasicPrototype, (Svt.Number, 6041)), Nop())), ctx);
            Assert.That(host.TransformProto, Is.EqualTo(6041));
            Assert.That(ctx.Attachee, Is.SameAs(host.TransformedTo));
        }

        [Test]
        public void SectorBlockedConditionAndToggle_UseTileValues()
        {
            var host = new StubHost { SectorBlocked = true };
            var (g, _) = RunOn(File(
                Cond(Sct.SectorIsBlocked, Act(Sat.AssignNum, (Svt.GlVar, 1), (Svt.Number, 7)), Nop(),
                    (Svt.Number, 320), (Svt.Number, 448)),
                Cond(Sct.True, Act(Sat.ToggleSectorBlocked, (Svt.Number, 320), (Svt.Number, 448)), Nop())), host);
            Assert.That(g.GetVar(1), Is.EqualTo(7)); // condition took the true branch
            Assert.That(host.SectorToggles, Is.EqualTo(new[] { (320, 448) }));
        }

        [Test]
        public void WrittenUiStarts_MapToBookImageAndPlaque()
        {
            // op0 = num, op1 = pc; START_WRITTEN_UI is hardwired to PLAQUE (script.c:2098/2104/2574).
            var host = new StubHost { Resolved = new object() };
            RunOn(File(
                Cond(Sct.True, Act(Sat.WrittenUiStartBook, (Svt.Number, 1010), Obj(Sfo.Triggerer)), Nop()),
                Cond(Sct.True, Act(Sat.WrittenUiStartImage, (Svt.Number, 300), Obj(Sfo.Triggerer)), Nop()),
                Cond(Sct.True, Act(Sat.StartWrittenUi, (Svt.Number, 1002), Obj(Sfo.Triggerer)), Nop())), host);
            Assert.That(host.Writtens, Is.EqualTo(new System.Collections.Generic.List<(object, int, int)>
            {
                (host.Resolved, 0, 1010), // Book
                (host.Resolved, 4, 300),  // Image — num IS the interface art
                (host.Resolved, 6, 1002), // Plaque
            }));
        }

        [Test]
        public void SetWrittenStart_UsesObjThenValueOrder()
        {
            // Reversed operand order vs the starts: op0 = obj, op1 = start (script.c:2344).
            var host = new StubHost { Resolved = new object() };
            RunOn(File(Cond(Sct.True,
                Act(Sat.SetWrittenStart, Obj(Sfo.Triggerer), (Svt.Number, 1050)), Nop())), host);
            Assert.That(host.WrittenStartObj, Is.SameAs(host.Resolved));
            Assert.That(host.WrittenStartValue, Is.EqualTo(1050));
        }

        [Test]
        public void SetStandpoint_CarriesNightFlagAndExMapEncoding()
        {
            var host = new StubHost { Resolved = new object() };
            RunOn(File(
                Cond(Sct.True, Act(Sat.SetDayStandpoint, Obj(Sfo.Triggerer),
                    (Svt.Number, 10), (Svt.Number, 20)), Nop()),
                Cond(Sct.True, Act(Sat.SetNightStandpointEx, Obj(Sfo.Triggerer),
                    (Svt.Number, 30), (Svt.Number, 40), (Svt.Number, 5024)), Nop()),
                Cond(Sct.True, Act(Sat.SetDayStandpointEx, Obj(Sfo.Triggerer),
                    (Svt.Number, 50), (Svt.Number, 60), (Svt.Number, 4999)), Nop())), host);
            Assert.That(host.Standpoints, Is.EqualTo(new System.Collections.Generic.List<(bool, int, int, int?)>
            {
                (false, 10, 20, null),  // plain day variant leaves the map untouched
                (true, 30, 40, 25),
                (false, 50, 60, 0),  // EX: map = operand − 4999 (the MapList key encoding, script.c:2802)
            }));
        }

        [Test]
        public void Random_WritesValueInRange()
        {
            var (g, _) = RunOn(File(Cond(Sct.True,
                Act(Sat.Random, (Svt.Number, 5), (Svt.Number, 9), (Svt.GlVar, 0)), Nop())), new StubHost());
            Assert.That(g.GetVar(0), Is.InRange(5, 9));
        }

        [Test]
        public void CritterFollow_CallsHost()
        {
            var host = new StubHost { Resolved = new object() };
            RunOn(File(Cond(Sct.True, Act(Sat.CritterFollow, Obj(Sfo.Triggerer)), Nop())), host);
            Assert.That(host.FollowCalls, Is.EqualTo(1));
        }

        [Test]
        public void CritterFollow_PreservesExplicitImmediateLeaderOperand()
        {
            object follower = new object(), leader = new object();
            var host = new StubHost
            {
                ResolveByOperand = (type, _) => new[] { type == (int)Sfo.Triggerer ? follower : leader },
            };
            RunOn(File(Cond(Sct.True, Act(Sat.CritterFollow, Obj(Sfo.Triggerer), Obj(Sfo.Attachee)), Nop())), host);
            Assert.AreSame(follower, host.Followed);
            Assert.AreSame(leader, host.FollowLeader);
            Assert.AreEqual(1, host.FollowCalls);
        }

        [Test]
        public void FollowingConditionComparesFirstObjectsOfBothOperands()
        {
            object follower = new object(), leader = new object();
            var host = new StubHost
            {
                FollowingResult = true,
                ResolveByOperand = (type, _) => type == (int)Sfo.AnyFollower
                    ? new[] { follower, new object() } : new[] { leader },
            };
            var (globals, _) = RunOn(File(Cond(Sct.ObjFollowingPc,
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)), Nop(),
                Obj(Sfo.AnyFollower), Obj(Sfo.Attachee))), host);
            Assert.AreEqual(1, globals.GetVar(0));
            Assert.AreSame(follower, host.FollowQueryActor);
            Assert.AreSame(leader, host.FollowQueryLeader);
        }

        [Test]
        public void Damage_PassesAmountAndTypeToHost()
        {
            var host = new StubHost { Resolved = new object() };
            RunOn(File(Cond(Sct.True,
                Act(Sat.Damage, Obj(Sfo.Triggerer), (Svt.Number, 12), (Svt.Number, 3)), Nop())), host);
            Assert.That(host.DamageAmount, Is.EqualTo(12));
            Assert.That(host.DamageType, Is.EqualTo(3));
        }

        // Script 29017 (the hopbot) sends everyone in the vicinity against its attachee.
        [Test]
        public void Attack_SendsEverybodyTheFocusNames()
        {
            object first = new(), second = new(), enemy = new();
            var host = new StubHost
            {
                ResolveByOperand = (type, _) => type == (int)Sfo.EveryoneInVicinity ? new[] { first, second } : new[] { enemy },
            };
            RunOn(File(Cond(Sct.True, Act(Sat.Attack, Obj(Sfo.EveryoneInVicinity), Obj(Sfo.Attachee)), Nop())), host);
            Assert.That(host.Attackers, Is.EqualTo(new[] { first, second }));
            Assert.That(host.AttackTarget, Is.SameAs(enemy));
        }

        [Test]
        public void Damage_CarriesTheTriggererAsAttacker()
        {
            // Scripted damage acts on the TRIGGERER's behalf — a lethal hit credits them the kill
            // (the "trap the player set off pays XP" attribution; see IScriptHost.Damage).
            var host = new StubHost { Resolved = new object() };
            var ctx = new ScriptContext { Triggerer = new object() };
            new ScriptVm(host).Execute(File(Cond(Sct.True,
                Act(Sat.Damage, Focus, (Svt.Number, 12), (Svt.Number, 0)), Nop())), ctx);
            Assert.That(host.DamageAttacker, Is.SameAs(ctx.Triggerer));
        }

        [Test]
        public void CastSpell_PassesSpellIdToHost()
        {
            var host = new StubHost { Resolved = new object() };
            RunOn(File(Cond(Sct.True,
                Act(Sat.CastSpell, Obj(Sfo.Triggerer), (Svt.Number, 7), Obj(Sfo.Attachee)), Nop())), host);
            Assert.That(host.CastSpellNum, Is.EqualTo(7));
        }

        [TestCase(15, 1)]
        [TestCase(16, 0)]
        [TestCase(-1, 0)]
        public void Dialog_OnlyPcTriggerersFlushAndOpen(int type, int expected)
        {
            var host = new StubHost { Resolved = new object(), TypeOf = _ => type };
            int flushes = 0;
            var context = new ScriptContext
            {
                Triggerer = type < 0 ? null : new object(),
                FlushLocals = () => flushes++,
            };
            var file = File(Cond(Sct.True, Act(Sat.Dialog, (Svt.Number, 0)), Nop()));
            Assert.IsFalse(new ScriptVm(host).Execute(file, context));
            Assert.That(host.DialogCalls, Is.EqualTo(expected));
            Assert.That(flushes, Is.EqualTo(expected));
        }

        [TestCase(false, 0)]
        [TestCase(true, 2)]
        public void FloatLine_RequiresNearbyListenerAndVisitsTheFullSet(bool nearby, int expected)
        {
            var host = new StubHost
            {
                ResolvedSet = new object[] { "first", "second" },
                Nearby = nearby,
            };
            var file = File(Cond(Sct.True, Act(Sat.FloatLine, (Svt.Number, 5), Focus), Nop()));
            new ScriptVm(host).Execute(file, new ScriptContext { ScriptNum = 1234 });
            Assert.AreEqual(expected, host.FloatCalls);
        }

        [Test]
        public void TemporaryCallsStartFromHeaderAndLeaveCallerLocalsIntact()
        {
            var sub = File(
                Cond(Sct.LocalFlag, Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Counter, 3)), Nop(), (Svt.Number, 3)),
                Cond(Sct.True, Act(Sat.SetLocalFlag, (Svt.Number, 4)), Nop()));
            sub.HeaderFlags = 8;
            sub.Counters[3] = 201;
            var host = new StubHost { ScriptResult = sub, Resolved = new object() };
            var (globals, caller) = RunOn(File(Cond(Sct.True,
                Act(Sat.CallScript, (Svt.Number, 42), (Svt.Number, 0), Obj(Sfo.Triggerer), Obj(Sfo.Attachee)), Nop())), host);
            Assert.AreEqual(201, globals.GetVar(0));
            Assert.AreEqual(0u, caller.LocalFlags);
            Assert.AreEqual(8u, sub.HeaderFlags);
        }

        [Test]
        public void FreshNpc_IsNotJilted_SoTheDialogChainFallsThrough()
        {
            // Virgil's script 1324 shape: a chain of "special state → special dialog" checks ending in the
            // unconditional first-meeting Dialog(1). An NPC without the jilted flag MUST evaluate false
            // (fall through) — defaulting it true hijacked the chain (Virgil offered to rejoin on first talk).
            var host = new StubHost { Resolved = new object() }; // not following, not jilted
            var file = File(
                Cond(Sct.ObjFollowingPc, Act(Sat.Goto, (Svt.Number, 3)), Nop(), ((Svt)Sfo.Attachee, 0)),
                Cond(Sct.ObjJilted, Act(Sat.Goto, (Svt.Number, 5)), Nop(), ((Svt)Sfo.Attachee, 0)),
                Cond(Sct.True, Act(Sat.Dialog, (Svt.Number, 1)), Nop()),                       // first meeting
                Cond(Sct.True, Act(Sat.Dialog, (Svt.Number, 385)), Nop()),  // follower menu (goto 3)
                Cond(Sct.True, Act(Sat.ReturnAndSkipDefault), Nop()),
                Cond(Sct.True, Act(Sat.Dialog, (Svt.Number, 538)), Nop())); // jilted rejoin (goto 5)
            new ScriptVm(host).Execute(file, new ScriptContext { ScriptNum = 1324, Triggerer = "PC" });
            Assert.That(host.DialogLine, Is.EqualTo(1), "a fresh NPC must open the first-meeting dialog");
        }

        [TestCase(Sat.CastFreeSpell, true, false)]
        [TestCase(Sat.ActionCastUnresistableSpell, false, true)]
        [TestCase(Sat.ActionCastFreeUnresistableSpell, true, true)]
        public void ScriptCastVariants_KeepResourceAndResistanceBypassesSeparate(Sat action, bool free, bool unresistable)
        {
            object actor = new object();
            var host = new StubHost { Resolved = actor };
            RunOn(File(Cond(Sct.True, Act(action, Obj(Sfo.Attachee), (Svt.Number, 55), Obj(Sfo.Triggerer)), Nop())), host);
            Assert.AreEqual(55, host.CastSpellNum);
            Assert.AreSame(actor, host.CastSource);
            Assert.AreEqual(free, host.CastWasFree);
            Assert.AreEqual(unresistable, host.CastWasUnresistable);
        }

        [TestCase(Sat.CastSpellOn)]
        [TestCase(Sat.CastUnresistableSpell)]
        public void AnonymousScriptCast_DoesNotBorrowTheAttacheeAsItsCaster(Sat action)
        {
            object target = new object();
            var host = new StubHost { Resolved = target };
            new ScriptVm(host).Execute(File(Cond(Sct.True,
                Act(action, (Svt.Number, 216), Obj(Sfo.Triggerer)), Nop())),
                new ScriptContext { Attachee = new object() });
            Assert.AreEqual(216, host.CastSpellNum);
            Assert.IsNull(host.CastSource);
            Assert.AreSame(target, host.CastTarget);
            Assert.AreEqual(action == Sat.CastUnresistableSpell, host.CastWasUnresistable);
        }

        [TestCase(Sct.ObjHasBless)]
        [TestCase(Sct.ObjHasCurse)]
        [TestCase(Sct.ObjHasReputation)]
        [TestCase(Sct.WaitingForLeader)]
        [TestCase(Sct.ObjJilted)]
        [TestCase(Sct.ObjHasSurrendered)]
        [TestCase(Sct.Prowling)]
        [TestCase(Sct.Identified)]
        [TestCase(Sct.ObjIsInfluencedBySpell)]
        [TestCase(Sct.ObjHasBadAssociates)]
        [TestCase(Sct.ObjHasMaxFollowers)]
        [TestCase(Sct.ObjIsBusted)]
        public void StateQueries_RespectAnyEveryAndEmptyFocusSets(Sct condition)
        {
            object matching = new object(), other = new object();
            var host = new StubHost { ConditionMatch = matching, ConditionId = 412 };
            var scenarios = new (Sfo focus, object[] objects, bool expected)[]
            {
                (Sfo.AnyoneInParty, new[] { other, matching }, true),
                (Sfo.EveryoneInParty, new[] { other, matching }, false),
                (Sfo.EveryoneInParty, new[] { matching }, true),
                (Sfo.AnyoneInParty, new[] { other }, false),
                (Sfo.AnyoneInParty, System.Array.Empty<object>(), false),
                (Sfo.EveryoneInParty, System.Array.Empty<object>(), false),
            };
            foreach (var scenario in scenarios)
            {
                host.ResolvedSet = scenario.objects;
                host.ConditionQueries.Clear();
                var (globals, _) = RunOn(File(
                    Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 9), (Svt.Number, 412)), Nop()),
                    Cond(condition,
                        Act(Sat.AssignNum, (Svt.GlVar, 10), (Svt.Number, 1)),
                        Act(Sat.AssignNum, (Svt.GlVar, 10), (Svt.Number, 0)),
                        Obj(scenario.focus), (Svt.GlVar, 9))), host);

                Assert.That(globals.GetVar(10), Is.EqualTo(scenario.expected ? 1 : 0),
                    $"{condition}, {scenario.focus}, {scenario.objects.Length} objects");
                Assert.That(host.ConditionQueries.Count, Is.EqualTo(scenario.objects.Length));
                foreach (var query in host.ConditionQueries)
                {
                    Assert.That(query.condition, Is.EqualTo(condition), "dispatch must call the matching host query");
                    if (condition == Sct.ObjHasBless || condition == Sct.ObjHasCurse || condition == Sct.ObjHasReputation ||
                        condition == Sct.ObjIsInfluencedBySpell)
                        Assert.That(query.id, Is.EqualTo(412), "op1 is a resolved value, not the variable index");
                }
            }
        }

        [TestCase(Sct.ObjIsPolymorphed, 0x20000u)]
        [TestCase(Sct.ObjIsShrunk, 0x80000u)]
        [TestCase(Sct.ObjHasBodySpell, 0x4u)]
        [TestCase(Sct.ObjHasBodySpell, 0x8u)]
        [TestCase(Sct.ObjHasBodySpell, 0x10u)]
        [TestCase(Sct.ObjHasBodySpell, 0x20u)]
        [TestCase(Sct.ObjIsInvisible, 0x1u)]
        [TestCase(Sct.ObjHasMirrorImage, 0x40000u)]
        public void SpellFlags_UseNativeBits_AndAnyEveryNonemptySemantics(Sct condition, uint bit)
        {
            object matching = new object(), other = new object();
            var host = new StubHost { ConditionMatch = matching, SpellFlagBits = bit };
            var scenarios = new (Sfo focus, object[] objects, bool expected)[]
            {
                (Sfo.AnyoneInParty, new[] { other, matching }, true),
                (Sfo.EveryoneInParty, new[] { other, matching }, false),
                (Sfo.EveryoneInParty, new[] { matching }, true),
                (Sfo.AnyoneInParty, System.Array.Empty<object>(), false),
                (Sfo.EveryoneInParty, System.Array.Empty<object>(), false),
            };
            foreach (var scenario in scenarios)
            {
                host.ResolvedSet = scenario.objects;
                var (globals, _) = RunOn(File(Cond(condition,
                    Act(Sat.AssignNum, (Svt.GlVar, 10), (Svt.Number, 1)), Nop(), Obj(scenario.focus))), host);
                Assert.AreEqual(scenario.expected ? 1 : 0, globals.GetVar(10));
            }
            host.SpellFlagBits = 0x40; // Detecting Magic is neither a body spell nor any tested state.
            host.ResolvedSet = new[] { matching };
            var (absent, _) = RunOn(File(Cond(condition,
                Act(Sat.AssignNum, (Svt.GlVar, 10), (Svt.Number, 1)), Nop(), Obj(Sfo.Attachee))), host);
            Assert.AreEqual(0, absent.GetVar(10));
        }

        [TestCase(73, true)]
        [TestCase(74, false)]
        public void RumorQuelled_UsesValueInOperandZero_WithoutAFocusObject(int rumor, bool expected)
        {
            // Unlike RumorKnown, this condition has no PC operand. An empty focus set must not prevent it.
            var host = new StubHost { QuelledRumor = 73, ResolvedSet = System.Array.Empty<object>() };
            var (globals, _) = RunOn(File(
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 7), (Svt.Number, rumor)), Nop()),
                Cond(Sct.RumorQuelled,
                    Act(Sat.AssignNum, (Svt.GlVar, 10), (Svt.Number, 1)),
                    Act(Sat.AssignNum, (Svt.GlVar, 10), (Svt.Number, 0)),
                    (Svt.GlVar, 7), (Svt.Number, 999))), host);

            Assert.That(host.LastQuelledRumorQuery, Is.EqualTo(rumor));
            Assert.That(globals.GetVar(10), Is.EqualTo(expected ? 1 : 0));
        }

        [Test]
        public void MonsterType_Wielding_Rumor_UseTheHost()
        {
            // The formerly assumed-TRUE conditions now consult the host — verify each routes THEN vs ELSE.
            var host = new StubHost { Resolved = new object(), MonsterSpecie = 7, WieldingName = 42, KnownRumor = 3 };

            var (g1, _) = RunOn(File(Cond(Sct.ObjIsMonsterOfType,
                Act(Sat.SetGlobalFlag, (Svt.Number, 1)), Nop(), Obj(Sfo.Attachee), (Svt.Number, 7))), host);
            Assert.That(g1.GetFlag(1), Is.EqualTo(1), "matching species → THEN");

            var (g2, _) = RunOn(File(Cond(Sct.ObjIsMonsterOfType,
                Act(Sat.SetGlobalFlag, (Svt.Number, 2)), Nop(), Obj(Sfo.Attachee), (Svt.Number, 9))), host);
            Assert.That(g2.GetFlag(2), Is.EqualTo(0), "wrong species → ELSE");

            var (g3, _) = RunOn(File(Cond(Sct.ObjIsWieldingItem,
                Act(Sat.SetGlobalFlag, (Svt.Number, 3)), Nop(), Obj(Sfo.Attachee), (Svt.Number, 42))), host);
            Assert.That(g3.GetFlag(3), Is.EqualTo(1), "wielding named item → THEN");

            var (g4, _) = RunOn(File(Cond(Sct.RumorKnown,
                Act(Sat.SetGlobalFlag, (Svt.Number, 4)), Nop(), Obj(Sfo.Triggerer), (Svt.Number, 3))), host);
            Assert.That(g4.GetFlag(4), Is.EqualTo(1), "known rumor → THEN");
        }

        [Test]
        public void CanSeeAndOpen_UseTheHost_ForTwoObjectChecks()
        {
            var host = new StubHost { Resolved = new object(), CanSee = false, CanOpen = true };
            var (g1, _) = RunOn(File(Cond(Sct.ObjCanSeeObj,
                Act(Sat.SetGlobalFlag, (Svt.Number, 1)), Nop(), Obj(Sfo.Attachee), Obj(Sfo.Triggerer))), host);
            Assert.That(g1.GetFlag(1), Is.EqualTo(0), "can't see → ELSE");

            var (g2, _) = RunOn(File(Cond(Sct.CanOpenPortal,
                Act(Sat.SetGlobalFlag, (Svt.Number, 2)), Nop(), Obj(Sfo.Triggerer), Obj(Sfo.Attachee), (Svt.Number, 0))), host);
            Assert.That(g2.GetFlag(2), Is.EqualTo(1), "can open portal → THEN");
        }

        [Test]
        public void MetPcBefore_And_Daytime_UseTheHost()
        {
            var host = new StubHost { Resolved = new object(), MetPc = true, Daytime = false };
            var file = File(
                Cond(Sct.ObjMetPcBefore, Act(Sat.Dialog, (Svt.Number, 235)), Nop(), ((Svt)Sfo.Attachee, 0)),
                Cond(Sct.True, Act(Sat.Dialog, (Svt.Number, 1)), Nop()));
            new ScriptVm(host).Execute(file, new ScriptContext { ScriptNum = 1, Triggerer = "PC" });
            Assert.That(host.DialogLine, Is.EqualTo(235), "met-before must route to the repeat greeting");

            var vm = new ScriptVm(host);
            var g = new ScriptContext();
            var day = File(Cond(Sct.Daytime, Act(Sat.SetGlobalFlag, (Svt.Number, 5)), Nop()));
            vm.Execute(day, g);
            Assert.That(vm.Globals.GetFlag(5), Is.EqualTo(0), "night per the host clock → flag untouched");
        }

        [Test]
        public void Dialog_PassesStartLine_ScriptNum_AndScriptLine()
        {
            // Engine SAT_DIALOG: op0 = the .dlg line to open at; the running script's number + entry line ride
            // along so the ended conversation can resume the script (dialog_ui_execute_script).
            var host = new StubHost { Resolved = new object() };
            var file = File(
                Cond(Sct.True, Act(Sat.Goto, (Svt.Number, 1)), Nop()),           // line 0 → goto 1
                Cond(Sct.True, Act(Sat.Dialog, (Svt.Number, 90)), Nop()));       // line 1 → open dialog at 90
            var ctx = new ScriptContext { ScriptNum = 1848, Triggerer = "PC" };
            new ScriptVm(host).Execute(file, ctx);
            Assert.That(host.DialogLine, Is.EqualTo(90));
            Assert.That(host.DialogScriptNum, Is.EqualTo(1848));
            Assert.That(host.DialogScriptLine, Is.EqualTo(1)); // the entry the SAT_DIALOG sat on
        }

        [Test]
        public void WorldActions_MarkMap_Rumors_AndCallScriptEx()
        {
            var host = new StubHost { Resolved = new object() };
            // MARK_MAP_LOCATION: op0 = area, op1 = pc obj.
            RunOn(File(Cond(Sct.True, Act(Sat.MarkMapLocation, (Svt.Number, 320), Obj(Sfo.Triggerer)), Nop())), host);
            Assert.That(host.MarkedArea, Is.EqualTo(320));

            RunOn(File(Cond(Sct.True, Act(Sat.SetRumor, (Svt.Number, 5), Obj(Sfo.Triggerer)), Nop())), host);
            Assert.That(host.SetRumorId, Is.EqualTo(5));

            RunOn(File(Cond(Sct.True, Act(Sat.QuellRumor, (Svt.Number, 7), Obj(Sfo.Triggerer)), Nop())), host);
            Assert.That(host.QuelledRumor, Is.EqualTo(7));

            RunOn(File(Cond(Sct.True, Act(Sat.UnfogTownmap, (Svt.Number, 4)), Nop())), host);
            Assert.That(host.UnfoggedMap, Is.EqualTo(4));

            // CALL_SCRIPT_EX: op0 = attachee, op1 = SAP, op2 = line, op3 = triggerer.
            host.Resolved = new object();
            RunOn(File(Cond(Sct.True, Act(Sat.CallScriptEx,
                Obj(Sfo.Attachee), (Svt.Number, 9), (Svt.Number, 14), Obj(Sfo.Triggerer)), Nop())), host);
            Assert.That(host.CallExSap, Is.EqualTo(9));
            Assert.That(host.CallExLine, Is.EqualTo(14));
            Assert.That(host.CallExAttachee, Is.Not.Null);
        }

        [Test]
        public void LoopFor_RunsBodyOncePerSetElement()
        {
            var host = new StubHost { ResolvedSet = new[] { new object(), new object(), new object() } };
            var (g, _) = RunOn(File(
                Cond(Sct.True, Act(Sat.LoopFor, Obj(Sfo.EveryFollower)), Nop()),
                Cond(Sct.True, Act(Sat.Add, (Svt.GlVar, 0), (Svt.GlVar, 0), (Svt.Number, 1)), Nop()),
                Cond(Sct.True, Act(Sat.LoopEnd), Nop())), host);
            Assert.That(g.GetVar(0), Is.EqualTo(3)); // body ran once per element
        }

        [Test]
        public void LoopFor_EmptySetSkipsBody()
        {
            var host = new StubHost { ResolvedSet = System.Array.Empty<object>() };
            var (g, _) = RunOn(File(
                Cond(Sct.True, Act(Sat.LoopFor, Obj(Sfo.EveryFollower)), Nop()),
                Cond(Sct.True, Act(Sat.Add, (Svt.GlVar, 0), (Svt.GlVar, 0), (Svt.Number, 1)), Nop()),
                Cond(Sct.True, Act(Sat.LoopEnd), Nop())), host);
            Assert.That(g.GetVar(0), Is.EqualTo(0)); // empty set → body skipped
        }

        [Test]
        public void CallScript_RunsSubScript()
        {
            var sub = File(Cond(Sct.True, Act(Sat.SetGlobalFlag, (Svt.Number, 5)), Nop()));
            var host = new StubHost { ScriptResult = sub, Resolved = new object() };
            var (g, _) = RunOn(File(Cond(Sct.True,
                Act(Sat.CallScript, (Svt.Number, 42), (Svt.Number, 0), Obj(Sfo.Triggerer), Obj(Sfo.Attachee)), Nop())), host);
            Assert.That(g.GetFlag(5), Is.Not.EqualTo(0)); // the sub-script set global flag 5
        }

        // ── teleport host call ──

        [TestCase(Sfo.Triggerer)]
        [TestCase(Sfo.Attachee)]
        [TestCase(Sfo.Player)]
        public void Teleport_ResolvesObjectAndConvertsMapKey(Sfo focus)
        {
            var actor = new object();
            var host = new StubHost
            {
                ResolveByOperand = (type, index) => type == (int)focus && index == 7 ? new[] { actor } : null,
            };
            RunOn(File(Cond(Sct.True,
                Act(Sat.Teleport, Obj(focus, 7), (Svt.Number, 5011), (Svt.Number, 104), (Svt.Number, 92)),
                Nop())), host);
            Assert.That(host.Calls, Is.EqualTo(1));
            Assert.That(host.TeleportTarget, Is.SameAs(actor));
            Assert.That(host.Map, Is.EqualTo(12)); // 5011 − 4999
            Assert.That(host.X, Is.EqualTo(104));
            Assert.That(host.Y, Is.EqualTo(92));
        }

        // ── control flow ──

        [Test]
        public void Goto_SkipsInterveningEntries()
        {
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.Goto, (Svt.Number, 2)), Nop()),
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)), Nop()), // skipped
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)), Nop())));
            Assert.That(g.GetVar(0), Is.EqualTo(2));
        }

        [Test]
        public void Returns_DriveRunDefault()
        {
            Assert.That(Run(File(Cond(Sct.True, Act(Sat.ReturnAndRunDefault), Nop()))).runDefault, Is.True);
            Assert.That(Run(File(Cond(Sct.True, Act(Sat.ReturnAndSkipDefault), Nop()))).runDefault, Is.False);
            Assert.That(Run(File(Cond(Sct.True, Nop(), Nop()))).runDefault, Is.False); // ran off the end
        }

        [Test]
        public void EmptyOrNullFile_RunsDefault()
        {
            var vm = new ScriptVm(new StubHost());
            Assert.That(vm.Execute(null, new ScriptContext()), Is.True);
            Assert.That(vm.Execute(new ScriptFile(), new ScriptContext()), Is.True);
        }

        // ── Phase 2: object opcodes (portals/levers) ──

        [Test]
        public void ToggleOpenClosed_TogglesResolvedObject()
        {
            var host = new StubHost { Resolved = "GATE" };
            new ScriptVm(host).Execute(File(Cond(Sct.True, Act(Sat.ToggleOpenClosed, Focus), Nop())), new ScriptContext());
            Assert.That(host.ToggleCalls, Is.EqualTo(1));
            Assert.That(host.Toggled, Is.EqualTo("GATE"));
        }

        [Test]
        public void SetLockState_SetsLockedFromValue()
        {
            var locked = new StubHost { Resolved = "DOOR" };
            new ScriptVm(locked).Execute(File(Cond(Sct.True, Act(Sat.SetLockState, Focus, (Svt.Number, 1)), Nop())), new ScriptContext());
            Assert.That(locked.LockCalls, Is.EqualTo(1));
            Assert.That(locked.LockTarget, Is.EqualTo("DOOR"));
            Assert.That(locked.LockState, Is.True);

            var unlocked = new StubHost { Resolved = "DOOR" };
            new ScriptVm(unlocked).Execute(File(Cond(Sct.True, Act(Sat.SetLockState, Focus, (Svt.Number, 0)), Nop())), new ScriptContext());
            Assert.That(unlocked.LockState, Is.False);
        }

        [Test]
        public void ObjIsOpen_BranchesOnHostResult()
        {
            var open = new StubHost { Resolved = "P", OpenResult = true };
            var g1 = new ScriptGlobals();
            new ScriptVm(open, g1).Execute(File(Cond(Sct.ObjIsOpen,
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)), Focus)), new ScriptContext());
            Assert.That(g1.GetVar(0), Is.EqualTo(1));

            var shut = new StubHost { Resolved = "P", OpenResult = false };
            var g2 = new ScriptGlobals();
            new ScriptVm(shut, g2).Execute(File(Cond(Sct.ObjIsOpen,
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)), Focus)), new ScriptContext());
            Assert.That(g2.GetVar(0), Is.EqualTo(2));
        }

        [Test]
        public void ObjIsDead_BranchesOnHostResult()
        {
            var dead = new StubHost { Resolved = "NPC", DeadResult = true };
            var g = new ScriptGlobals();
            new ScriptVm(dead, g).Execute(File(Cond(Sct.ObjIsDead,
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)), Focus)), new ScriptContext());
            Assert.That(g.GetVar(0), Is.EqualTo(1));
        }

        [Test]
        public void AssignObj_StoresResolvedSourceIntoLocalSlot()
        {
            var host = new StubHost { Resolved = "OBJ" };
            var ctx = new ScriptContext();
            // AssignObj(target = LocalObject[2], source = Attachee → host resolves to "OBJ")
            new ScriptVm(host).Execute(File(Cond(Sct.True, Act(Sat.AssignObj, Obj(Sfo.LocalObject, 2), Obj(Sfo.Attachee)), Nop())), ctx);
            Assert.That(ctx.LocalObjects[2], Is.EqualTo("OBJ"));
        }

        [Test]
        public void GlobalQuestState_SetThenTested()
        {
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.SetQuestGlobalState, (Svt.Number, 5), (Svt.Number, 6)), Nop()),
                Cond(Sct.GlobalQuestState,
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                    (Svt.Number, 5), (Svt.Number, 6))));
            Assert.That(g.GetGlobalQuestState(5), Is.EqualTo(6));
            Assert.That(g.GetVar(0), Is.EqualTo(1)); // quest 5 globally botched → action
            Assert.That(g.GetPcQuestState(5), Is.EqualTo(0)); // the PC's own record is untouched
        }

        [Test]
        public void GlobalQuestState_DefaultsToAcceptedAndIgnoresOtherStates()
        {
            // quest_global_state_set stores only COMPLETED (4) and BOTCHED (6); retail has one script that sets 3.
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.SetQuestGlobalState, (Svt.Number, 5), (Svt.Number, 3)), Nop()),
                Cond(Sct.GlobalQuestState,
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                    (Svt.Number, 5), (Svt.Number, 2))));
            Assert.That(g.GetGlobalQuestState(5), Is.EqualTo(2));
            Assert.That(g.GetVar(0), Is.EqualTo(1));
        }

        [Test]
        public void PcQuestOpcodes_ActOnPcsOnly()
        {
            // quest.c checks OBJ_F_TYPE: for an NPC triggerer the set does nothing and the condition reads
            // the GLOBAL state (default ACCEPTED = 2).
            var host = new StubHost { Resolved = "NPC", TypeOf = _ => 16 };
            var (g, _) = RunOn(File(
                Cond(Sct.True, Act(Sat.SetPcQuestState, Obj(Sfo.Triggerer), (Svt.Number, 7), (Svt.Number, 6)), Nop()),
                Cond(Sct.PcQuestState,
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                    Obj(Sfo.Triggerer), (Svt.Number, 7), (Svt.Number, 2))), host);
            Assert.That(g.GetPcQuestState(7), Is.EqualTo(0), "an NPC cannot botch the PC's quest");
            Assert.That(g.GetVar(0), Is.EqualTo(1), "the condition saw the global state");

            // A list focus with no members acts on nobody (script.c:3004): "every follower" of a PC without any.
            host = new StubHost();
            (g, _) = RunOn(File(
                Cond(Sct.True, Act(Sat.SetPcQuestState, Obj(Sfo.EveryFollower), (Svt.Number, 7), (Svt.Number, 6)), Nop()),
                Cond(Sct.PcQuestState,
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                    Obj(Sfo.AnyFollower), (Svt.Number, 7), (Svt.Number, 0))), host);
            Assert.That(g.GetPcQuestState(7), Is.EqualTo(0));
            Assert.That(g.GetVar(0), Is.EqualTo(2), "nobody matched, so the else branch ran");

            host = new StubHost { Resolved = "PC", TypeOf = _ => 15 };
            (g, _) = RunOn(File(
                Cond(Sct.True, Act(Sat.SetPcQuestState, Obj(Sfo.Triggerer), (Svt.Number, 7), (Svt.Number, 6)), Nop())), host);
            Assert.That(g.GetPcQuestState(7), Is.EqualTo(6));
        }

        [Test]
        public void PcQuestState_SetThenTested()
        {
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.SetPcQuestState, Focus, (Svt.Number, 7), (Svt.Number, 2)), Nop()),
                Cond(Sct.PcQuestState,
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 1)),
                    Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.Number, 2)),
                    Focus, (Svt.Number, 7), (Svt.Number, 2))));
            Assert.That(g.GetPcQuestState(7), Is.EqualTo(2));
            Assert.That(g.GetVar(0), Is.EqualTo(1));
        }

        [Test]
        public void PcVar_RoundTripsThroughOperand()
        {
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.PcVar, 7), (Svt.Number, 42)), Nop()),
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 0), (Svt.PcVar, 7)), Nop())));
            Assert.That(g.GetPcVar(7), Is.EqualTo(42));
            Assert.That(g.GetVar(0), Is.EqualTo(42)); // read back through the operand
        }

        [Test]
        public void PcFlag_SetThroughOperand()
        {
            var (_, g, _, _) = Run(File(
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.PcFlag, 40), (Svt.Number, 1)), Nop())));
            Assert.That(g.GetPcFlag(40), Is.EqualTo(1)); // word 1, bit 8
        }

        // ── heartbeat opcodes (self-gating NPCs) ──

        [Test]
        public void ToggleState_TogglesResolvedObjectOff()
        {
            var host = new StubHost { Resolved = "NPC" };
            new ScriptVm(host).Execute(File(Cond(Sct.True, Act(Sat.ToggleState, Obj(Sfo.Attachee)), Nop())), new ScriptContext());
            Assert.That(host.ToggleOffCalls, Is.EqualTo(1));
            Assert.That(host.ToggledOff, Is.EqualTo("NPC"));
        }

        [Test]
        public void Kill_KillsResolvedObject()
        {
            var host = new StubHost { Resolved = "NPC" };
            new ScriptVm(host).Execute(File(Cond(Sct.True, Act(Sat.Kill, Obj(Sfo.Attachee)), Nop())), new ScriptContext());
            Assert.That(host.KillCalls, Is.EqualTo(1));
            Assert.That(host.Killed, Is.EqualTo("NPC"));
        }

        [Test]
        public void RemoveThisScript_SignalsRemovalAndZeroesScriptNum()
        {
            var ctx = new ScriptContext { ScriptNum = 1781 };
            new ScriptVm(new StubHost()).Execute(File(Cond(Sct.True, Act(Sat.RemoveThisScript), Nop())), ctx);
            Assert.That(ctx.RemoveScript, Is.True);
            Assert.That(ctx.ScriptNum, Is.EqualTo(0));
        }

        // The pc_chooses gate: a heartbeat that kills the attachee unless GlobalFlag[N] is set.
        [Test]
        public void HeartbeatGate_KillsWhenFlagUnset()
        {
            var host = new StubHost { Resolved = "TEMPLATE_NPC" };
            var g = new ScriptGlobals();
            // if GlobalFlag[2350]==1 -> ReturnAndSkipDefault else Goto(line 1);  line1: Kill(attachee)
            new ScriptVm(host, g).Execute(File(
                Cond(Sct.Eq, Act(Sat.ReturnAndSkipDefault), Act(Sat.Goto, (Svt.Number, 1)), (Svt.GlFlag, 2350), (Svt.Number, 1)),
                Cond(Sct.True, Act(Sat.Kill, Obj(Sfo.Attachee)), Nop())), new ScriptContext());
            Assert.That(host.KillCalls, Is.EqualTo(1)); // flag unset → killed

            var host2 = new StubHost { Resolved = "TEMPLATE_NPC" };
            var g2 = new ScriptGlobals(); g2.SetFlag(2350, 1);
            new ScriptVm(host2, g2).Execute(File(
                Cond(Sct.Eq, Act(Sat.ReturnAndSkipDefault), Act(Sat.Goto, (Svt.Number, 1)), (Svt.GlFlag, 2350), (Svt.Number, 1)),
                Cond(Sct.True, Act(Sat.Kill, Obj(Sfo.Attachee)), Nop())), new ScriptContext());
            Assert.That(host2.KillCalls, Is.EqualTo(0)); // flag set → not killed
        }

        [Test]
        public void FloatLine_CallsHostWithLineAndResolvedNpc()
        {
            var host = new StubHost { Resolved = "NPC" };
            var ctx = new ScriptContext { ScriptNum = 1234 };
            // op[0] = line (5), op[1] = npc focus
            new ScriptVm(host).Execute(File(Cond(Sct.True, Act(Sat.FloatLine, (Svt.Number, 5), Focus), Nop())), ctx);
            Assert.That(host.FloatCalls, Is.EqualTo(1));
            Assert.That(host.FloatObj, Is.EqualTo("NPC"));
            Assert.That(host.FloatScript, Is.EqualTo(1234));
            Assert.That(host.FloatLineNum, Is.EqualTo(5));
        }

        [Test]
        public void PrintLine_UsesAttachee_AndSkipsWhenScriptNumZero()
        {
            var noNum = new StubHost();
            new ScriptVm(noNum).Execute(File(Cond(Sct.True, Act(Sat.PrintLine, (Svt.Number, 3)), Nop())), new ScriptContext { ScriptNum = 0 });
            Assert.That(noNum.PrintCalls, Is.EqualTo(0)); // engine guards on script->num != 0

            var host = new StubHost();
            new ScriptVm(host).Execute(File(Cond(Sct.True, Act(Sat.PrintLine, (Svt.Number, 3)), Nop())), new ScriptContext { ScriptNum = 99, Attachee = "DOOR" });
            Assert.That(host.PrintCalls, Is.EqualTo(1));
            Assert.That(host.PrintObj, Is.EqualTo("DOOR"));
            Assert.That(host.PrintLineNum, Is.EqualTo(3));
        }

        [Test]
        public void PrintLine_PassesTheMessageKindOfItsSecondOperand()
        {
            // script_print_line (script.c:2968): ui_message.type = the action's second operand.
            var host = new StubHost();
            new ScriptVm(host).Execute(
                File(Cond(Sct.True, Act(Sat.PrintLine, (Svt.Number, 7), (Svt.Number, 6)), Nop())),
                new ScriptContext { ScriptNum = 99, Attachee = "SIGN" });
            Assert.That(host.PrintLineNum, Is.EqualTo(7));
            Assert.That(host.PrintKind, Is.EqualTo(6)); // UI_MSG_TYPE_FEEDBACK
        }

        [Test]
        public void CallScriptInAndAt_ScheduleWithAllOperands()
        {
            // op0=script#, op1=line, op2=triggerer, op3=attachee, op4=seconds (engine script.c:1981).
            var host = new StubHost { Resolved = "OBJ" };
            RunOn(File(Cond(Sct.True,
                Act(Sat.CallScriptIn, (Svt.Number, 1200), (Svt.Number, 3), Obj(Sfo.Triggerer), Obj(Sfo.Attachee), (Svt.Number, 30)),
                Nop())), host);
            Assert.That(host.Scheduled, Has.Count.EqualTo(1));
            Assert.That(host.Scheduled[0], Is.EqualTo((1200, 3, (object)"OBJ", (object)"OBJ", 30, false)));

            RunOn(File(Cond(Sct.True,
                Act(Sat.CallScriptAt, (Svt.Number, 900), (Svt.Number, 0), Obj(Sfo.Triggerer), Obj(Sfo.Attachee), (Svt.Number, 43200)),
                Nop())), host);
            Assert.That(host.Scheduled[1].at, Is.True); // AT = target game second-of-day
            Assert.That(host.Scheduled[1].seconds, Is.EqualTo(43200));
        }

        [Test]
        public void RemoveScriptCall_PassesScriptAndAttachee()
        {
            var host = new StubHost { Resolved = "NPC" };
            RunOn(File(Cond(Sct.True, Act(Sat.RemoveScriptCall, (Svt.Number, 1200), Obj(Sfo.Attachee)), Nop())), host);
            Assert.That(host.RemovedCall, Is.EqualTo((1200, (object)"NPC")));
        }

        [Test]
        public void CreateAndTransferActions_ResolveOperands()
        {
            var host = new StubHost { Resolved = "ANCHOR" };
            RunOn(File(
                Cond(Sct.True, Act(Sat.CreateObject, (Svt.Number, 6001), Obj(Sfo.Attachee)), Nop()),
                Cond(Sct.True, Act(Sat.CreateItem, (Svt.Number, 4001), Obj(Sfo.Attachee)), Nop()),
                Cond(Sct.True, Act(Sat.TransferItem, (Svt.Number, 3077), Obj(Sfo.Triggerer), Obj(Sfo.Attachee)), Nop()),
                Cond(Sct.True, Act(Sat.DestroyItemNamed, (Svt.Number, 3077), Obj(Sfo.Triggerer)), Nop())), host);
            Assert.That(host.Created, Is.EqualTo((6001, (object)"ANCHOR")));
            Assert.That(host.CreatedItem, Is.EqualTo((4001, (object)"ANCHOR")));
            Assert.That(host.Transferred, Is.EqualTo((3077, (object)"ANCHOR", (object)"ANCHOR")));
            Assert.That(host.DestroyedNamed, Is.EqualTo((3077, (object)"ANCHOR")));
        }

        [Test]
        public void SoundAndEyeCandyActions_ResolveOperands()
        {
            var host = new StubHost { Resolved = "NPC" };
            RunOn(File(
                Cond(Sct.True, Act(Sat.PlaySound, (Svt.Number, 3013)), Nop()),
                Cond(Sct.True, Act(Sat.PlaySoundOn, (Svt.Number, 3014), Obj(Sfo.Attachee)), Nop()),
                Cond(Sct.True, Act(Sat.PlaySoundScheme, (Svt.Number, 12), (Svt.Number, 3)), Nop()),
                Cond(Sct.True, Act(Sat.PlaySpellEyeCandy, (Svt.Number, 452), Obj(Sfo.Attachee)), Nop()),
                Cond(Sct.True, Act(Sat.StopSpellEyeCandy, (Svt.Number, 452), Obj(Sfo.Attachee)), Nop()),
                Cond(Sct.True, Act(Sat.PlayScriptEyeCandy, (Svt.Number, 5), Obj(Sfo.Attachee)), Nop()),
                Cond(Sct.True, Act(Sat.StopScriptEyeCandy, (Svt.Number, 5), Obj(Sfo.Attachee)), Nop())), host);
            Assert.That(host.PlayedSound, Is.EqualTo(3013));
            Assert.That(host.PlayedSoundOn, Is.EqualTo((3014, (object)"NPC")));
            Assert.That(host.Scheme, Is.EqualTo((12, 3)));
            Assert.That(host.Fx, Is.EquivalentTo(new[]
            {
                ((object)"NPC", 452, true, true), ((object)"NPC", 452, true, false),
                ((object)"NPC", 5, false, true), ((object)"NPC", 5, false, false),
            }));
        }

        [Test]
        public void ReactionActions_GetAdjustAndFaithfulSetBug()
        {
            var host = new StubHost { Resolved = "NPC", Reaction = 50 };

            // GET_REACTION: op0=npc, op1=pc, op2=dest.
            var (globals, _) = RunOn(File(Cond(Sct.True,
                Act(Sat.GetReaction, Obj(Sfo.Attachee), Obj(Sfo.Triggerer), (Svt.GlVar, 4)), Nop())), host);
            Assert.That(globals.GetVar(4), Is.EqualTo(50));

            // ADJUST_REACTION: op2 = signed delta.
            RunOn(File(Cond(Sct.True,
                Act(Sat.AdjustReaction, Obj(Sfo.Attachee), Obj(Sfo.Triggerer), (Svt.Number, -10)), Nop())), host);
            Assert.That(host.ReactionDeltas, Does.Contain(-10));

            // SET_REACTION carries the retail operand bug (script.c:1729): the target is read as
            // op_type[2] with op_VALUE[1] — here Number over the pc operand's value 7 → target 7,
            // applied as adj(7 − 50) = −43, NOT adj(80 − 50).
            host.ReactionDeltas.Clear();
            RunOn(File(Cond(Sct.True,
                Act(Sat.SetReaction, Obj(Sfo.Attachee), Obj(Sfo.Triggerer, 7), (Svt.Number, 80)), Nop())), host);
            Assert.That(host.ReactionDeltas, Is.EqualTo(new[] { -43 }));
        }

        [Test]
        public void AddRemoveEffect_AppliesToTheWholeFocusSet()
        {
            // op0 = focus SET (expands, e.g. the whole party), op1 = effect.mes num, op2 = cause literal.
            var host = new StubHost { ResolvedSet = new object[] { "A", "B" } };
            RunOn(File(
                Cond(Sct.True, Act(Sat.AddEffect, Obj(Sfo.EveryoneInParty), (Svt.Number, 22), (Svt.Number, 6)), Nop()),
                Cond(Sct.True, Act(Sat.RemoveEffect, Obj(Sfo.EveryoneInParty), (Svt.Number, 22)), Nop())), host);
            Assert.That(host.EffectsAdded, Is.EqualTo(new[] { ((object)"A", 22, 6), ((object)"B", 22, 6) }));
            Assert.That(host.EffectsRemoved, Is.EqualTo(new[] { ((object)"A", 22), ((object)"B", 22) }));
        }

        [Test]
        public void HealPoison_ResolvesValueAndAppliesToEveryFocusObject()
        {
            var host = new StubHost { ResolvedSet = new object[] { "A", "B" } };
            var context = new ScriptContext();
            var vm = new ScriptVm(host);
            vm.Execute(File(
                Cond(Sct.True, Act(Sat.AssignNum, (Svt.GlVar, 7), (Svt.Number, 19)), Nop()),
                Cond(Sct.True, Act(Sat.HealPoison, Obj(Sfo.EveryoneInParty), (Svt.GlVar, 7)), Nop())), context);
            Assert.That(host.PoisonHeals, Is.EqualTo(new[] { ((object)"A", 19), ((object)"B", 19) }));
            host.PoisonHeals.Clear();
            host.ResolvedSet = System.Array.Empty<object>();
            vm.Execute(File(Cond(Sct.True, Act(Sat.HealPoison, Obj(Sfo.EveryoneInParty), (Svt.Number, 5)), Nop())), context);
            Assert.That(host.PoisonHeals, Is.Empty);
        }
    }
}
