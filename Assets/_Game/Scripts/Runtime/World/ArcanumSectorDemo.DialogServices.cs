using System.Collections.Generic;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    // World-side support for the engine-generated dialog lines and sub-dialogs (dialog.c): the 32 gd_*.mes
    // tables, the SAP_DIALOG_OVERRIDE line lookup, and the game systems the training / rumor / directions /
    // healing sub-dialogs call into. See IDialogHost and documentation_unity/scripting.md.
    public sealed partial class ArcanumSectorDemo
    {
        private const int LeagueTiles = 3168; // dialog.c: location_dist / 3168

        private GeneratedDialog _generatedDialog;
        private MesFile _skillNamesMes;                 // mes/skill.mes — names at 0..15 (basic, then tech)
        private bool _skillNamesLoaded;
        private readonly Dictionary<string, MesFile> _rumorTables = new Dictionary<string, MesFile>();
        private readonly Dictionary<int, DialogScript> _overrideDialogs = new Dictionary<int, DialogScript>();

        GeneratedDialog IDialogHost.GeneratedDialog
            => _generatedDialog ??= new GeneratedDialog(name => LoadMesIfExists(GeneratedDialog.TablePath(name)));

        private bool PcIsMaleForDialog => !_playerObject || ((_playerObject.ArtId >> 27) & 1) == 1;

        // dialog_copy_npc_override_msg (0x418870): the male text for a male PC, else the female text as-is.
        string IDialogHost.NpcOverrideLine(NpcCharacter npc, int line)
            => NpcOverrideLine(npc?.Body, line, PcIsMaleForDialog);

        private string NpcOverrideLine(WorldObject body, int line, bool listenerIsMale)
        {
            if (!body || body.DialogOverrideNum <= 0) return null;
            if (!_overrideDialogs.TryGetValue(body.DialogOverrideNum, out DialogScript dlg))
            {
                dlg = DialogLocator.Load(_vfs, body.DialogOverrideNum);
                _overrideDialogs[body.DialogOverrideNum] = dlg;
            }

            if (dlg == null || !dlg.TryGet(line, out DialogLine entry)) return null;
            return (listenerIsMale ? entry.Text : entry.Text2) ?? "";
        }

        // Sub-dialogs with a runtime system behind them.
        bool IDialogHost.SupportsDialogService(DialogService service)
        {
            switch (service)
            {
                case DialogService.Training:
                case DialogService.Rumors:
                case DialogService.Directions:
                case DialogService.MarkArea:
                case DialogService.Healing:
                case DialogService.SpellUse:
                case DialogService.SkillUse:
                case DialogService.Newspapers:
                case DialogService.WorldMap:
                    return true;
                default:
                    return false;
            }
        }

        // item_gold_transfer(pc, npc, amount).
        bool IDialogHost.PayNpc(NpcCharacter npc, int amount)
        {
            Critter pc = _playerObject ? _playerObject.EnsureCritter() : null;
            if (pc == null || npc == null || !npc.Body || amount <= 0) return false;
            WorldObject source = EnsureGoldPurse(pc);
            return source && TransferSkillGold(pc, npc, source, amount);
        }

        bool IDialogHost.IsNpcHostileToPc(NpcCharacter npc)
            => npc?.Body && _playerObject && AiKos.Check(npc.Body, _playerObject, this) != KosReason.No;

        bool IDialogHost.HasNpcSurrendered(NpcCharacter npc) => npc?.Body && HasSurrendered(npc.Body);

        bool IDialogHost.PcHasBadAssociates() => _playerObject && HasBadAssociates(_playerObject);

        // skill.c: basic skill names at mes/skill.mes keys 0–11, tech skill names at 12–15.
        string IDialogHost.SkillName(int skill)
        {
            if (!_skillNamesLoaded)
            {
                _skillNamesMes = LoadMesIfExists("mes/skill.mes");
                _skillNamesLoaded = true;
            }

            return _skillNamesMes?.Get(skill);
        }

        // rumor_copy_interaction_str (0x4C5700): mes/game_rd_npc_<npc>2<pc>.mes, the NPC's social-class
        // variant (class + 20 × rumor + 1) first, then the default (20 × rumor + 1).
        string IDialogHost.RumorInteractionText(NpcCharacter npc, int rumor)
        {
            WorldObject body = npc?.Body;
            bool npcMale = !body || (body.StatBase != null && body.StatBase.Length > 26
                ? body.StatBase[26] == 1
                : ((body.ArtId >> 27) & 1) == 1);
            string name = "game_rd_npc_" + (npcMale ? "m" : "f") + "2" + (PcIsMaleForDialog ? "m" : "f");
            if (!_rumorTables.TryGetValue(name, out MesFile mes))
            {
                mes = LoadMesIfExists("mes/" + name + ".mes");
                _rumorTables[name] = mes;
            }

            if (mes == null) return "";
            int socialClass = body ? body.SocialClass : 0;
            return mes.Get(socialClass + 20 * rumor + 1) ?? mes.Get(20 * rumor + 1) ?? "";
        }

        Formats.Quest.QuestLog IDialogHost.QuestLog => _questLog;

        string IDialogHost.AreaName(int area)
            => EnsureGameAreas() != null && _gameAreas.TryGet(area, out Area a) ? a.Name : null;

        // dialog_give_directions / dialog_mark_area: location_rot + location_dist / 3168 from the NPC's own
        // location to the area's.
        bool IDialogHost.TryAreaBearing(NpcCharacter npc, int area, out int rotation, out long leagues)
        {
            rotation = 0;
            leagues = 0;
            if (!(npc?.Body) || EnsureGameAreas() == null || !_gameAreas.TryGet(area, out Area a)) return false;
            (int x, int y) = GetLocation(npc.Body);
            rotation = LocationMath.Rotation(x, y, a.TileX, a.TileY);
            leagues = LocationMath.Distance(x, y, a.TileX, a.TileY) / LeagueTiles;
            return true;
        }

        // ---- NPC item services (dialog `ii` / `ri` → inven_ui modes 5 / 6) ----

        /// <summary>Engine <c>item_perform_identify_service</c> (0x467440): the item becomes identified and
        /// the PC pays the NPC. Nothing is rolled — the NPC needs no spell or skill.</summary>
        public void NpcIdentifyItem(WorldObject npc, WorldObject item, int cost)
        {
            if (!npc || !item) return;
            item.ItemFlags |= 0x1; // OIF_IDENTIFIED
            PayNpcForService(npc, cost);
            RefreshSkillItem(item);
        }

        /// <summary>Engine <c>skill_perform_repair_service</c> (0x4C8E60): a FORCED Repair invocation by the
        /// NPC on the item — it always works, by <c>effectiveness × max hp / 100</c> (so a poor
        /// repairer may need several paid passes), and still costs the item maximum hit points unless
        /// the NPC is a Master (10 / 5 / 1 % by training; 5 % for mending a broken item) — then the PC
        /// pays.</summary>
        public void NpcRepairItem(WorldObject npc, WorldObject item, int cost)
        {
            if (!npc || !item) return;
            SkillActions.Invoke(npc.EnsureCritter(), item, null, SkillRepair, 0, CreateSkillEnvironment(),
                _skillRandom, forced: true);
            PayNpcForService(npc, cost);
            RefreshSkillItem(item);
        }

        private void PayNpcForService(WorldObject npc, int cost)
        {
            Critter pc = _playerObject ? _playerObject.EnsureCritter() : null;
            if (pc == null || cost <= 0 || !(npc.EnsureCritter() is NpcCharacter payee)) return;
            if (PayGold(pc, payee, cost) == 0) pc.Gold -= cost;
        }

        // ---- newspapers (newspaper.c + the dialog `p:` sub-dialog) ----

        private const int TarantNewspaperProto = 14064; // BP_TARANT_NEWSPAPER

        string IDialogHost.NewspaperHeadline(int newspaper) => NewspaperHeadline(newspaper);

        // newspaper_create + item_transfer: always the Tarant paper prototype; the paper number is the
        // item's OBJ_F_WRITTEN_TEXT_START_LINE.
        void IDialogHost.GiveNewspaper(int newspaper)
        {
            if (!_playerObject) return;
            WorldObject paper = CreateItemFromBasicPrototype(TarantNewspaperProto, $"NEWS_{System.Guid.NewGuid():N}");
            if (!paper) return;
            paper.WrittenStartLine = newspaper;
            // Made where the player stands and handed over: one the pack has no room for lies there.
            if (!InsertCreatedItem(paper, _playerObject) && paper && (paper.ObjectFlags & 1u) == 0)
                NotifyItemDropped(paper, LiveTileOf(_playerObject));
        }

        // The engine's TIMEEVENT_TYPE_NEWSPAPERS: first due at the first midnight after a new game, then
        // every 24 game hours — i.e. once per calendar-day rollover. A long rest or a world-map trip
        // rotates once for every midnight it crosses.
        private void TickNewspapers()
        {
            if (_gameState == null || !_timeOfDay) return;
            NewspaperQueue queue = _gameState.Newspapers;
            int today = _timeOfDay.Calendar.Days;
            if (queue.RotationDay < 0 || queue.RotationDay > today) queue.RotationDay = today;
            while (queue.RotationDay < today)
            {
                queue.Rotate(() => NewspaperQueue.PickRandomGeneric(
                    num => NewspaperHeadline(num).Length > 0, _skillRandom));
                queue.RotationDay++;
            }
        }

        // ---- an NPC uses a skill on the PC (dialog `u:` and the healer menu) ----

        private const int SkillHeal = 10, SkillRepair = 12, SkillPickLocks = 14;
        private const int OgfIsLockpick = 0x2, OgfIsHealingItem = 0x8; // OBJ_F_GENERIC_FLAGS
        private const int UseSkillOk = 0, UseSkillBadSource = 1, UseSkillBadTarget = 2;

        /// <summary>Engine <c>skill_supplementary_item</c> (0x4C91F0): the tool a skill consumes — a healing
        /// item for HEAL, a lockpick for PICK_LOCKS — from the user's inventory, else from its substitute
        /// inventory (a shopkeeper's store container). Other skills need none.</summary>
        public WorldObject SkillSupplementaryItem(WorldObject user, int skill)
        {
            int flag = skill == SkillHeal ? OgfIsHealingItem : skill == SkillPickLocks ? OgfIsLockpick : 0;
            if (flag == 0 || !user) return null;
            WorldObject item = FirstGenericItem(user, flag);
            if (!item && user.SubstituteInventoryOid != null)
                item = FirstGenericItem(_worldState?.ByOid(user.SubstituteInventoryOid), flag);
            return item;
        }

        // item_find_first_generic (0x462760): the first generic item carrying one of the flags.
        private static WorldObject FirstGenericItem(WorldObject holder, int flags)
        {
            if (!holder || holder.Inventory == null) return null;
            foreach (WorldObject item in holder.Inventory)
                if (item && item.Type == ObjectType.Generic && (item.GenericFlags & flags) != 0) return item;
            return null;
        }

        /// <summary>Engine <c>ai_check_use_skill</c> (0x4AE570), following retail: 0 = OK, 1 = the user
        /// cannot (no tool), 2 = the target is unsuitable. Retail tests the USER for undead / mechanical
        /// in the HEAL case and switches on PICK_LOCKS for the third case; arcanum-ce tests the target
        /// and labels the case DISARM_TRAPS.</summary>
        public int AiCheckUseSkill(WorldObject source, WorldObject target, WorldObject item, int skill)
        {
            switch (skill)
            {
                case SkillHeal:
                    if (!item || item.Type != ObjectType.Generic || (item.GenericFlags & OgfIsHealingItem) == 0)
                        return UseSkillBadSource;
                    if (!target || (target.Type != ObjectType.Pc && target.Type != ObjectType.Npc)) return UseSkillBadTarget;
                    if (source && (source.CritterFlags & (WorldObject.OcfMechanical | OcfUndead)) != 0) return UseSkillBadTarget;
                    return UseSkillOk;
                case SkillRepair:
                    return target && IsItem(target.Type) ? UseSkillOk : UseSkillBadTarget;
                case SkillPickLocks:
                    if (item)
                    {
                        if (item.Type != ObjectType.Generic || (item.GenericFlags & OgfIsLockpick) == 0) return UseSkillBadSource;
                    }
                    else if (!source || !FindNpcLeader(source)) return UseSkillBadSource;
                    return target && (target.Type == ObjectType.Portal || target.Type == ObjectType.Container)
                        ? UseSkillOk : UseSkillBadTarget;
                default:
                    return UseSkillOk;
            }
        }

        bool IDialogHost.NpcCanUseSkillOnPc(NpcCharacter npc, int skill)
            => npc?.Body && _playerObject
               && AiCheckUseSkill(npc.Body, _playerObject, SkillSupplementaryItem(npc.Body, skill), skill) == UseSkillOk;

        // dialog_use_skill → anim_goal_use_skill_on: the NPC walks adjacent, spends 4 AP and makes an
        // ordinary skill roll (the "free" flag the dialog passes is never read on this path), so the
        // treatment can fail after the NPC has already said "It is done". The tool is used where it
        // lies — a healer's bandages may sit in the store container.
        void IDialogHost.NpcUseSkillOnPc(NpcCharacter npc, int skill)
        {
            WorldObject actor = npc?.Body;
            WorldObject target = _playerObject;
            if (!actor || !target || skill < 0 || skill >= 16) return;
            QueueNpcSkill(actor, target, SkillSupplementaryItem(actor, skill), skill, true);
        }

        private void QueueNpcSkill(WorldObject actor, WorldObject target, WorldObject tool, int skill, bool underDialog)
        {
            QueueSkillAction(actor, target, () =>
            {
                if (!actor || !target || target.Off) return false;
                if (!Combat.TrySpend(actor.EnsureCritter(), 4)) return false;
                SkillActionResult result = SkillActions.Invoke(actor.EnsureCritter(), target,
                    tool && (tool.ObjectFlags & 1u) == 0 ? tool : null, skill, 0, CreateSkillEnvironment(), _skillRandom);
                return result.Processed && result.Success;
            }, true, underDialog: underDialog);
        }

        // ---- reputation greeting (dialog.c sub_419260 slot 9) ----

        private bool NpcIsMaleForDialog(WorldObject body)
            => !body || (body.StatBase != null && body.StatBase.Length > 26
                ? body.StatBase[26] == 1
                : ((body.ArtId >> 27) & 1) == 1);

        // reputation_pick + reputation_copy_greeting: the line is the table's entry for the picked
        // reputation, verbatim (no name substitution, no speech, no override dialog). Many shipped
        // entries are empty — those fall through to the ordinary greeting.
        string IDialogHost.ReputationGreeting(NpcCharacter npc)
        {
            WorldObject body = npc?.Body;
            if (!body || body.Type != ObjectType.Npc || _localPlayer == null
                || !(_localPlayer.Character is PlayerCharacter pc)) return null;
            int reputation = ReputationRules.PickGreeting(ReputationRules.Table, pc.Story.Reputations,
                body.Origin, body.Faction, ReputationRules.EffectiveReaction(npc, pc), _skillRandom);
            if (reputation == 0) return null;
            string path = ReputationRules.GreetingTable(NpcIsMaleForDialog(body), PcIsMaleForDialog);
            if (!_rumorTables.TryGetValue(path, out MesFile mes))
            {
                mes = LoadMesIfExists(path);
                _rumorTables[path] = mes;
            }

            return mes?.Get(reputation);
        }

        int IDialogHost.PcBackground => _playerBackground != null ? _playerBackground.Index : 0;

        // ---- party gold (dialog.c `$$` test 0x415335 / action 0x415CC6) ----

        int IDialogHost.FollowerGold()
        {
            int gold = 0;
            if (_playerObject)
                foreach (WorldObject follower in DirectFollowersOf(_playerObject))
                    if (follower && follower.EnsureCritter() is Critter c) gold += c.Gold;
            return gold;
        }

        // The PC pays first, then each direct follower in order, until the amount is covered.
        // Retail's loop has the same order but asks every payer for the WHOLE remainder with an
        // all-or-nothing transfer, so a payer holding less than the remainder pays nothing while the
        // remainder still shrinks by what they hold — the NPC ends up short-changed. We take what each
        // payer has instead (recorded in documentation_unity/gameplay-options.md).
        bool IDialogHost.TakePartyGold(NpcCharacter npc, int amount)
        {
            Critter pc = _playerObject ? _playerObject.EnsureCritter() : null;
            if (pc == null || npc == null || !npc.Body || amount <= 0) return false;
            int remaining = amount - PayGold(pc, npc, amount);
            if (remaining > 0)
                foreach (WorldObject follower in DirectFollowersOf(_playerObject))
                {
                    if (remaining <= 0) break;
                    if (follower && follower.EnsureCritter() is Critter payer) remaining -= PayGold(payer, npc, remaining);
                }

            return true;
        }

        // Moves up to `amount` gold from one critter to another; returns what was moved.
        private int PayGold(Critter from, Critter to, int amount)
        {
            int pay = System.Math.Min(from.Gold, amount);
            if (pay <= 0) return 0;
            WorldObject source = EnsureGoldPurse(from);
            return source && TransferSkillGold(from, to, source, pay) ? pay : 0;
        }

        // ---- ai_can_speak (ai.c 0x4AD800) ----

        private const int SpeakOk = 0, SpeakDead = 1, SpeakCombat = 2, SpeakCannot = 5, SpeakSleepUnconscious = 6;
        private const int OcfStunned = 0x20, OcfParalyzed = 0x40, OcfSleeping = 0x1000, OcfMute = 0x2000;
        private const uint OsfStoned = 0x10000, OsfSpokenWithDead = 0x02000000;
        private const int SpellCreateUndead = 58;

        /// <summary>Engine <c>ai_can_speak</c>: 0 = the NPC can talk; otherwise why not (1 dead, 2 fighting
        /// or fleeing, 5 cannot — off, mute, paralyzed, stunned, stoned, a raised corpse — 6 asleep or
        /// unconscious). No caller tells the reasons apart: a refused NPC simply says nothing. The
        /// order matters — a dead NPC that was spoken-with-dead skips every later check.
        /// <para>Not modelled: the animation-interrupt refusal (3) and the "talking to another PC"
        /// refusal (4, multiplayer).</para></summary>
        public int AiCanSpeak(WorldObject npc, bool skipBusyChecks)
        {
            if (!npc || npc.Off || (npc.ObjectFlags & 1u) != 0) return SpeakCannot;
            if (npc.Type != ObjectType.Npc) return SpeakOk;

            int flags = npc.CritterFlags;
            if ((flags & (OcfMute | OcfParalyzed | OcfStunned)) != 0) return SpeakCannot;
            if ((flags & OcfSleeping) != 0) return SpeakSleepUnconscious;
            if (IsUnderSpell(npc, SpellCreateUndead)) return SpeakCannot;
            if ((npc.SpellFlags & OsfStoned) != 0) return SpeakCannot;
            if (npc.IsDead) return (npc.SpellFlags & OsfSpokenWithDead) != 0 ? SpeakOk : SpeakDead;

            Critter critter = npc.EnsureCritter();
            if (critter != null && (flags & OcfUndead) == 0 && critter.Stats.Fatigue <= 0) return SpeakSleepUnconscious;
            // ai_danger_source: a combat focus or a flee target.
            if (!skipBusyChecks && npc.GetComponent<NpcCombatant>()) return SpeakCombat;
            return SpeakOk;
        }

        // magictech_is_under_influence_of: a maintained run of that spell holds the object as a target.
        private static bool IsUnderSpell(WorldObject obj, int spell)
        {
            if (Casting.Maintenance == null) return false;
            foreach (MaintainedSpell run in Casting.Maintenance.Active)
            {
                if (run.Spell == null || run.Spell.Id != spell) continue;
                if (run.TargetObject == obj || run.CurrentTargetObject == obj || run.CurrentTargetObjects.Contains(obj)
                    || (obj.Critter != null && (run.Target == obj.Critter || run.Targets.Contains(obj.Critter))))
                    return true;
            }

            return false;
        }

        bool IDialogHost.CanNpcSpeak(NpcCharacter npc, bool skipBusyChecks)
            => npc?.Body && AiCanSpeak(npc.Body, skipBusyChecks) == SpeakOk;

        string IDialogHost.SpellName(int spell) => FindSpell(spell)?.Name;

        // dialog_use_spell: a magictech invocation from the NPC at the PC; MAGICTECH_INVOCATION_FREE when the
        // NPC is not in a party.
        void IDialogHost.NpcCastSpellOnPc(NpcCharacter npc, int spell, bool free)
        {
            if (!(npc?.Body) || !_playerObject) return;
            CastSpellWithOptions(npc.Body, spell, _playerObject, free, false);
        }
    }
}
