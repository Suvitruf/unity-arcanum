using Arcanum.Formats.Dialog;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// Bridges a live conversation to game state: implements the pure-dialog <see cref="IDialogContext"/>
    /// over the local <see cref="PlayerCharacter"/>, the <see cref="NpcCharacter"/> being talked to, and the
    /// shared <see cref="GameState"/>. So a <c>.dlg</c> test/effect reads and mutates the real character.
    /// Capabilities we don't model yet (combat start, XP tables, item transfer by proto) are stubbed and
    /// logged — the conversation still flows.
    /// </summary>
    public sealed class DialogContextAdapter : IDialogContext
    {
        private readonly PlayerCharacter _pc;
        private readonly NpcCharacter _npc;
        private readonly GameState _game;
        private readonly WorldObject _speaker;
        private readonly IDialogHost _host; // world-side consequences (combat / xp / kill / recruit)
        private readonly GeneratedDialogText _generated; // gd_*.mes canned lines for e:/y:/n:… tokens

        public DialogContextAdapter(PlayerCharacter pc, NpcCharacter npc, GameState game, IDialogHost host = null,
            GeneratedDialogText generated = null, WorldObject speaker = null)
        {
            _pc = pc;
            _npc = npc;
            _speaker = speaker ? speaker : npc?.Body;
            _game = game;
            _host = host;
            _generated = generated;
        }

        // Magick(+)/tech(−) aptitude for the `ma`/`ta` gates (STAT_MAGICK_TECH_APTITUDE).
        public int MagickAptitude => _pc?.MagickAptitude ?? 0;

        /// <summary>The PC's trained level in a college for the <c>sc</c> gate — the highest spell level known
        /// in that college (engine <c>spell_college_level_get</c>; learning is sequential, so the top known
        /// level is the college rank).</summary>
        public int SpellCollegeLevel(int college)
            => Advancement.SpellCollegeLevel(_pc, (Magick.MagickCollege)college);

        /// <summary>The <c>pa</c> gate — the world knows the party roster and each member's prototype name.</summary>
        public bool PartyHasMemberNamed(int nameId) => _host?.PartyHasMemberNamed(nameId) ?? false;

        /// <summary>The <c>rq</c> gate — a rumor's quest is quelled (global <c>rumor_qstate</c>, in GameState;
        /// set by <c>SAT_QUELL_RUMOR</c> / the dialog <c>rq</c> effect).</summary>
        public bool RumorQuelled(int id) => _game != null && _game.RumorQuelled(id);

        /// <summary>The <c>rq</c> effect — same store the script VM's <c>SAT_QUELL_RUMOR</c> writes.</summary>
        public void SetRumorQuelled(int id) => _game?.SetRumorQuelled(id);

        /// <summary>The <c>or</c> effect — re-home the speaking NPC (OBJ_F_NPC_ORIGIN; AiKos guard
        /// protection + reputation origin filters read it).</summary>
        public void SetNpcOrigin(int origin)
        {
            if (_npc?.Body) _npc.Body.Origin = origin;
        }

        /// <summary>The <c>ia</c> gate — engine <c>area_of_object</c>, computed by the world (MapList
        /// <c>Area:</c> + the overland townmap fallback).</summary>
        public int PcArea => _host?.PcAreaId() ?? 0;

        // The wa/wt gates read the NPC's live ONF flags (engine OBJ_F_NPC_FLAGS).
        public bool IsNpcWaiting => _npc?.Body && (_npc.Body.NpcFlags & World.WorldObject.OnfAiWaitHere) != 0;
        public bool IsNpcJilted => _npc?.Body && (_npc.Body.NpcFlags & World.WorldObject.OnfJilted) != 0;

        // Follower orders — wait/unwait go through the host (party membership changes); the formation
        // flag is pure NPC state (critter_stay_close / critter_spread_out).
        public void NpcWaitHere() => _host?.WaitNpc(_npc);
        public void NpcUnwait(bool force) => _host?.UnwaitNpc(_npc, force);

        public void NpcStayClose()
        {
            if (_npc?.Body) _npc.Body.NpcFlags &= ~World.WorldObject.OnfAiSpreadOut;
        }

        public void NpcSpreadOut() => _host?.SpreadOutNpc(_npc);

        /// <summary>The <c>np</c> effect — engine <c>newspaper_enqueue</c> into the global queue.</summary>
        public void EnqueueNewspaper(int num, bool priority) => _game?.Newspapers.Enqueue(num, priority);

        // ---- Generated dialog (dialog.c dialog_copy_*_msg) ----

        private const int StatGender = 26, StatRace = 27; // STAT_GENDER / STAT_RACE (stat.h)
        private const int LowIntelligence = 4;            // LOW_INTELLIGENCE

        private bool NpcIsMale
        {
            get
            {
                WorldObject body = _speaker;
                if (!body) return true;
                // STAT_GENDER base stat when the object carries stats (GENDER_MALE = 1); otherwise the
                // critter art's gender bit.
                if (body.StatBase != null && body.StatBase.Length > StatGender) return body.StatBase[StatGender] == 1;
                return ((body.ArtId >> 27) & 1) == 1;
            }
        }

        private int NpcRace
        {
            get
            {
                WorldObject body = _speaker;
                return body && body.StatBase != null && body.StatBase.Length > StatRace ? body.StatBase[StatRace] : 0;
            }
        }

        private bool NpcIsDumb => _npc != null && _npc.Stats.Effective(Stat.Intelligence) <= LowIntelligence;

        private DialogSpeakers Speakers => new DialogSpeakers(PcIsMale, NpcIsMale, PcIsDumb, NpcIsDumb,
            NpcSocialClass, PcRace, NpcRace);

        private static string NullIfEmpty(string text) => string.IsNullOrEmpty(text) ? null : text;

        // Only generated table entries substitute names. Override records are already final, including blanks.
        private SpokenLine FromTable(string text) => DialogText.Expand(NullIfEmpty(text), this);

        /// <summary>NPC generic lines (gd_npc tables — service acknowledgements, directions, refusals), the
        /// NPC's override dialog first.</summary>
        public SpokenLine GeneratedNpcLine(int lo, int hi)
        {
            GeneratedDialog gd = _host?.GeneratedDialog;
            if (gd == null) return _host?.NpcGenericLine(_npc, lo, hi);
            return _host.NpcOverrideLine(_npc, GeneratedDialog.GenericOverrideLine(lo))
                   ?? FromTable(gd.NpcGeneric(Speakers, lo, hi));
        }

        /// <summary>PC generic lines (the token texts, "[continue]", "Forget it." …).</summary>
        public string GeneratedPcLine(int lo, int hi)
        {
            GeneratedDialog gd = _host?.GeneratedDialog;
            return gd != null ? NullIfEmpty(gd.PcGeneric(Speakers, lo, hi)) : _generated?.ForRange(lo, hi);
        }

        public string GeneratedPcClassLine(int num)
            => NullIfEmpty(_host?.GeneratedDialog?.PcClassSpecific(Speakers, num));

        public SpokenLine GeneratedNpcClassLine(int num)
        {
            GeneratedDialog gd = _host?.GeneratedDialog;
            if (gd == null) return null;
            return _host.NpcOverrideLine(_npc, GeneratedDialog.ClassOverrideLine(num))
                   ?? FromTable(gd.NpcClassSpecific(Speakers, num));
        }

        public SpokenLine GeneratedNpcRaceLine(int num)
        {
            GeneratedDialog gd = _host?.GeneratedDialog;
            if (gd == null) return null;
            return _host.NpcOverrideLine(_npc, GeneratedDialog.RaceOverrideLine(num))
                   ?? FromTable(gd.NpcRaceSpecific(Speakers, num));
        }

        public SpokenLine GeneratedNpcStoryLine()
        {
            GeneratedDialog gd = _host?.GeneratedDialog;
            if (gd == null) return null;
            return _host.NpcOverrideLine(_npc, GeneratedDialog.StoryOverrideLine(StoryState))
                   ?? FromTable(gd.NpcStory(Speakers, StoryState));
        }

        // ---- Sub-dialog services (dialog.c sub_414810 handlers) ----

        // background.h: the three backgrounds critter_is_dumb treats as dumb whatever the INT.
        private const int BackgroundIdiotSavant = 55, BackgroundFrankensteinMonster = 74,
            BackgroundBrideOfFrankenstein = 75;

        /// <summary>Engine <c>critter_is_dumb</c> (0x45FC00): effective INT ≤ 4, or one of the idiot
        /// backgrounds (PC only — an NPC has no background).</summary>
        public bool PcIsDumb
        {
            get
            {
                if (Intelligence <= LowIntelligence) return true;
                int background = _host?.PcBackground ?? 0;
                return background == BackgroundIdiotSavant || background == BackgroundFrankensteinMonster
                    || background == BackgroundBrideOfFrankenstein;
            }
        }

        public string ReputationGreeting() => _host?.ReputationGreeting(_npc);
        public bool NpcCanSpeak => _host == null || _host.CanNpcSpeak(_npc, false);
        public int PartyGold => Gold + (_host?.FollowerGold() ?? 0);

        public void TakePartyGold(int amount)
        {
            if (_host == null || !_host.TakePartyGold(_npc, amount)) Gold -= amount;
        }
        public int NpcSocialClass => _npc?.Body ? _npc.Body.SocialClass : 0;
        public bool NpcIsDead => _npc?.Body && _npc.Body.IsDead;
        public bool NpcHasSurrendered => _host != null && _host.HasNpcSurrendered(_npc);
        public bool NpcIsHostile => _host != null && _host.IsNpcHostileToPc(_npc);
        public bool PcHasBadAssociates => _host != null && _host.PcHasBadAssociates();
        public uint PcSpellFlags => _pc?.Body ? _pc.Body.SpellFlags : 0;
        public int PcArmorType => _pc?.Body ? Formats.Art.CritterArtResolver.ArmorOf(_pc.Body.ArtId) : -1;

        public bool Supports(DialogService service) => _host != null && _host.SupportsDialogService(service);

        /// <summary>Engine <c>sub_4C1150</c> — the same reaction scaling barter prices use.</summary>
        public int AdjustPrice(int amount) => BarterPricing.ApplyReaction(amount, NpcReaction);

        public void PayNpc(int amount)
        {
            if (_host == null || !_host.PayNpc(_npc, amount)) Gold -= amount;
        }

        public string SkillName(int skill) => _host?.SkillName(skill);

        public bool CanTrainApprentice(int skill) => _pc != null
            && (skill < CritterSkills.BasicCount
                ? Advancement.CanSetTraining(_pc, (BasicSkill)skill, Character.SkillTraining.Apprentice)
                : Advancement.CanSetTraining(_pc, (TechSkill)(skill - CritterSkills.BasicCount), Character.SkillTraining.Apprentice));

        public string RumorInteractionText(int rumor) => _host?.RumorInteractionText(_npc, rumor);

        /// <summary>Engine <c>quest_dialog_line</c> (quest.c:307): the dumb bank for INT ≤ 4, the
        /// bad-reaction bank below reaction 20, else the normal one — indexed by the quest's state.</summary>
        public int QuestDialogLine(int quest)
        {
            Formats.Quest.QuestLog log = _host?.QuestLog;
            if (log == null) return -1;
            Formats.Quest.DialogBank bank = Intelligence <= LowIntelligence ? Formats.Quest.DialogBank.Dumb
                : NpcReaction < 20 ? Formats.Quest.DialogBank.BadReaction
                : Formats.Quest.DialogBank.Normal;
            return log.DialogEntry(quest, (Formats.Quest.QuestState)Quest(quest), bank);
        }

        public string AreaName(int area) => _host?.AreaName(area);

        public bool TryAreaBearing(int area, out int rotation, out long leagues)
        {
            rotation = 0;
            leagues = 0;
            return _host != null && _host.TryAreaBearing(_npc, area, out rotation, out leagues);
        }

        public int NpcSpellCollegeLevel(int college)
            => Advancement.SpellCollegeLevel(_npc, (Magick.MagickCollege)college);

        public string SpellName(int spell) => _host?.SpellName(spell);

        public int Newspaper(int slot) => _game != null ? _game.Newspapers.Get(slot) : -1;
        public string NewspaperHeadline(int newspaper) => _host?.NewspaperHeadline(newspaper);
        public void GiveNewspaper(int newspaper) => _host?.GiveNewspaper(newspaper);

        public bool NpcCanUseSkillOnPc(int skill) => _host != null && _host.NpcCanUseSkillOnPc(_npc, skill);

        /// <summary>Engine <c>basic_skill_money</c> / <c>tech_skill_money</c> (0x4C62D0 / 0x4C69E0) on the
        /// NPC's own skill: <c>(training + 1) × (level + 2)</c>.</summary>
        public int SkillPrice(int skill)
        {
            if (_npc == null || skill < 0 || skill >= CritterSkills.BasicCount + CritterSkills.TechCount) return 0;
            return ((int)SkillActions.Training(_npc, skill) + 1) * (SkillActions.Level(_npc, skill) + 2);
        }

        public void NpcUseSkillOnPc(int skill) => _host?.NpcUseSkillOnPc(_npc, skill);

        // dialog_use_spell: the cast is free unless the NPC belongs to a party.
        public void NpcCastSpellOnPc(int spell) => _host?.NpcCastSpellOnPc(_npc, spell, !IsNpcFollowingPc);

        public int Intelligence => _pc?.Stats.Effective(Stat.Intelligence) ?? 0;
        public int Strength => _pc?.Stats.Effective(Stat.Strength) ?? 0;
        public int Beauty => _pc?.Stats.Effective(Stat.Beauty) ?? 0;
        public int Charisma => _pc?.Stats.Effective(Stat.Charisma) ?? 0;
        public int Perception => _pc?.Stats.Effective(Stat.Perception) ?? 0;
        public int Level => _pc?.Level ?? 1;

        public int Gold
        {
            get => _pc?.Gold ?? 0;
            set
            {
                if (_pc != null) _pc.Gold = value;
            }
        }

        // The `ps` / `ha` / `sk` gates compare effective skill LEVELS (0–20; engine basic_skill_level =
        // 4×points, stat-capped) — shipped .dlg thresholds are written in that scale, not points. An index
        // outside the tables is level 0 and training 0, as in every engine skill function (0x4C5EB0,
        // 0x4C6826): two shipped trainers ask `tr41` — a typo for `tr4 1` — and must not break on it.
        public int BasicSkillLevel(int skill) => _pc != null && IsBasicSkill(skill)
            ? Advancement.SkillLevel(_pc, (BasicSkill)skill) : 0;
        public int TechSkillLevel(int skill) => _pc != null && IsTechSkill(skill)
            ? Advancement.SkillLevel(_pc, (TechSkill)skill) : 0;

        public int SkillTraining(int skill) => _pc == null ? 0
            : IsBasicSkill(skill) ? (int)_pc.Skills.BasicTraining((BasicSkill)skill)
            : IsTechSkill(skill - CritterSkills.BasicCount)
                ? (int)_pc.Skills.TechTraining((TechSkill)(skill - CritterSkills.BasicCount))
                : 0;

        private static bool IsBasicSkill(int skill) => skill >= 0 && skill < CritterSkills.BasicCount;
        private static bool IsTechSkill(int skill) => skill >= 0 && skill < CritterSkills.TechCount;

        public void SetSkillTraining(int skill, int tier)
        {
            if (_pc == null) return;
            if (IsBasicSkill(skill))
                Advancement.TrySetTraining(_pc, (BasicSkill)skill, (SkillTraining)tier);
            else if (IsTechSkill(skill - CritterSkills.BasicCount))
                Advancement.TrySetTraining(_pc, (TechSkill)(skill - CritterSkills.BasicCount), (SkillTraining)tier);
        }

        // Polymorph can replace the art while the character's gender stays the same.
        public bool PcIsMale => _host?.PlayerIsMale ?? (_pc?.Body && ((_pc.Body.ArtId >> 27) & 1) == 1);

        public string PcName => _pc?.Body?.DisplayName ?? "You";
        public string NpcName => _speaker ? _speaker.DisplayName : "";

        // Race can't be recovered from the art-id (many races share one body type), so it's stored on the
        // critter; the chargen UI sets it. The dialog `ra` gate reads it here.
        public int PcRace => (int)(_pc?.Race ?? Race.Human);

        public int PcFlag(int index) => _pc?.Story.Flag(index) ?? 0;
        public void SetPcFlag(int index, int value) => _pc?.Story.SetFlag(index, value);
        public int PcVar(int index) => _pc?.Story.Var(index) ?? 0;
        public void SetPcVar(int index, int value) => _pc?.Story.SetVar(index, value);
        public int Quest(int num) => _pc?.Story.Quest(num) ?? 0;
        // quest_state_set(pc, num, state, npc): the dialog partner is the NPC whose reaction changes.
        public void SetQuest(int num, int state) => _pc?.Story.SetQuest(num, state, _npc);

        public int GlobalFlag(int index) => _game?.GlobalFlag(index) ?? 0;
        public void SetGlobalFlag(int index, int value) => _game?.SetGlobalFlag(index, value);
        public int GlobalVar(int index) => _game?.GlobalVar(index) ?? 0;
        public void SetGlobalVar(int index, int value) => _game?.SetGlobalVar(index, value);

        // Effective reaction = stored (dialog-driven) + the PC's reputation adjustment (reaction_get).
        public int NpcReaction => ReputationRules.EffectiveReaction(_npc, _pc);

        // The dialog's `re` opcode (dialog.c:1933): every form of it is a reaction_adj, which has no
        // bounds — "+N" / "-N" by the amount ...
        public void AdjustReaction(int delta)
        {
            if (_npc == null) return;
            if (_host != null) _host.AdjustNpcReaction(_npc, delta);
            else _npc.Reaction += delta;
        }

        public int LocalFlag(int index) => _npc?.LocalFlag(index) ?? 0;
        public void SetLocalFlag(int index, int value) => _npc?.SetLocalFlag(index, value);
        public int LocalCounter(int index) => _npc?.LocalCounter(index) ?? 0;
        public void SetLocalCounter(int index, int value) => _npc?.SetLocalCounter(index, value);

        // Inventory: the dialog `in`/`ni` argument is an item NAME index (OBJ_F_NAME — engine
        // item_find_by_name), NOT a prototype number: Fahrkus's "in -5697" hands over the item NAMED
        // 5697 (Arbalah's Sacred Artifact, proto 15085). WorldObject.NameIndex already resolves
        // instance-name-else-proto-name at spawn.
        public bool HasItem(int nameId, bool pcSide) => FindItem(nameId, pcSide, out _);

        // item_find_by_name over the holders of one side: the PC and its direct followers, or the NPC
        // and the store it sells from. The test and the effect look in the same places.
        private WorldObject FindItem(int nameId, bool pcSide, out WorldObject holder)
        {
            WorldObject own = pcSide ? _pc?.Body : _npc?.Body;
            System.Collections.Generic.IEnumerable<WorldObject> holders = _host?.DialogItemHolders(_npc, pcSide);
            foreach (WorldObject candidate in holders ?? new[] { own })
            {
                if (!candidate || candidate.Inventory == null) continue;
                foreach (WorldObject item in candidate.Inventory)
                {
                    if (!item || item.NameIndex != nameId) continue;
                    holder = candidate;
                    return item;
                }
            }

            holder = null;
            return null;
        }

        public void TransferItem(int nameId, bool pcToNpc)
        {
            WorldObject to = pcToNpc ? _npc?.Body : _pc?.Body;
            WorldObject found = FindItem(nameId, pcToNpc, out WorldObject from);
            if (!to) return;
            if (found)
            {
                if (_host != null)
                {
                    if (!_host.TryTransferItem(found, from, to)) _host.DialogItemNotTaken(found, to);
                    return;
                }

                from.Inventory.Remove(found);
                to.EnsureInventory().Add(found);
                found.ParentOid = to.Oid;
                found.InvLocation = -1;
                found.transform.SetParent(to.transform, false);
            }
        }

        // Narrative statuses — pure player/global state; the engine keeps these as STATs / per-PC sets.
        // stat_level_get(pc, STAT_ALIGNMENT): the base figure through the PC's effects (a background's
        // `alignment -200, alignment max -200`; ∓50 of three others), within −1000…1000.
        public int Alignment
        {
            get
            {
                if (_pc == null) return 0;
                int alignment = _pc.Effects.Adjust("alignment", _pc.Story.Alignment);
                return alignment < -1000 ? -1000 : alignment > 1000 ? 1000 : alignment;
            }
        }

        public void AdjustAlignment(int delta)
        {
            if (_pc != null) _pc.Story.Alignment += delta;
        }

        public void SetAlignment(int value)
        {
            if (_pc != null) _pc.Story.Alignment = value;
        }

        public int StoryState => _game?.StoryState ?? 0;
        public void SetStoryState(int value) => _game?.SetStoryState(value);
        public bool RumorKnown(int id) => _pc != null && _pc.Story.RumorKnown(id);
        public void SetRumorKnown(int id) => _pc?.Story.SetRumorKnown(id);
        public bool HasReputation(int id) => _pc != null && _pc.Story.HasReputation(id);
        public void AddReputation(int id) => _pc?.Story.AddReputation(id);
        public void RemoveReputation(int id) => _pc?.Story.RemoveReputation(id);
        public void MarkAreaKnown(int id) => _pc?.Story.MarkAreaKnown(id);
        public bool HasMetNpc => _npc != null && _npc.Met;

        // ... and ">N", "<N" and plain "N" by `N − reaction_get`: it is the reaction as the NPC shows
        // it, reputations and all, that comes to stand at N.
        public void SetReaction(int value)
        {
            AdjustReaction(value - NpcReaction);
        }

        // World-side consequences — delegated to the host (the world), which has the systems.
        public void GiveXp(int questId) => _host?.GiveQuestXp(questId);
        public void StartCombat() => _host?.StartCombat(_npc);
        public void KillNpc() => _host?.KillNpc(_npc);
        public void RecruitNpc() => _host?.RecruitNpc(_npc);
        public void RecruitNpc(bool force) => _host?.RecruitNpc(_npc, force);
        public int CheckNpcFollow(bool ignoreCharismaLimits) => (int)(_host?.CheckNpcFollow(_npc, ignoreCharismaLimits) ?? FollowResult.Ok);
        public void DisbandNpc() => _host?.DisbandNpc(_npc);
        public bool IsNpcFollowingPc => _host != null ? _host.IsNpcFollowingPc(_npc)
            : _npc?.Body && _pc?.Body && (_npc.Body.LeaderOid == _pc.Body.Oid
                || (string.IsNullOrEmpty(_npc.Body.LeaderOid) && _npc.Body.IsFollower));
        public bool AreaKnown(int id) => _pc?.Story.AreaKnown(id) ?? false;

        public void GiveFatePoint()
        {
            if (_pc != null && _pc.Story.FatePoints < 100) _pc.Story.FatePoints++; // the stat's limit (stat.c:100)
        }
    }
}
