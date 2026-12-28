namespace Arcanum.Script
{
    /// <summary>
    /// The side-effecting operations a running script can perform on the game world. The VM
    /// (<see cref="ScriptVm"/>) owns pure dispatch/flow + the value/flag/var opcodes; anything that touches the
    /// world (teleport, focus-object resolution, portal/lock state, …) goes through this interface, implemented
    /// by the world host (<c>ArcanumSectorDemo</c>). See documentation_unity/scripting.md.
    /// </summary>
    public interface IScriptHost
    {
        /// <summary>Teleport the object selected by operand zero (engine <c>SAT_TELEPORT</c>). <paramref
        /// name="mapId"/> is the 1-based MapList id (already converted from the script's 5000+ key).</summary>
        void Teleport(object obj, int mapId, int x, int y);

        /// <summary>Resolves an object-typed operand (an <c>Sfo</c> focus type + index) to the game object(s) it
        /// refers to — triggerer/attachee/extra/player and the vicinity sets. Empty array if none.</summary>
        object[] ResolveFocus(int sfoType, int sfoValue, ScriptContext ctx);

        /// <summary>Open↔close a portal/door (engine <c>SAT_TOGGLE_OPEN_CLOSED</c>); no-op for non-portals.</summary>
        void TogglePortal(object obj);

        /// <summary>Set a portal's locked state (engine <c>SAT_SET_LOCK_STATE</c>).</summary>
        void SetLocked(object obj, bool locked);

        /// <summary>Whether a portal/container is currently open (engine <c>SCT_OBJ_IS_OPEN</c>).</summary>
        bool IsOpen(object obj);

        /// <summary>Whether a critter object is dead (engine <c>SCT_OBJ_IS_DEAD</c>).</summary>
        bool IsDead(object obj);

        /// <summary>Grant/remove a reputation on a PC (engine <c>SAT_ADD_REPUTATION</c> /
        /// <c>SAT_REMOVE_REPUTATION</c> → reputation_add/remove). Default: no-op.</summary>
        void AddReputation(object obj, int reputation) { }

        void RemoveReputation(object obj, int reputation) { }

        /// <summary>Grant/remove a blessing or curse on a PC (engine <c>SAT_ADD_BLESSING</c> /
        /// <c>SAT_REMOVE_BLESSING</c> / <c>SAT_ADD_CURSE</c> / <c>SAT_REMOVE_CURSE</c> →
        /// bless_add/remove, curse_add/remove). Default: no-op.</summary>
        void AddBlessing(object obj, int bless) { }

        void RemoveBlessing(object obj, int bless) { }

        void AddCurse(object obj, int curse) { }

        void RemoveCurse(object obj, int curse) { }

        /// <summary>Award quest XP by XP level (engine <c>SAT_GIVE_QUEST_XP</c> →
        /// <c>critter_give_xp(quest_get_xp(level))</c>). Default: no-op.</summary>
        void GiveQuestXp(object obj, int xpLevel) { }

        /// <summary>An object's engine type (<c>SAT_GET_OBJECT_TYPE</c> → <c>OBJ_F_TYPE</c>; PC = 15).
        /// −1 for null/unknown. Default: −1.</summary>
        int GetObjectType(object obj) => -1;

        /// <summary>An object's global tile (<c>SAT_GET_LOCATION</c> → <c>OBJ_F_LOCATION</c>). Default: (0,0).</summary>
        (int x, int y) GetLocation(object obj) => (0, 0);

        /// <summary>Give a critter a scripted move goal to a global tile (<c>SAT_ACTION_WALK_TO</c> /
        /// <c>SAT_ACTION_RUN_TO</c> → anim_goal_walk/run_near_tile). <paramref name="run"/> distinguishes the two.
        /// Default: no-op.</summary>
        void ActionMoveTo(object obj, int x, int y, bool run) { }

        /// <summary>Ask an NPC to wait for its retained leader (SAT_ACTION_WAIT_FOR_LEADER).</summary>
        void ActionWaitForLeader(object obj) { }

        /// <summary>Approach a target and invoke a skill using an optional owned item
        /// (SAT_ACTION_USE_ITEM / anim_goal_use_item_on_obj_with_skill).</summary>
        void ActionUseItem(object source, object item, object target, int skill, int modifier) { }

        /// <summary>Attempt Pick Pocket against a critter holding at least 100 coins.</summary>
        void ActionStealCoins(object thief, object victim) { }

        /// <summary>Open the schematic book for a PC or a crafter controlled by its PC leader.</summary>
        void StartSchematicUi(object crafter) { }
        bool ItemsAreBeingRewielded() => false;

        /// <summary>Tile distance between two objects (<c>SAT_DISTANCE_BETWEEN</c> → object_dist). Default: 0.</summary>
        int DistanceBetween(object a, object b) => 0;

        /// <summary>Float a line of the script's <c>.dlg</c> over an object (engine <c>SAT_FLOAT_LINE</c>):
        /// load dialog <paramref name="scriptNum"/>, line <paramref name="lineNum"/>, show it over <paramref name="obj"/>.</summary>
        void FloatLine(object obj, int scriptNum, int lineNum);

        /// <summary>FLOAT_LINE takes its listener from the triggerer's vicinity.</summary>
        bool HasNearbyPlayer(object triggerer);

        /// <summary>Show a line of the script's <c>.dlg</c> as a message (engine <c>SAT_PRINT_LINE</c>): load dialog
        /// <paramref name="scriptNum"/>, line <paramref name="lineNum"/>, attributed to <paramref name="obj"/> (the attachee).
        /// <paramref name="messageKind"/> is the action's second operand — the engine's
        /// <c>UI_MSG_TYPE_*</c> the message is sent as (script.c:2968).</summary>
        void PrintLine(object obj, int scriptNum, int lineNum, int messageKind);

        /// <summary>Toggle an object's <c>OF_OFF</c> state (engine <c>SAT_TOGGLE_STATE</c>) — off objects are
        /// inactive and not drawn.</summary>
        void ToggleOff(object obj);

        /// <summary>Kill a critter (engine <c>SAT_KILL</c> → <c>critter_kill</c>).</summary>
        void Kill(object obj);

        /// <summary>A critter's gold (engine <c>SCT_HAS_GOLD</c> → <c>item_gold_get</c>).</summary>
        int GetGold(object obj);

        /// <summary>Object is switched off — the <c>OF_OFF</c> flag (engine <c>SCT_OBJ_IS_SWITCHED_OFF</c>).</summary>
        bool IsSwitchedOff(object obj);

        /// <summary>Critter is a follower of the PC (engine <c>SCT_OBJ_FOLLOWING_PC</c> → <c>critter_leader_get</c>).</summary>
        bool IsFollowingPc(object obj);
        bool IsFollowingPc(object obj, object leader) => IsFollowingPc(obj);

        /// <summary>Critter is engaged in combat (engine <c>SCT_OBJ_IS_IN_COMBAT</c>).</summary>
        bool IsInCombat(object obj);

        /// <summary>Object is at the global tile <paramref name="x"/>,<paramref name="y"/> (engine
        /// <c>SCT_OBJ_IS_AT_LOCATION</c> — <c>location_make(x,y) == obj.location</c>).</summary>
        bool IsAtTile(object obj, int x, int y);

        /// <summary>Object is within <paramref name="range"/> tiles of the global tile <paramref name="x"/>,
        /// <paramref name="y"/> (engine <c>SCT_OBJ_WITHIN_RANGE</c> — <c>location_dist ≤ range</c>).</summary>
        bool IsWithinRange(object obj, int x, int y, int range);

        /// <summary>Object's name index equals <paramref name="name"/> (engine <c>SCT_OBJ_IS_NAMED</c> —
        /// <c>OBJ_F_NAME</c>).</summary>
        bool IsNamed(object obj, int name);

        /// <summary>The NPC has spoken with the PC before (<c>SCT_OBJ_MET_PC_BEFORE</c> — reaction_met_before).</summary>
        bool HasMetPc(object obj);

        /// <summary>The object is currently in a conversation (<c>SCT_OBJ_IS_IN_DIALOG</c>).</summary>
        bool IsInDialog(object obj);

        /// <summary>The game clock reads day (<c>SCT_DAYTIME</c> — engine <c>game_time_is_day</c>, 06:00–18:00).</summary>
        bool IsDaytime();

        /// <summary>The object's inventory holds an item with this <c>OBJ_F_NAME</c> index
        /// (<c>SCT_OBJ_HAS_ITEM_NAMED</c> — key-gated doors, quest fetch checks).</summary>
        bool HasItemNamed(object obj, int nameId);

        /// <summary>The critter is a monster of the given species (<c>SCT_OBJ_IS_MONSTER_OF_TYPE</c> — the
        /// art-id's monster species, tig <c>tig_art_monster_id_specie_get</c>).</summary>
        bool IsMonsterOfType(object obj, int specie);

        /// <summary>The critter has an item with this <c>OBJ_F_NAME</c> index in a WORN slot
        /// (<c>SCT_OBJ_IS_WIELDING_ITEM</c> — wield locs 1000–1008).</summary>
        bool IsWieldingItemNamed(object obj, int nameId);

        /// <summary>The PC knows this rumor (<c>SCT_RUMOR_KNOWN</c> — engine <c>rumor_known_get</c>).</summary>
        bool RumorKnown(object obj, int rumorId);

        /// <summary>Global rumor suppression state (SCT_RUMOR_QUELLED takes a value, not an object).</summary>
        bool RumorQuelled(int rumorId) => false;

        /// <summary>PC story marks, using the original bless/curse/reputation identifiers.</summary>
        bool HasBlessing(object obj, int id) => false;
        bool HasCurse(object obj, int id) => false;
        bool HasReputation(object obj, int id) => false;

        /// <summary>Authored/live object flags; querying these does not initiate an AI or skill action.</summary>
        bool IsWaitingForLeader(object obj) => false;
        bool IsJilted(object obj) => false;
        bool HasSurrendered(object obj) => false;
        bool IsProwling(object obj) => false;
        bool HasBadAssociates(object obj) => false;
        bool HasMaximumFollowers(object obj) => false;
        bool IsBusted(object obj) => false;

        /// <summary>Items with nonpositive complexity are identified; magick items require OIF_IDENTIFIED.</summary>
        bool IsIdentified(object obj) => false;

        /// <summary>OBJ_F_SPELL_FLAGS, including authored flags and active spell component mutations.</summary>
        uint GetSpellFlags(object obj) => 0;
        /// <summary>Active invocation membership; spell identifiers are the native zero-based ids.</summary>
        bool IsInfluencedBySpell(object obj, int spellId) => false;

        /// <summary>The actor can open the portal (<c>SCT_CAN_OPEN_PORTAL</c> — engine
        /// <c>ai_attempt_open_portal</c>; we approximate with the portal's lock state).</summary>
        bool CanOpenPortal(object actor, object portal, int direction);

        /// <summary>The actor can open the container (<c>SCT_OBJ_CAN_OPEN_CONTAINER</c> — engine
        /// <c>ai_attempt_open_container</c>; approximated with the container's lock state).</summary>
        bool CanOpenContainer(object actor, object container);

        /// <summary>The observer can see the target (<c>SCT_OBJ_CAN_SEE_OBJ</c> — engine <c>ai_can_see</c>;
        /// approximated with a sight-range check).</summary>
        bool CanSeeObj(object observer, object target);

        /// <summary>The listener can hear the source (<c>SCT_OBJ_CAN_HEAR_OBJ</c> — engine <c>ai_can_hear</c>
        /// at normal loudness; approximated with a hearing-range check).</summary>
        bool CanHearObj(object listener, object source);

        /// <summary>Critter is an animal (engine <c>SCT_OBJ_IS_ANIMAL</c> — <c>OCF_ANIMAL</c>).</summary>
        bool IsAnimal(object obj);

        /// <summary>Critter is undead (engine <c>SCT_OBJ_IS_UNDEAD</c> — <c>OCF_UNDEAD</c>).</summary>
        bool IsUndead(object obj);

        /// <summary>Add (or, if negative, remove) gold to a critter (engine <c>SAT_ADJUST_GOLD</c>).</summary>
        void AdjustGold(object obj, int amount);

        /// <summary>Make a critter join the PC's party (engine <c>SAT_CRITTER_FOLLOWS</c>).</summary>
        void CritterFollow(object obj);
        void CritterFollow(object follower, object leader) => CritterFollow(follower);

        /// <summary>Remove a critter from the party (engine <c>SAT_CRITTER_DISBANDS</c>).</summary>
        void CritterDisband(object obj);

        /// <summary>A critter's stat level (engine <c>SAT_GET_STAT</c> → <c>stat_level_get</c>); <paramref
        /// name="stat"/> is the engine <c>STAT_*</c> index.</summary>
        int GetStat(object obj, int stat);

        /// <summary>A critter's skill level (engine <c>SAT_GET_SKILL</c>); <paramref name="skill"/> is the engine
        /// skill index (basic, then tech).</summary>
        int GetSkill(object obj, int skill);

        /// <summary>The worldmap area an object is in (engine <c>SAT_GET_AREA</c> → <c>area_of_object</c>):
        /// the current map's <c>Area:</c> of <c>rules/MapList.mes</c> whatever the object; on the START
        /// map, where that is 0, the area of the town map the object's sector belongs to
        /// (<c>area_from_loc</c>). 0 = AREA_UNKNOWN. Default: 0.</summary>
        int GetArea(object obj) => 0;

        /// <summary>The counter-aptitude resistance ratio (percent) <paramref name="target"/> imposes on
        /// <paramref name="item"/>'s effect from <paramref name="source"/> (engine
        /// <c>SAT_GET_MAGICTECH_ADJUSTMENT</c> → item.c <c>sub_461620</c>). Default: 0 (no resistance).</summary>
        int MagictechAdjustmentRatio(object item, object source, object target) => 0;

        /// <summary>The percentage of <paramref name="item"/>'s magick/tech power <paramref name="source"/>
        /// realises with its aptitude (engine <c>SAT_GET_MAGICTECH_ADJUSTMENT_EX</c> →
        /// <c>item_effective_power_ratio</c>). Default: 100 (fully effective).</summary>
        int ItemEffectivePowerRatio(object item, object source) => 100;

        /// <summary>Swap an object's art number (engine <c>SAT_CHANGE_ART_NUM</c> → <c>tig_art_num_set</c> +
        /// frame 0), only when the resulting art exists. Default: no-op.</summary>
        void ChangeArtNum(object obj, int num) { }

        /// <summary>Re-home an NPC (engine <c>SAT_SET_DAY/NIGHT_STANDPOINT</c>, plus the <c>_EX</c>
        /// variants that also set <c>OBJ_F_CRITTER_TELEPORT_MAP</c> — omit <paramref name="map"/> to
        /// leave it untouched). Default: no-op.</summary>
        void SetStandpoint(object obj, bool night, int x, int y, int? map = null) { }

        /// <summary>Write another object's script slot (engine <c>SAT_CHANGE_SCRIPT</c> →
        /// <c>obj_arrayfield_script_set(obj, SCRIPTS_IDX, sap, num)</c>); the running-slot case is handled
        /// inside the VM. Default: no-op.</summary>
        void SetSapScript(object obj, int sap, int num) { }

        /// <summary>Open the written-item reading screen for <paramref name="pc"/> (engine
        /// <c>mp_ui_written_start_type</c> — only shown when it's the local PC). <paramref
        /// name="writtenType"/> is the written.h subtype; for IMAGE, <paramref name="num"/> is the
        /// interface art number, else the text start line. Default: no-op.</summary>
        void ShowWritten(object pc, int writtenType, int num) { }

        /// <summary>Retarget a written object's text start line (engine <c>SAT_SET_WRITTEN_START</c> —
        /// no-op unless the object is WRITTEN). Default: no-op.</summary>
        void SetWrittenStart(object obj, int start) { }

        /// <summary>Critter knows the spell with id <paramref name="spell"/> (engine <c>SCT_KNOWS_SPELL</c> →
        /// <c>spell_is_known</c>).</summary>
        bool KnowsSpell(object obj, int spell);

        /// <summary>Open <paramref name="obj"/>'s dialog with the PC (engine <c>SAT_DIALOG</c>) at
        /// <paramref name="dialogLine"/>. <paramref name="scriptNum"/>/<paramref name="scriptLine"/> identify
        /// the calling script entry, so the ended conversation can resume the SAP_DIALOG script (response 0 →
        /// <c>scriptLine + 1</c>, a negative response → that explicit line — dialog_ui_execute_script).</summary>
        void StartDialog(object obj, int dialogLine, int scriptNum, int scriptLine);

        /// <summary>Make <paramref name="attacker"/> attack <paramref name="target"/> (engine <c>SAT_ATTACK</c>).</summary>
        void Attack(object attacker, object target);

        /// <summary>Deal <paramref name="amount"/> damage of engine type <paramref name="type"/> to a critter
        /// (engine <c>SAT_DAMAGE</c>). <paramref name="attacker"/> is the entity the script acts on behalf
        /// of — the script's triggerer (usually the PC) — so a lethal scripted hit credits the kill (XP,
        /// logbook) like a swung weapon would. Retail builds its combat context with a NULL attacker here,
        /// but still runs the full <c>critter_kill</c> pipeline; the attribution is our (deliberate)
        /// player-facing extension.</summary>
        void Damage(object obj, int amount, int type, object attacker = null);

        /// <summary>Heal hit points (engine <c>SAT_HEAL_HP</c>).</summary>
        void HealHp(object obj, int amount);

        /// <summary>Heal fatigue (engine <c>SAT_HEAL_FATIGUE</c>).</summary>
        void HealFatigue(object obj, int amount);

        /// <summary>Subtract from STAT_POISON_LEVEL, clamped at zero (SAT_HEAL_POISON).</summary>
        void HealPoison(object obj, int amount) { }

        /// <summary>Have <paramref name="source"/> cast spell id <paramref name="spell"/> at <paramref
        /// name="target"/> (engine <c>SAT_CAST_SPELL</c>).</summary>
        void CastSpell(object source, int spell, object target);

        /// <summary>Cast a spell directly on a target (engine <c>SAT_CAST_SPELL_ON</c>; op0=spell, op1=target).
        /// Used by the crash-site-cave ghost: Conjure Spirit on a corpse raises it as a spirit. Default: no-op.</summary>
        void CastSpellOn(object source, int spell, object target) { }

        /// <summary>Reveal a world-map area to the PC (<c>SAT_MARK_MAP_LOCATION</c> — <c>area_set_known</c>).</summary>
        void MarkMapLocation(object pc, int area);

        /// <summary>The PC learns a rumor (<c>SAT_SET_RUMOR</c> — <c>rumor_known_set</c>).</summary>
        void SetRumor(object pc, int rumor);

        /// <summary>Reveal a town map (<c>SAT_UNFOG_TOWNMAP</c> — <c>townmap_set_known</c>). Recorded state; no
        /// town-map UI displays it yet.</summary>
        void UnfogTownmap(int map);

        /// <summary>Mark a rumor's quest quelled (<c>SAT_QUELL_RUMOR</c> — global <c>rumor_qstate_set</c>,
        /// only when the object is the local PC).</summary>
        void QuellRumor(object pc, int rumor);

        /// <summary>Run another object's attachment-point script (<c>SAT_CALL_SCRIPT_EX</c> — engine
        /// <c>object_script_execute(triggerer, attachee, SAP, line)</c>): e.g. open the attachee's dialog at a
        /// line. No-op if the attachee has no script at that attachment point.</summary>
        void RunObjectScript(object triggerer, object attachee, int sap, int line);

        /// <summary>Loads a parsed script by number for <c>SAT_CALL_SCRIPT</c> (the VM runs it); null if absent.</summary>
        Arcanum.Formats.Script.ScriptFile GetScript(int num);

        // ── delayed script calls (engine TIMEEVENT_TYPE_SCRIPT, game-time clock) ──

        /// <summary><c>SAT_CALL_SCRIPT_IN</c>/<c>_AT</c>: schedule <paramref name="scriptNum"/>@<paramref
        /// name="line"/> to run later with the given triggerer/attachee (fires as SAP_USE). For IN,
        /// <paramref name="seconds"/> is the operand (engine multiplies by 8 into game-ms — one operand
        /// second = one real second of unpaused play); for AT it's the target game second-of-day, anchored
        /// at the module's start hour. Default: no-op.</summary>
        void ScheduleScriptCall(int scriptNum, int line, object triggerer, object attachee, int seconds, bool atTimeOfDay) { }

        /// <summary><c>SAT_REMOVE_SCRIPT_CALL</c>: cancel the FIRST pending scheduled call matching
        /// (script num, attachee) — engine <c>timeevent_clear_one_ex</c>. Default: no-op.</summary>
        void RemoveScriptCall(int scriptNum, object attachee) { }

        // ── object / item creation and transfer ──

        /// <summary><c>SAT_CREATE_OBJECT</c>: create the prototype named by the BASIC prototype number
        /// <paramref name="basicPrototype"/> (the prototype's own number is that plus 20 — proto.c
        /// <c>sub_468860</c>) 1–3 tiles from <paramref name="nearObj"/> (engine
        /// <c>target_find_displacement_loc</c>, 10 attempts, else the anchor's own tile); a spawned NPC
        /// gets <c>OCF_ENCOUNTER</c>. Default: no-op.</summary>
        void CreateObject(int basicPrototype, object nearObj) { }

        /// <summary><c>SAT_CREATE_ITEM</c>: create item prototype <paramref name="proto"/> and transfer it
        /// into <paramref name="parent"/>'s inventory (engine creates at the parent's tile, then
        /// <c>item_transfer</c>). Default: no-op.</summary>
        void CreateItem(int proto, object parent) { }

        /// <summary><c>SAT_TRANSFER_ITEM</c>: move the first item whose <c>OBJ_F_NAME</c> ==
        /// <paramref name="nameId"/> from one holder's inventory to the other's (engine
        /// <c>item_find_by_name</c> + <c>item_transfer</c>; silently no-ops when absent). Default: no-op.</summary>
        void TransferItemNamed(int nameId, object from, object to) { }

        /// <summary><c>SAT_DESTROY_ITEM_NAMED</c>: find by name in the holder's inventory and destroy it
        /// (engine <c>item_find_by_name</c> + <c>object_destroy</c>). Default: no-op.</summary>
        void DestroyItemNamed(int nameId, object holder) { }

        // ── sound / eye-candy (engine gsound / animfx) ──

        /// <summary><c>SAT_PLAY_SOUND</c>: play a snd-table sound id, non-positional
        /// (<c>gsound_play_sfx(id, 1)</c>). Default: no-op.</summary>
        void PlaySound(int soundId) { }

        /// <summary><c>SAT_PLAY_SOUND_ON</c>: play a sound id positioned at an object
        /// (<c>gsound_play_sfx_on_obj</c>). Default: no-op.</summary>
        void PlaySoundOn(int soundId, object obj) { }

        /// <summary><c>SAT_PLAY_SOUND_SCHEME</c>: switch the music + ambient schemes
        /// (<c>gsound_play_scheme(music, ambient)</c>). Default: no-op.</summary>
        void PlaySoundScheme(int musicScheme, int ambientScheme) { }

        /// <summary><c>SAT_PLAY_SPELL_EYE_CANDY</c>: attach a looping SpellEyeCandy overlay to an object;
        /// <paramref name="fx"/> encodes <c>spell·10 + component</c> (engine <c>magictech_fx_add</c>).
        /// Default: no-op.</summary>
        void PlaySpellEyeCandy(object obj, int fx) { }

        /// <summary><c>SAT_STOP_SPELL_EYE_CANDY</c> (engine <c>magictech_fx_remove</c>). Default: no-op.</summary>
        void StopSpellEyeCandy(object obj, int fx) { }

        /// <summary><c>SAT_PLAY_SCRIPT_EYE_CANDY</c>: attach entry <paramref name="num"/> of
        /// <c>Rules/ScriptEyeCandy.mes</c> to an object (engine <c>script_fx_play</c>). Default: no-op.</summary>
        void PlayScriptEyeCandy(object obj, int num) { }

        /// <summary><c>SAT_STOP_SCRIPT_EYE_CANDY</c> (engine <c>script_fx_stop</c>). Default: no-op.</summary>
        void StopScriptEyeCandy(object obj, int num) { }

        // ── reaction / effects ──

        /// <summary><c>SAT_GET_REACTION</c> (engine <c>reaction_get</c> — 50 for non-critters).
        /// Default: 50 (neutral).</summary>
        int GetReaction(object npc, object pc) => 50;

        /// <summary><c>SAT_ADJUST_REACTION</c> / the <c>SET_REACTION</c> delta (engine <c>reaction_adj</c>:
        /// no-op for 0, and negative deltas are ignored for an extraordinary-charisma PC). Default: no-op.</summary>
        void AdjustReaction(object npc, object pc, int delta) { }

        /// <summary><c>SAT_ADD_EFFECT</c>: append <c>rules/effect.mes</c> entry <paramref name="effectNum"/>
        /// to a critter with the given engine <c>EFFECT_CAUSE_*</c> (engine <c>effect_add</c> — duplicates
        /// stack). Default: no-op.</summary>
        void AddEffect(object obj, int effectNum, int cause) { }

        /// <summary><c>SAT_REMOVE_EFFECT</c>: remove ONE stacked instance of the effect (engine
        /// <c>effect_remove_one_typed</c> — first match only). Default: no-op.</summary>
        void RemoveEffect(object obj, int effectNum) { }

        // ── fade (engine gfade.c / SAT_FADE, SAT_FADE_AND_TELEPORT) ──

        /// <summary><c>SAT_FADE</c> (script.c:2444): fade to black NOW (48 steps ≈ 0.8 s), then —
        /// <paramref name="seconds"/> &gt; 0 advances the game clock that many seconds;
        /// <paramref name="movieId"/> &gt; 0 plays that movies.mes movie (else <paramref name="soundId"/>
        /// &gt; 0 plays a sound); fade back in after <paramref name="delaySeconds"/> of game time
        /// (0 = immediately). Default: no-op.</summary>
        void Fade(int seconds, int soundId, int movieId, int delaySeconds) { }

        /// <summary><c>SAT_FADE_AND_TELEPORT</c> (script.c:2405): fade out, advance the clock
        /// <paramref name="seconds"/>, play <paramref name="soundId"/> / <paramref name="movieId"/>,
        /// teleport <paramref name="obj"/> (with followers) to map/x/y, fade back in.
        /// Default: plain <see cref="Teleport"/>.</summary>
        void FadeAndTeleport(int seconds, int soundId, int movieId, object obj, int mapId, int x, int y)
            => Teleport(obj, mapId, x, y);

        // ── endgame slideshow (engine gameslide.c) ──

        /// <summary><c>SAT_QUEUE_SLIDE</c>: append <c>rules/slide.mes</c> entry <paramref name="slide"/> to
        /// the pending slideshow queue (engine <c>gameslide_add</c>). Scripts 997 (endgame), 998 (death) and
        /// 999 (credits) build the queue before it plays. Default: no-op.</summary>
        void QueueSlide(int slide) { }

        /// <summary><c>SAT_END_GAME_AND_PLAY_SLIDES</c>: end the game and play the queued slides
        /// (engine <c>gameslide_play</c> → the main menu). Default: no-op.</summary>
        void EndGameAndPlaySlides() { }

        // ── object state / world (the July 2026 tail batch — see documentation_unity/scripting.md) ──

        /// <summary><c>SAT_DESTROY</c> → <c>object_destroy</c>. Default: no-op.</summary>
        void DestroyObject(object obj) { }

        /// <summary><c>SAT_TOGGLE_ITEM_INVENTORY_DISPLAY</c>: toggle <c>OIF_NO_DISPLAY</c> (0x10) in
        /// <c>OBJ_F_ITEM_FLAGS</c> — items only. Default: no-op.</summary>
        void ToggleItemNoDisplay(object obj) { }

        /// <summary><c>SAT_TOGGLE_SECTOR_BLOCKED</c>: toggle the blocked state of the sector containing
        /// global tile x,y (engine <c>sector_block_set</c>; sector = tile &gt;&gt; 6). Default: no-op.</summary>
        void ToggleSectorBlocked(int x, int y) { }

        /// <summary><c>SCT_SECTOR_IS_BLOCKED</c> (op0 = x, op1 = y) → <c>sector_is_blocked</c>. Default: false.</summary>
        bool SectorIsBlocked(int x, int y) => false;

        /// <summary><c>SAT_GIVE_SPELL_MASTERY_IN_COLLEGE</c> → <c>spell_mastery_set</c>: only when the
        /// critter has no mastery yet AND knows all 5 spells of the college. Default: no-op.</summary>
        void GiveSpellMastery(object obj, int college) { }

        /// <summary><c>SCT_MASTERED_SPELL_COLLEGE</c> → <c>spell_mastery_get</c> (−1 = none). Default: −1.</summary>
        int GetSpellMastery(object obj) => -1;

        /// <summary><c>SAT_TRANSFORM_ATTACHEE_INTO_BASIC_PROTOTYPE</c>: replace the object with a fresh
        /// instance of the BASIC prototype <paramref name="basicPrototype"/> (its own number is that plus
        /// 20) at its location, carrying over HP/fatigue ratios and rotation (script.c:1804). Returns the
        /// new object (the VM re-points the attachee), or <paramref name="obj"/> unchanged on failure.
        /// Default: unchanged.</summary>
        object TransformToProto(object obj, int basicPrototype) => obj;

        /// <summary><c>SAT_GET_HIT_POINTS</c> → current + max HP. Default: (0, 0).</summary>
        (int current, int max) GetHitPoints(object obj) => (0, 0);

        /// <summary><c>SAT_GET_FATIGUE_POINTS</c> → current + max fatigue. Default: (0, 0).</summary>
        (int current, int max) GetFatiguePoints(object obj) => (0, 0);

        /// <summary><c>SAT_GET_CURRENT_HOUR</c> → hour-of-day 0–23 (timeevent.c:241). Default: 0.</summary>
        int GetCurrentHour() => 0;

        /// <summary><c>SAT_GET_CURRENT_MINUTE</c> → minute-of-hour 0–59. Default: 0.</summary>
        int GetCurrentMinute() => 0;

        /// <summary><c>SAT_GET_HOURS_SINCE_STARTUP</c> → total game hours since the module started. Default: 0.</summary>
        int GetHoursSinceStartup() => 0;

        /// <summary><c>SAT_GET_DAY_SINCE_STARTUP</c> → game day, 1-based (timeevent.c:259). Default: 1.</summary>
        int GetDaySinceStartup() => 1;

        /// <summary><c>SAT_APPLY_UNRESISTABLE_DAMAGE</c>: like <see cref="Damage"/> with
        /// <c>CDF_IGNORE_RESISTANCE</c> (same attacker attribution). Default: no-op.</summary>
        void DamageUnresistable(object obj, int amount, int type, object attacker = null) { }

        /// <summary><c>SAT_GRANT_ONE_FATE_POINT</c>: PC only, +1 <c>STAT_FATE_POINTS</c>. Default: no-op.</summary>
        void GrantFatePoint(object obj) { }

        /// <summary>Cast without the begin resource charge.</summary>
        void CastSpellFree(object source, int spell, object target) { }
        /// <summary>Script cast variants keep resource bypass independent of resistance bypass.</summary>
        void CastSpellWithOptions(object source, int spell, object target, bool free, bool unresistable)
        {
            if (free) CastSpellFree(source, spell, target);
            else CastSpell(source, spell, target);
        }

        /// <summary><c>SAT_STOP_SPELL</c> → <c>magictech_stop_spell</c>: interrupt the active spell
        /// <paramref name="spell"/> maintained on <paramref name="obj"/>. Default: no-op.</summary>
        void StopSpell(int spell, object obj) { }

        /// <summary><c>SAT_ADJUST_STAT</c> → <c>stat_base_set(get + delta)</c>, clamped to the stat's
        /// legal range. Default: no-op.</summary>
        void AdjustStat(object obj, int stat, int delta) { }

        /// <summary><c>SAT_SET_ROTATION</c> → <c>tig_art_id_rotation_set</c> on the current art. Default: no-op.</summary>
        void SetRotation(object obj, int rotation) { }

        /// <summary><c>SAT_SET_FACTION</c> → <c>OBJ_F_NPC_FACTION</c> (NPCs only). Default: no-op.</summary>
        void SetFaction(object obj, int faction) { }

        /// <summary><c>SAT_GET_FACTION</c> → <c>critter_faction_get</c> (0 for non-NPCs). Default: 0.</summary>
        int GetFaction(object obj) => 0;

        /// <summary><c>SAT_GET_ORIGIN</c> → <c>critter_origin_get</c> (0 for non-NPCs). Default: 0.</summary>
        int GetOrigin(object obj) => 0;

        /// <summary><c>SAT_GET_SOCIAL_CLASS</c> → <c>OBJ_F_NPC_SOCIAL_CLASS</c> (0 for non-NPCs). Default: 0.</summary>
        int GetSocialClass(object obj) => 0;

        /// <summary><c>SAT_GET_ARMOR</c> → the armor-appearance nibble of the critter's CURRENT art id
        /// (<c>tig_art_critter_id_armor_get</c> — paper-doll bits, not an item field). Default: 0.</summary>
        int GetArmorAppearance(object obj) => 0;

        /// <summary><c>SAT_GET_ARMOR_COVERAGE</c> → <c>item_armor_coverage</c>: −1 unless an ARMOR item,
        /// else the coverage bits of its inventory art id. Default: −1.</summary>
        int GetArmorCoverage(object obj) => -1;

        /// <summary><c>SAT_GET_WEAPON_TYPE</c> → the wielded weapon's art subtype, or 1 (unarmed) when
        /// nothing is wielded. Default: 1.</summary>
        int GetWeaponType(object obj) => 1;

        /// <summary><c>SAT_RENAME</c> → <c>OBJ_F_NAME = name</c> (a description index, not a string). Default: no-op.</summary>
        void Rename(object obj, int nameId) { }

        /// <summary><c>SAT_DRAIN_CHARGES</c> → <c>item_ammo_transfer(obj, null, qty, CHARGE)</c>: remove
        /// <paramref name="qty"/> battery charges from the critter's charge stack. Default: no-op.</summary>
        void DrainCharges(object obj, int qty) { }

        /// <summary><c>SAT_GET_SCROLL_DISTANCE</c> → <c>scroll_distance_get</c>: the local PC's
        /// <c>PERCEPTION/2 + 3</c> tiles (0 when disabled/no PC). Default: 0.</summary>
        int GetScrollDistance() => 0;

        /// <summary><c>SAT_TOGGLE_INVULNERABILITY</c>: toggle <c>OF_INVULNERABLE</c>. Default: no-op.</summary>
        void ToggleInvulnerable(object obj) { }

        /// <summary><c>SCT_OBJ_IS_INVULNERABLE</c> → <c>OF_INVULNERABLE</c>. Default: false.</summary>
        bool IsInvulnerable(object obj) => false;

        /// <summary><c>SAT_TOGGLE_MONSTER_GENERATOR</c> → <c>monstergen_enable/disable</c> by generator id.
        /// Default: no-op.</summary>
        void ToggleMonsterGenerator(int id) { }

        /// <summary><c>SCT_MONSTERGEN_DISABLED</c> → <c>monstergen_is_disabled</c>. Default: false.</summary>
        bool MonsterGeneratorDisabled(int id) => false;

        /// <summary><c>SAT_QUEUE_NEWSPAPER</c> → <c>newspaper_enqueue(num, priority)</c>. Default: no-op.</summary>
        void QueueNewspaper(int num, bool priority) { }

        /// <summary><c>SAT_FLOAT_NEWSPAPER_HEADLINE</c>: float today's headline over the NPC (retail
        /// appends '.' unless the headline already ends in punctuation). Default: no-op.</summary>
        void FloatNewspaperHeadline(object npc) { }

        /// <summary><c>SAT_SET_AUTOLEVEL_SCHEME</c> → <c>OBJ_F_CRITTER_AUTO_LEVEL_SCHEME</c> (stored;
        /// companion auto-levelling itself isn't ported). Default: no-op.</summary>
        void SetAutolevelScheme(object obj, int scheme) { }

        /// <summary><c>SAT_ACTION_STOP_ATTACKING</c> → <c>ai_stop_attacking</c>. Default: no-op.</summary>
        void StopAttacking(object obj) { }

        /// <summary><c>SAT_ACTION_PERFORM_ANIMATION</c> → <c>anim_goal_animate</c>: play the art anim
        /// index once, then return to idle. Default: no-op.</summary>
        void PerformAnimation(object obj, int anim) { }

        /// <summary><c>SAT_ACTION_BECOME_PRONE</c> → <c>anim_goal_make_knockdown</c>: the fall-down
        /// animation, held on its last frame. Default: no-op.</summary>
        void BecomeProne(object obj) { }
    }
}
