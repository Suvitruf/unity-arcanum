namespace Arcanum.Formats.Dialog
{
    /// <summary>The engine sub-dialogs that need a game system behind them; see
    /// <see cref="IDialogContext.Supports"/>.</summary>
    public enum DialogService
    {
        Training,   // t: — apprentice training
        Rumors,     // r: — buy/hear a rumor
        Directions, // d: — directions to an area
        MarkArea,   // x: — mark an area on the map
        Healing,    // h: — the healing menu
        SkillUse,   // u: — the NPC uses a skill on the PC
        SpellUse,   // z: — the NPC casts a spell on the PC
        Newspapers, // p: — buy a newspaper
        WorldMap,   // l: — open the world map
    }

    /// <summary>
    /// The game-state surface a dialog test/effect needs — implemented by the runtime (over the local player,
    /// the NPC, and shared world flags) and consumed by <see cref="DialogScriptEvaluator"/>. Keeps the pure
    /// dialog parser/evaluator decoupled from the runtime character model. Indices/ids are the raw numbers
    /// from the <c>.dlg</c> codes.
    /// </summary>
    public interface IDialogContext
    {
        // Player stats / progression (engine: stat_level_get / skill).
        int Intelligence { get; }
        int Charisma { get; }
        int Strength => 0;
        int Beauty => 0;
        int Perception { get; }
        int Level { get; }
        int Gold { get; set; }

        /// <summary>Basic / tech skill level by index (engine <c>basic_skill_level</c> / <c>tech_skill_level</c>),
        /// for the <c>sk</c> gate. The <c>.dlg</c> skill value is a basic skill if &lt; BASIC_SKILL_COUNT, else a
        /// tech skill at <c>value − BASIC_SKILL_COUNT</c>.</summary>
        int BasicSkillLevel(int skill);

        int TechSkillLevel(int skill);

        /// <summary>Skill training tier (0 none … 3 master) for the <c>tr</c> gate — combined skill index
        /// like <c>sk</c> (basic if &lt; BASIC_SKILL_COUNT, else tech). Default: untrained.</summary>
        int SkillTraining(int skill) => 0;

        /// <summary>The <c>tr</c> EFFECT — a trainer grants a tier (engine <c>basic_skill_training_set</c>
        /// rules: sequential, min skill level). Default: no-op.</summary>
        void SetSkillTraining(int skill, int tier) { }

        /// <summary>The PC's gender — selects an NPC line's gender variant and gates gender-specific options.</summary>
        bool PcIsMale { get; }

        /// <summary>The player's / speaking NPC's display name, for <c>@pcname@</c>/<c>@npcname@</c> expansion.</summary>
        string PcName { get; }

        string NpcName { get; }

        /// <summary>The PC's race (engine <c>STAT_RACE</c>: human=0, dwarf=1, …) — gates race-specific options.</summary>
        int PcRace { get; }

        // Player story state (engine: script_pc_flag / pc_var / quest_state).
        int PcFlag(int index);
        void SetPcFlag(int index, int value);
        int PcVar(int index);
        void SetPcVar(int index, int value);
        int Quest(int num);
        void SetQuest(int num, int state);

        // Shared world state (engine: script_global_flag / global_var).
        int GlobalFlag(int index);
        void SetGlobalFlag(int index, int value);
        int GlobalVar(int index);
        void SetGlobalVar(int index, int value);

        // Narrative statuses (engine STATs / per-PC sets / global) driven by dialog + scripts.
        int Alignment { get; } // `al` STAT_ALIGNMENT
        void AdjustAlignment(int delta);
        void SetAlignment(int value);
        int StoryState { get; } // `ss` script_story_state (global)
        void SetStoryState(int value);
        bool RumorKnown(int id); // `ru` rumor_known
        void SetRumorKnown(int id);
        bool HasReputation(int id); // `rp` reputation
        void AddReputation(int id);
        void RemoveReputation(int id);
        void MarkAreaKnown(int id); // `mm` area_set_known
        bool HasMetNpc { get; }     // `me` reaction_met_before
        void KillNpc();             // `nk` critter_kill (the speaking NPC)

        // NPC-local state + reaction (engine: script_local_flag/counter, reaction_get/adj).
        int NpcReaction { get; }
        void AdjustReaction(int delta);
        void SetReaction(int value); // for `re` >/< clamp modes
        int LocalFlag(int index);
        void SetLocalFlag(int index, int value);
        int LocalCounter(int index);
        void SetLocalCounter(int index, int value);

        // Inventory (engine: item_find_by_name — the argument is an item NAME index, OBJ_F_NAME,
        // NOT a prototype number). pcSide=true checks the PC, false the NPC.
        bool HasItem(int nameId, bool pcSide);
        void TransferItem(int nameId, bool pcToNpc);

        // Consequences with no return.
        void GiveXp(int questId);
        void GiveFatePoint();
        void StartCombat();

        /// <summary>The speaking NPC joins the party (dialog <c>jo</c> effect).</summary>
        void RecruitNpc();
        void RecruitNpc(bool force) => RecruitNpc();

        /// <summary>Native ai_check_follow result (0 OK, 1 too good, 2 too bad, 3 dislike,
        /// 4 already grouped, 5 capacity, 6 not allowed, 7 low level). Dialog force ignores capacity
        /// during this preliminary check, then supplies force to the follow/unwait action.</summary>
        int CheckNpcFollow(bool ignoreCharismaLimits) => 0;

        /// <summary>True if the speaking NPC currently follows the PC (engine <c>critter_leader_get == pc</c>) —
        /// the <c>fo</c> gate.</summary>
        bool IsNpcFollowingPc { get; }

        /// <summary>Whether a world-map area is known to the PC (engine <c>area_is_known</c>) — the <c>ar</c> gate.</summary>
        bool AreaKnown(int id);

        /// <summary>The speaking NPC leaves the party (dialog <c>lv</c> / <c>critter_disband</c>).</summary>
        void DisbandNpc();

        /// <summary>The PC's magick(+)/tech(−) aptitude (engine <c>STAT_MAGICK_TECH_APTITUDE</c>) — the
        /// <c>ma</c> gate reads it, <c>ta</c> reads its negation. Default: 0 (balanced).</summary>
        int MagickAptitude => 0;

        /// <summary>The PC's trained level in a magick college (engine <c>spell_college_level_get</c>, 0–5) —
        /// the <c>sc</c> gate. Default: 0.</summary>
        int SpellCollegeLevel(int college) => 0;

        /// <summary>Whether the party holds a (non-mind-controlled) follower whose prototype has this
        /// <c>OBJ_F_NAME</c> index (engine <c>object_list_followers</c> scan) — the <c>pa</c> gate.
        /// Default: false.</summary>
        bool PartyHasMemberNamed(int nameId) => false;

        /// <summary>The NPC is jilted — abandoned by the PC (engine <c>ONF_JILTED</c>) — the <c>wt</c> gate.
        /// Default: false (follower-desertion mechanics not modelled yet; see documentation_unity/scripting.md).</summary>
        bool IsNpcJilted => false;

        /// <summary>The NPC was told to wait here (engine <c>ONF_AI_WAIT_HERE</c>) — the <c>wa</c> gate.
        /// Default: false (wait-here orders not modelled yet).</summary>
        bool IsNpcWaiting => false;

        /// <summary>Whether a rumor's associated quest is resolved/quelled (engine global
        /// <c>rumor_qstate_get</c>) — the <c>rq</c> gate. Default: false (rumor-quell tracking not driven yet).</summary>
        bool RumorQuelled(int id) => false;

        /// <summary>The <c>rq</c> EFFECT — quell a rumor's quest (engine <c>rumor_qstate_set</c>; the logbook
        /// then strikes it). Same store the script VM's <c>SAT_QUELL_RUMOR</c> writes. Default: no-op.</summary>
        void SetRumorQuelled(int id) { }

        /// <summary>The <c>or</c> EFFECT — set the speaking NPC's origin (engine <c>OBJ_F_NPC_ORIGIN</c>;
        /// guard protection + reputation filters read it). Default: no-op.</summary>
        void SetNpcOrigin(int origin) { }

        /// <summary>The PC's current worldmap area for the <c>ia</c> gate (engine <c>area_of_object</c>:
        /// the current map's MapList <c>Area:</c>, with a townmap-gated nearest-area fallback on the
        /// overland). 0 = <c>AREA_UNKNOWN</c>. Default: unknown.</summary>
        int PcArea => 0;

        /// <summary>The <c>wa</c> EFFECT — order the speaking NPC to wait here (engine <c>ai_npc_wait</c>:
        /// disband but remember the leader, set <c>ONF_AI_WAIT_HERE</c>). Default: no-op.</summary>
        void NpcWaitHere() { }

        /// <summary>The <c>uw</c> EFFECT — the waiting NPC rejoins (engine <c>ai_npc_unwait</c> →
        /// <c>critter_follow</c>: clear wait + jilted, re-follow). Default: no-op.</summary>
        void NpcUnwait(bool force) { }

        /// <summary>The <c>sc</c> EFFECT — formation: stay close (engine <c>critter_stay_close</c>, clears
        /// <c>ONF_AI_SPREAD_OUT</c>). Default: no-op.</summary>
        void NpcStayClose() { }

        /// <summary>The <c>so</c> EFFECT — formation: spread out (engine <c>critter_spread_out</c>, sets
        /// <c>ONF_AI_SPREAD_OUT</c>; the follow AI widens its ranges). Default: no-op.</summary>
        void NpcSpreadOut() { }

        /// <summary>The <c>np</c> EFFECT — queue a newspaper (engine <c>newspaper_enqueue</c>; priority ⇒
        /// tomorrow's issue). Default: no-op.</summary>
        void EnqueueNewspaper(int num, bool priority) { }

        /// <summary>A random NPC line from a generic range of the gd_npc tables (engine
        /// <c>dialog_copy_npc_generic_msg</c> — refusals 6200–6399, order-ok 2100–2199, …). Null ⇒ table
        /// not loaded; the caller falls back to a literal. Default: none.</summary>
        SpokenLine GeneratedNpcLine(int lo, int hi) => null;

        /// <summary>A random PC line from a generic range of the gd_pc tables (engine
        /// <c>dialog_copy_pc_generic_msg</c> — e.g. the 600–699 "continue" option). Default: none.</summary>
        string GeneratedPcLine(int lo, int hi) => null;

        // ---- Generated dialog + sub-dialogs (dialog.c sub_416C10 / sub_414810 / sub_419260) ----
        // The members below feed the option tokens and the engine-generated sub-dialogs. A null generated
        // line means "tables not loaded": the conversation drops the option that needed it. An NPC line from
        // the tables has no recording; one from the NPC's override dialog may have.

        /// <summary>A random PC line from the NPC's social-class block (engine
        /// <c>dialog_copy_pc_class_specific_msg</c> — 1000 thanks, 2000 rumor request, 3000 insult).</summary>
        string GeneratedPcClassLine(int num) => null;
        /// <summary>A random NPC line from its social-class block (engine
        /// <c>dialog_copy_npc_class_specific_msg</c>), the override dialog included.</summary>
        SpokenLine GeneratedNpcClassLine(int num) => null;
        /// <summary>A random NPC line addressed to the PC's race (engine
        /// <c>dialog_copy_npc_race_specific_msg</c>), the override dialog included.</summary>
        SpokenLine GeneratedNpcRaceLine(int num) => null;
        /// <summary>The NPC's remark on the current story state (engine <c>dialog_copy_npc_story_msg</c>).</summary>
        SpokenLine GeneratedNpcStoryLine() => null;

        /// <summary>Engine <c>critter_is_dumb</c> on the PC (INT ≤ 4 or an idiot background): option IQ gates
        /// then see an intelligence of 1.</summary>
        bool PcIsDumb => Intelligence <= 4;
        /// <summary>The speaking NPC's social class (<c>OBJ_F_NPC_SOCIAL_CLASS</c>; 2 = wizard).</summary>
        int NpcSocialClass => 0;
        bool NpcIsDead => false;
        /// <summary>Engine <c>ai_surrendered</c> — a surrendered NPC only says its fleeing line.</summary>
        bool NpcHasSurrendered => false;
        /// <summary>Engine <c>ai_check_kos(npc, pc) != AI_KOS_NO</c>: the NPC has turned hostile, so the next
        /// exchange is its race-specific insult and the dialog ends.</summary>
        bool NpcIsHostile => false;
        /// <summary>Engine <c>critter_has_bad_associates</c> on the PC (a summoned follower in tow).</summary>
        bool PcHasBadAssociates => false;
        /// <summary>The PC's <c>OBJ_F_SPELL_FLAGS</c> (<c>OSF_*</c>) — the greeting reacts to invisibility,
        /// elemental bodies, polymorph and shrink.</summary>
        uint PcSpellFlags => 0;
        /// <summary>The armour type in the PC's current art id (<c>TIG_ART_ARMOR_TYPE_*</c>: 0 underwear,
        /// 7 barbarian); −1 = unknown.</summary>
        int PcArmorType => -1;
        /// <summary>A reputation greeting (engine <c>reputation_pick</c> + <c>reputation_copy_greeting</c>),
        /// or null/empty when the NPC has nothing to say about the PC's reputations.</summary>
        string ReputationGreeting() => null;

        /// <summary>A price adjusted for the NPC's reaction (engine <c>sub_4C1150</c>). Default: unchanged.</summary>
        int AdjustPrice(int amount) => amount;
        /// <summary>Move gold from the PC to the NPC (engine <c>item_gold_transfer</c>). Default: the PC
        /// simply loses it.</summary>
        void PayNpc(int amount) => Gold -= amount;
        /// <summary>Gold carried by the PC and their direct followers together — what the <c>$$</c> test
        /// compares (dialog.c 0x415335: <c>item_gold_get</c> over <c>object_list_followers</c>). Default:
        /// the PC's own gold.</summary>
        int PartyGold => Gold;
        /// <summary>The <c>$$ -N</c> effect: the party hands N gold to the NPC — the PC first, then the
        /// followers in order (dialog.c 0x415CC6). Default: the PC simply loses it.</summary>
        void TakePartyGold(int amount) => Gold -= amount;
        /// <summary>Engine <c>ai_can_speak(npc, pc, false) == AI_SPEAK_OK</c>, re-checked on every option
        /// pick (<c>sub_413130</c>): an NPC that was silenced mid-conversation ends it without a word.</summary>
        bool NpcCanSpeak => true;

        /// <summary>Whether a dialog service has a runtime system behind it. An option whose service is not
        /// supported is dropped, exactly like an option the engine itself filters out.</summary>
        bool Supports(DialogService service) => false;

        /// <summary>Display name of a skill (combined index: basic if &lt; 12, else tech) — engine
        /// <c>basic_skill_name</c> / <c>tech_skill_name</c>.</summary>
        string SkillName(int skill) => null;
        /// <summary>Whether the PC could receive apprentice training in a skill right now (the engine tries
        /// <c>*_skill_training_set(APPRENTICE)</c> and rolls it back).</summary>
        bool CanTrainApprentice(int skill) => false;

        /// <summary>What the NPC says when telling a rumor (engine <c>rumor_copy_interaction_str</c>).</summary>
        string RumorInteractionText(int rumor) => null;

        /// <summary>The dialog line a quest redirects to for its current state (engine
        /// <c>quest_dialog_line</c>), or −1.</summary>
        int QuestDialogLine(int quest) => -1;

        /// <summary>Display name of a world-map area (engine <c>area_get_name</c>).</summary>
        string AreaName(int area) => null;
        /// <summary>Compass rotation (0–7, engine <c>location_rot</c>) and distance in leagues
        /// (<c>location_dist / 3168</c>) from the NPC to an area. False when the area is unknown to the
        /// data.</summary>
        bool TryAreaBearing(int area, out int rotation, out long leagues)
        {
            rotation = 0;
            leagues = 0;
            return false;
        }

        /// <summary>The NPC's trained level in a magick college (engine <c>spell_college_level_get</c>).</summary>
        int NpcSpellCollegeLevel(int college) => 0;
        string SpellName(int spell) => null;
        /// <summary>What the NPC charges for casting a spell (engine <c>spell_money</c>).</summary>
        int SpellPrice(int spell) => 100;
        /// <summary>The NPC casts a spell on the PC (engine <c>dialog_use_spell</c>); free of cost for an
        /// NPC that is not in a party.</summary>
        void NpcCastSpellOnPc(int spell) { }
        /// <summary>Engine <c>ai_check_use_skill(npc, pc, skill_supplementary_item(npc, skill), skill) ==
        /// AI_USE_SKILL_OK</c>.</summary>
        bool NpcCanUseSkillOnPc(int skill) => false;
        /// <summary>What the NPC charges for using a skill (engine <c>*_skill_money</c>).</summary>
        int SkillPrice(int skill) => 0;
        /// <summary>The NPC uses a skill on the PC (engine <c>anim_goal_use_skill_on</c>).</summary>
        void NpcUseSkillOnPc(int skill) { }

        /// <summary>The newspaper in a queue slot (engine <c>newspaper_get</c>: 0–3 older issues, 4 =
        /// today's), or −1.</summary>
        int Newspaper(int slot) => -1;
        string NewspaperHeadline(int newspaper) => null;
        /// <summary>Create the newspaper item and hand it to the PC (engine <c>newspaper_create</c> +
        /// <c>item_transfer</c>).</summary>
        void GiveNewspaper(int newspaper) { }
    }
}
