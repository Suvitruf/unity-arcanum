using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// World-side dialog consequences the pure <see cref="DialogContextAdapter"/> can't do from character data
    /// alone — combat, quest XP, killing the NPC, recruiting. Implemented by the world
    /// (<c>ArcanumSectorDemo</c>) and handed to the adapter. Pure player/global-state effects (flags, vars,
    /// quests, alignment, fate, reputation, rumors) stay on the adapter; this is only the world-touching set.
    /// </summary>
    public interface IDialogHost
    {
        void RecruitNpc(NpcCharacter npc);  // `jo`
        void RecruitNpc(NpcCharacter npc, bool force) => RecruitNpc(npc);
        FollowResult CheckNpcFollow(NpcCharacter npc, bool ignoreCharismaLimits) => FollowResult.Ok;
        bool IsNpcFollowingPc(NpcCharacter npc) => npc?.Body && npc.Body.IsFollower;
        void DisbandNpc(NpcCharacter npc);  // `lv` — leaves the party
        void KillNpc(NpcCharacter npc);     // `nk`
        void StartCombat(NpcCharacter npc); // `co`
        void GiveQuestXp(int questNum);     // `xp` → critter_give_xp(quest_get_xp(num))

        /// <summary>Where a dialog looks for an item by its name, in the engine's order (dialog.c:1519-1546,
        /// retail 0x4153C3, 0x415430, 0x416010, 0x41611B): on the PC's side the PC, then each direct
        /// follower; on the NPC's side the NPC, then its substitute inventory. Null = the speaker alone.</summary>
        System.Collections.Generic.IEnumerable<WorldObject> DialogItemHolders(NpcCharacter npc, bool pcSide) => null;

        /// <summary>The <c>in</c> effect found its item and the receiver could not take it (no room, too
        /// heavy, a script's veto): it leaves the giver all the same (retail 0x416098, 0x416164).</summary>
        void DialogItemNotTaken(WorldObject item, WorldObject receiver) { }

        /// <summary>The dialog's <c>re</c> effect and the insult ARE <c>reaction_adj</c> (dialog.c:1943,
        /// 3521): the world's gates and consequences apply — nothing for an NPC the PC mind-controls, no
        /// loss for a follower of a PC of extraordinary Charisma, the PC's good / bad reaction effects,
        /// and a displeased follower told to look at its leader again.</summary>
        void AdjustNpcReaction(NpcCharacter npc, int delta)
        {
            if (npc != null) npc.Reaction += delta;
        }

        /// <summary>Synchronizes persistent ownership after a dialog moves an item between inventories.</summary>
        void NotifyItemMoved(WorldObject item, WorldObject holder) { }

        /// <summary>Live dialog transfers use the recipient's veto before mutating either inventory.</summary>
        bool TryTransferItem(WorldObject item, WorldObject from, WorldObject to)
        {
            if (!item || !from || !to) return false;
            from.Inventory?.Remove(item);
            to.EnsureInventory().Add(item);
            item.ParentOid = to.Oid;
            item.InvLocation = -1;
            item.transform.SetParent(to.transform, false);
            NotifyItemMoved(item, to);
            return true;
        }

        /// <summary>Whether the party holds a follower whose prototype has this <c>OBJ_F_NAME</c> index — the
        /// <c>pa</c> gate (engine <c>object_list_followers</c> + name check). False if no party.</summary>
        bool PartyHasMemberNamed(int nameId);

        /// <summary>The PC's current worldmap area (engine <c>area_of_object</c>) — the <c>ia</c> gate.
        /// 0 = <c>AREA_UNKNOWN</c>.</summary>
        int PcAreaId();

        /// <summary>The NPC waits here (dialog <c>wa</c> → engine <c>ai_npc_wait</c>): leaves the party but
        /// remembers its leader, gets <c>ONF_AI_WAIT_HERE</c>.</summary>
        void WaitNpc(NpcCharacter npc);

        /// <summary>The waiting NPC rejoins (dialog <c>uw</c> → engine <c>ai_npc_unwait</c> +
        /// <c>critter_follow</c>): clears wait/jilted and re-follows.</summary>
        void UnwaitNpc(NpcCharacter npc, bool force);

        /// <summary>The NPC follows at wider ranges (engine <c>critter_spread_out</c>).</summary>
        void SpreadOutNpc(NpcCharacter npc)
        {
            if (npc?.Body) npc.Body.NpcFlags |= WorldObject.OnfAiSpreadOut;
        }

        /// <summary>A random NPC line from a gd_npc generic range (engine
        /// <c>dialog_copy_npc_generic_msg</c>), or null when no table is loaded.</summary>
        string NpcGenericLine(NpcCharacter npc, int lo, int hi);

        // ---- Generated dialog + sub-dialogs (see IDialogContext) ----

        /// <summary>The engine's 32 generated-dialog tables, or null when the host has none loaded.</summary>
        bool? PlayerIsMale => null;
        Formats.Dialog.GeneratedDialog GeneratedDialog => null;
        /// <summary>A line of the NPC's <c>SAP_DIALOG_OVERRIDE</c> dialog (engine
        /// <c>dialog_copy_npc_override_msg</c>), gender variant already chosen; null when the NPC has no
        /// override dialog or it lacks that line.</summary>
        Formats.Dialog.SpokenLine NpcOverrideLine(NpcCharacter npc, int line) => null;
        /// <summary>Which engine sub-dialogs have a runtime system behind them.</summary>
        bool SupportsDialogService(Formats.Dialog.DialogService service) => false;
        /// <summary>Move gold from the PC to the NPC (engine <c>item_gold_transfer</c>). False when the
        /// host cannot do it.</summary>
        bool PayNpc(NpcCharacter npc, int amount) => false;
        /// <summary>Engine <c>ai_check_kos(npc, pc) != AI_KOS_NO</c>.</summary>
        bool IsNpcHostileToPc(NpcCharacter npc) => false;
        bool HasNpcSurrendered(NpcCharacter npc) => false;
        bool PcHasBadAssociates() => false;
        string SkillName(int skill) => null;
        /// <summary>What the NPC says telling a rumor (engine <c>rumor_copy_interaction_str</c>).</summary>
        string RumorInteractionText(NpcCharacter npc, int rumor) => null;
        Formats.Quest.QuestLog QuestLog => null;
        string AreaName(int area) => null;
        /// <summary>Compass rotation and distance in leagues from the NPC to an area.</summary>
        bool TryAreaBearing(NpcCharacter npc, int area, out int rotation, out long leagues)
        {
            rotation = 0;
            leagues = 0;
            return false;
        }

        /// <summary>A greeting about one of the PC's reputations (engine <c>reputation_pick</c> +
        /// <c>reputation_copy_greeting</c>), or null when none applies to this NPC.</summary>
        string ReputationGreeting(NpcCharacter npc) => null;
        /// <summary>The PC's background number (<c>OBJ_F_PC_BACKGROUND</c>; 0 = none).</summary>
        int PcBackground => 0;
        /// <summary>Gold carried by the PC's direct followers (engine <c>object_list_followers</c> +
        /// <c>item_gold_get</c>).</summary>
        int FollowerGold() => 0;
        /// <summary>The party pays the NPC: the PC first, then the followers in order (the dialog
        /// <c>$$ -N</c> effect). False when the host cannot do it.</summary>
        bool TakePartyGold(NpcCharacter npc, int amount) => false;
        /// <summary>Engine <c>ai_can_speak(npc, pc, skipBusyChecks) == AI_SPEAK_OK</c>.</summary>
        bool CanNpcSpeak(NpcCharacter npc, bool skipBusyChecks) => true;

        /// <summary>Engine <c>ai_check_use_skill(npc, pc, skill_supplementary_item(npc, skill), skill) ==
        /// AI_USE_SKILL_OK</c>.</summary>
        bool NpcCanUseSkillOnPc(NpcCharacter npc, int skill) => false;
        /// <summary>The NPC walks up and uses a skill on the PC (engine <c>anim_goal_use_skill_on</c>).</summary>
        void NpcUseSkillOnPc(NpcCharacter npc, int skill) { }

        /// <summary>A newspaper's headline (engine <c>written_ui_newspaper_headline</c>); "" when the
        /// paper does not exist.</summary>
        string NewspaperHeadline(int newspaper) => null;
        /// <summary>Create a newspaper item and put it in the PC's inventory (engine
        /// <c>newspaper_create</c> + <c>item_transfer</c>).</summary>
        void GiveNewspaper(int newspaper) { }

        string SpellName(int spell) => null;
        /// <summary>The NPC casts a spell on the PC (engine <c>dialog_use_spell</c>).</summary>
        void NpcCastSpellOnPc(NpcCharacter npc, int spell, bool free) { }
    }
}
