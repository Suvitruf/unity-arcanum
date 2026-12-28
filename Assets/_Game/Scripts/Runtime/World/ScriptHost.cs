using System;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Audio;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.UI;
using Arcanum.Script;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What a script can ask and order (<c>script.c</c>), for <see cref="ScriptVm"/>. It turns the nameless operands into
    /// creatures and things and answers from them, from the player's story and from the tables. What moves, fights, appears or
    /// goes is passed on to the world (<see cref="IScriptWorld"/>). An operand that is missing or of the wrong kind changes
    /// nothing. The questions are in <c>ScriptHost.Questions.cs</c>.</summary>
    public sealed partial class ScriptHost : IScriptHost
    {
        private const int NoDisplay = 0x10; // OIF_NO_DISPLAY
        private const uint Invulnerable = 0x400000; // OF_INVULNERABLE
        private const int MostAptitudePoints = 210;

        // DmgType of the original (normal, poison, electrical, fire, magic, acid) to ours (normal, poison, electrical, fire,
        // fatigue).
        private static readonly int[] DamageTypes = { 0, 1, 2, 3, 4, 0 };

        private readonly IScriptWorld _world;
        private readonly LocalPlayer _player;
        private readonly GameState _state;
        private readonly HeroIdentity _hero;
        private readonly GameTexts _texts;
        private readonly GameTables _tables;
        private readonly HudMessages _messages;
        private readonly ProtoLibrary _protos;
        private readonly Packs _packs;
        private readonly Cutscenes _cutscenes;
        private readonly ScriptEffects _effects;
        private readonly AudioService _audio;
        private readonly GameEvents _events;

        public ScriptHost(IScriptWorld world, LocalPlayer player, GameState state, HeroIdentity hero, GameTexts texts, GameTables tables,
            HudMessages messages, ProtoLibrary protos, Packs packs, Cutscenes cutscenes, ScriptEffects effects, AudioService audio,
            GameEvents events)
        {
            _world = world;
            _player = player;
            _state = state;
            _hero = hero;
            _texts = texts;
            _tables = tables;
            _messages = messages;
            _protos = protos;
            _packs = packs;
            _cutscenes = cutscenes;
            _effects = effects;
            _audio = audio;
            _events = events;
        }

        private static WorldObject Object(object operand) => operand is WorldObject obj && obj ? obj : null;

        private static WorldObject Npc(object operand) => Object(operand) is WorldObject obj && obj.Type == ObjectType.Npc ? obj : null;

        private static WorldObject Being(object operand)
            => Object(operand) is WorldObject obj && (obj.Type == ObjectType.Pc || obj.Type == ObjectType.Npc) ? obj : null;

        private static Critter Critter(object operand) => Object(operand)?.EnsureCritter();

        private bool IsPlayer(object operand) => Object(operand) is WorldObject obj && obj == _world.Player;

        // ---- the player's story ----

        /// <summary><c>SAT_ADD_REPUTATION</c>.</summary>
        public void AddReputation(object obj, int reputation) => _player.Character?.Story.AddReputation(reputation);

        /// <summary><c>SAT_REMOVE_REPUTATION</c>.</summary>
        public void RemoveReputation(object obj, int reputation) => _player.Character?.Story.RemoveReputation(reputation);

        public void AddBlessing(object obj, int bless) => AddMark(bless, isBlessing: true);
        public void RemoveBlessing(object obj, int bless) => RemoveMark(bless, isBlessing: true);
        public void AddCurse(object obj, int curse) => AddMark(curse, isBlessing: false);
        public void RemoveCurse(object obj, int curse) => RemoveMark(curse, isBlessing: false);

        // bless_add, curse_add: only a player has them. The story keeps the number and the hour, for the logbook; what the entry
        // changes lies on the character as an effect that lasts for good.
        private void AddMark(int number, bool isBlessing)
        {
            if (!(_player.Character is PlayerCharacter hero)) return;
            long now = Calendar?.TotalMs ?? 0;
            if (!(isBlessing ? hero.Story.AddBlessing(number, now) : hero.Story.AddCurse(number, now))) return; // has it already
            if (_tables.BuildMarkEffect(number, isBlessing) is Effect effect) hero.Effects.Add(effect);
            _messages.Show(_messages.Mark(number, isBlessing)); // bless.c:173-181, curse.c:172-180
        }

        // One effect goes with the mark (effect_remove_one_typed).
        private void RemoveMark(int number, bool isBlessing)
        {
            if (!(_player.Character is PlayerCharacter hero)) return;
            if (!(isBlessing ? hero.Story.RemoveBlessing(number) : hero.Story.RemoveCurse(number))) return;
            int effect = _tables.Marks(isBlessing)?.Get(number)?.EffectNum ?? 0;
            if (effect > 0) hero.Effects.RemoveFirstById(effect);
        }

        /// <summary><c>SAT_GIVE_QUEST_XP</c>: only a player is paid (<c>critter_give_xp</c>). A missing operand stands for the
        /// player.</summary>
        public void GiveQuestXp(object obj, int xpLevel)
        {
            if (!(obj is WorldObject who) || who.Type == ObjectType.Pc) _world.AwardQuestXp(xpLevel);
        }

        /// <summary><c>SAT_MARK_MAP_LOCATION</c>. <c>area_set_known</c> does nothing for anybody but the local player
        /// (area.c:424-436): a script that an NPC set off marks nothing.</summary>
        public void MarkMapLocation(object pc, int area)
        {
            if (!IsPlayer(pc)) return;
            _player.Character?.Story.MarkAreaKnown(area);
            Debug.Log($"[Script] mark map location: area {area} known.");
        }

        /// <summary><c>SAT_SET_RUMOR</c>.</summary>
        public void SetRumor(object pc, int rumor) => _player.Character?.Story.SetRumorKnown(rumor);

        /// <summary><c>SAT_QUELL_RUMOR</c>: for everybody, but only when the player sets it off.</summary>
        public void QuellRumor(object pc, int rumor)
        {
            if (IsPlayer(pc)) _state?.SetRumorQuelled(rumor);
        }

        /// <summary><c>SAT_GRANT_ONE_FATE_POINT</c>, for a player only.</summary>
        public void GrantFatePoint(object obj)
        {
            if (IsPlayer(obj) && _player.Character is PlayerCharacter pc) pc.Story.FatePoints++;
        }

        /// <summary><c>SAT_QUEUE_NEWSPAPER</c>: the 25 papers that the newsboys sell.</summary>
        public void QueueNewspaper(int num, bool priority) => _state?.Newspapers.Enqueue(num, priority);

        // ---- creatures ----

        public void ActionMoveTo(object obj, int x, int y, bool run) => _world.ActionMoveTo(obj, x, y, run);
        public void ActionWaitForLeader(object obj) => _world.ActionWaitForLeader(obj);

        public void ActionUseItem(object source, object item, object target, int skill, int modifier)
            => _world.ActionUseItem(source, item, target, skill, modifier);

        public void ActionStealCoins(object thief, object victim) => _world.ActionStealCoins(thief, victim);

        /// <summary><c>SAT_CRITTER_FOLLOWS</c>.</summary>
        public void CritterFollow(object obj) => CritterFollow(obj, _world.Player);

        public void CritterFollow(object follower, object leader)
        {
            if (Critter(follower) is NpcCharacter npc) _world.FollowCritter(npc, leader as WorldObject, force: true);
        }

        /// <summary><c>SAT_CRITTER_DISBANDS</c>.</summary>
        public void CritterDisband(object obj)
        {
            if (Critter(obj) is NpcCharacter npc) _world.DisbandFollower(npc);
        }

        /// <summary><c>SAT_ATTACK</c>, <c>ai_attack</c> with the flag 2 (script.c:1774, retail 0x447D95): the NPC goes for the
        /// other as if it had been struck by it. Nobody is called to help before the first blow. A player who is sent only
        /// stops hiding.</summary>
        public void Attack(object attacker, object target)
        {
            if (Being(attacker) is WorldObject being && Being(target) is WorldObject enemy) _world.TurnOn(being, enemy);
        }

        public void StopAttacking(object obj) => _world.StopAttacking(obj);

        /// <summary><c>SAT_KILL</c>, <c>critter_kill</c>: the script of the dying and the death run, but nobody gets anything for
        /// it.</summary>
        public void Kill(object obj)
        {
            if (Object(obj) is WorldObject critter && !critter.IsDead) _world.Kill(critter);
        }

        /// <summary><c>SAT_DAMAGE</c>.</summary>
        public void Damage(object obj, int amount, int type, object attacker = null) => Hurt(obj, amount, type, attacker, ignoresResistance: false);

        /// <summary><c>SAT_APPLY_UNRESISTABLE_DAMAGE</c>.</summary>
        public void DamageUnresistable(object obj, int amount, int type, object attacker = null)
            => Hurt(obj, amount, type, attacker, ignoresResistance: true);

        // script.c gives the damage no attacker (documentation_unity/gameplay-options.md, CreditScriptedKills). Whom the option names gets
        // the kill, but does not deal the damage: the difficulty does not scale it.
        private void Hurt(object obj, int amount, int type, object attacker, bool ignoresResistance)
        {
            if (!(Object(obj) is WorldObject victim)) return;
            var damage = new int[Weapon.DamageTypeCount];
            damage[type >= 0 && type < DamageTypes.Length ? DamageTypes[type] : 0] = amount;
            if (!(victim.EnsureCritter() is Critter critter))
            {
                _world.DamageObstacle(victim, damage, ignoresResistance);
                return;
            }

            WorldObject credit = _world.CreditsScriptedKills ? attacker as WorldObject : null;
            CombatStats.ApplyDamage(critter, damage, credit ? credit.EnsureCritter() : null, ignoreResistance: ignoresResistance, creditOnly: true);
            if (CombatStats.IsDead(critter)) _world.DieOfDamage(victim, credit);
        }

        /// <summary><c>SAT_HEAL_HP</c>.</summary>
        public void HealHp(object obj, int amount)
        {
            if (Critter(obj) is Critter critter) critter.Stats.HpDamage = Mathf.Max(0, critter.Stats.HpDamage - amount);
        }

        /// <summary><c>SAT_HEAL_FATIGUE</c>.</summary>
        public void HealFatigue(object obj, int amount)
        {
            if (Critter(obj) is Critter critter) critter.Stats.FatigueDamage = Mathf.Max(0, critter.Stats.FatigueDamage - amount);
        }

        public void HealPoison(object obj, int amount)
        {
            if (Critter(obj) is Critter critter) critter.Stats.PoisonLevel = Mathf.Max(0, critter.Stats.PoisonLevel - amount);
        }

        /// <summary><c>SAT_ADJUST_GOLD</c>.</summary>
        public void AdjustGold(object obj, int amount)
        {
            if (obj is WorldObject who && who.Critter != null) who.Critter.Gold = Mathf.Max(0, who.Critter.Gold + amount);
        }

        /// <summary><c>SAT_ADJUST_STAT</c>, <c>stat_base_set(get + delta)</c>. The two scripts of the game that do it change an
        /// alignment: Virgil takes on the player's when he begins to fight, and the Bangellian Scourge costs whoever strikes with
        /// it 200.</summary>
        public void AdjustStat(object obj, int stat, int delta)
        {
            if (!(Critter(obj) is Critter critter)) return;
            if (stat == StatLevels.MagickPoints || stat == StatLevels.TechPoints)
            {
                int points = stat == StatLevels.MagickPoints ? critter.BaseMagickPoints : critter.BaseTechPoints;
                critter.SetAptitudePoints(stat, (int)Math.Clamp((long)points + delta, 0, MostAptitudePoints));
                return;
            }

            if (stat == StatLevels.Alignment)
            {
                SkillActions.SetBaseAlignment(critter, SkillActions.BaseAlignment(critter) + delta);
                return;
            }

            if (stat < 0 || stat >= CritterStats.BasicCount) return;
            critter.Stats.SetBase((Stat)stat, Mathf.Clamp(critter.Stats.Base((Stat)stat) + delta, 1, 20));
            critter.Stats.RecalculateDerived();
        }

        /// <summary><c>SAT_ADD_EFFECT</c>: an entry of <c>rules/effect.mes</c>.</summary>
        public void AddEffect(object obj, int effectNum, int cause)
        {
            if (!(obj is WorldObject who) || !Interaction.IsCreature(who) || !(who.EnsureCritter() is Critter critter)) return;
            Effect effect = _tables.BuildEffect(effectNum, $"Effect {effectNum}", (EffectCause)cause);
            if (effect != null) critter.Effects.Add(effect);
            else Debug.Log($"[Script] ADD_EFFECT {effectNum}: no parseable modifiers in effect.mes.");
        }

        /// <summary><c>SAT_REMOVE_EFFECT</c>: the first of them, if there are several.</summary>
        public void RemoveEffect(object obj, int effectNum)
        {
            if (obj is WorldObject who && who.Critter != null) who.Critter.Effects.RemoveFirstById(effectNum);
        }

        public void AdjustReaction(object npc, object pc, int delta) => _world.AdjustReaction(npc, pc, delta);

        /// <summary><c>SAT_SET_FACTION</c>.</summary>
        public void SetFaction(object obj, int faction)
        {
            if (Npc(obj) is WorldObject npc) npc.Faction = faction;
        }

        /// <summary><c>SAT_SET_AUTOLEVEL_SCHEME</c>.</summary>
        public void SetAutolevelScheme(object obj, int scheme)
        {
            if (Object(obj) is WorldObject critter) critter.AutoLevelScheme = scheme;
        }

        /// <summary><c>SAT_SET_DAY_STANDPOINT</c>, <c>SAT_SET_NIGHT_STANDPOINT</c> and their <c>_EX</c>, which name the map
        /// too.</summary>
        public void SetStandpoint(object obj, bool night, int x, int y, int? map = null)
        {
            if (!(obj is WorldObject npc) || npc.Type != ObjectType.Npc) return;
            long location = ((long)x & 0xFFFFFFFFL) | ((long)y << 32); // location_make
            if (night) npc.StandpointNight = location;
            else npc.StandpointDay = location;
            if (map.HasValue) npc.TeleportMap = map.Value;
        }

        /// <summary><c>SAT_ACTION_BECOME_PRONE</c>.</summary>
        public void BecomeProne(object obj)
        {
            if (Object(obj) is WorldObject critter && !critter.IsDead && critter.EnsureCritter() != null) _world.HoldDown(critter);
        }

        public void PerformAnimation(object obj, int anim) => _world.PerformAnimation(obj, anim);
        public void SetRotation(object obj, int rotation) => _world.SetRotation(obj, rotation);

        // ---- magick ----

        /// <summary><c>SAT_CAST_SPELL</c>.</summary>
        public void CastSpell(object source, int spell, object target) => CastSpellWithOptions(source, spell, target, false, false);

        /// <summary><c>SAT_CAST_SPELL_ON</c>: nobody casts it.</summary>
        public void CastSpellOn(object source, int spell, object target) => CastSpellWithOptions(null, spell, target, true, false);

        /// <summary>A spell that costs no fatigue.</summary>
        public void CastSpellFree(object source, int spell, object target) => CastSpellWithOptions(source, spell, target, true, false);

        public void CastSpellWithOptions(object source, int spell, object target, bool free, bool unresistable)
            => _world.CastSpellWithOptions(source, spell, target, free, unresistable);

        /// <summary><c>SAT_STOP_SPELL</c>, <c>magictech_stop_spell</c>.</summary>
        public void StopSpell(int spell, object obj)
        {
            if (Object(obj) is WorldObject target) Casting.Maintenance?.StopSpell(target, spell);
        }

        /// <summary><c>SAT_GIVE_SPELL_MASTERY_IN_COLLEGE</c>.</summary>
        public void GiveSpellMastery(object obj, int college) => Object(obj)?.TryGrantSpellMastery(college);

        // ---- things ----

        /// <summary><c>SAT_TOGGLE_OPEN_CLOSED</c>.</summary>
        public void TogglePortal(object obj)
        {
            if (obj is WorldObject portal && portal.Type == ObjectType.Portal) _world.TogglePortal(portal);
        }

        public void SetLocked(object obj, bool locked) => _world.SetLocked(obj, locked);

        /// <summary><c>SAT_TOGGLE_STATE</c>: a thing that is switched off is not there.</summary>
        public void ToggleOff(object obj)
        {
            if (obj is WorldObject thing) _world.SwitchOff(thing, !thing.Off);
        }

        public void DestroyObject(object obj) => _world.DestroyObject(obj);
        public object TransformToProto(object obj, int basicPrototype) => _world.TransformToProto(obj, basicPrototype);
        public void CreateObject(int basicPrototype, object nearObj) => _world.CreateObject(basicPrototype, nearObj);
        public void CreateItem(int proto, object parent) => _world.CreateItem(proto, parent);

        /// <summary><c>SAT_TRANSFER_ITEM</c>: the first thing of that name changes hands.</summary>
        public void TransferItemNamed(int nameId, object from, object to)
        {
            if (!(from is WorldObject giver) || !(to is WorldObject taker)) return;
            WorldObject item = FindItemNamed(giver, nameId);
            if (item && _packs.Transfer(item, taker)) _events?.Items.RaiseMoved(item, taker, ItemMove.PickUp);
        }

        /// <summary><c>SAT_DESTROY_ITEM_NAMED</c>.</summary>
        public void DestroyItemNamed(int nameId, object holder)
        {
            WorldObject item = FindItemNamed(holder as WorldObject, nameId);
            if (item) _world.DestroyObject(item);
        }

        // An instance without a name has the prototype's (OBJ_F_NAME).
        private static WorldObject FindItemNamed(WorldObject holder, int nameId)
            => holder && holder.Inventory != null ? holder.Inventory.Find(item => item && item.NameIndex == nameId) : null;

        /// <summary><c>SAT_TOGGLE_ITEM_INVENTORY_DISPLAY</c>.</summary>
        public void ToggleItemNoDisplay(object obj)
        {
            if (Object(obj) is WorldObject item && Interaction.IsItemType(item.Type)) item.ItemFlags ^= NoDisplay;
        }

        /// <summary><c>SAT_DRAIN_CHARGES</c>, <c>item_ammo_transfer(…, NULL, …)</c>: cells of a charged thing.</summary>
        public void DrainCharges(object obj, int qty)
        {
            if (obj is WorldObject holder && qty > 0) SpellResources.ConsumeCells(holder, qty);
        }

        /// <summary><c>SAT_TOGGLE_INVULNERABILITY</c>.</summary>
        public void ToggleInvulnerable(object obj)
        {
            if (!(Object(obj) is WorldObject thing)) return;
            thing.Invulnerable = !thing.Invulnerable;
            thing.ObjectFlags = thing.Invulnerable ? thing.ObjectFlags | Invulnerable : thing.ObjectFlags & ~Invulnerable;
        }

        /// <summary><c>SAT_RENAME</c>: a name is a line of the descriptions.</summary>
        public void Rename(object obj, int nameId)
        {
            if (!(Object(obj) is WorldObject thing)) return;
            thing.NameIndex = nameId;
            if (_texts.Description(nameId) is string name) thing.DisplayName = name;
        }

        /// <summary><c>SAT_CHANGE_ART_NUM</c>, <c>tig_art_num_set</c>. Without a picture of the new number the old one stays
        /// (<c>tig_art_exists</c>).</summary>
        public void ChangeArtNum(object obj, int num)
        {
            if (!(obj is WorldObject thing) || num < 0) return;
            uint before = thing.ArtId;
            uint after = ArtId.NumSet(before, (uint)num);
            if (after == 0 || after == before) return;
            thing.ArtId = after;
            Sprite picture = thing.Redraw();
            if (picture && thing.View) thing.View.sprite = picture;
            else thing.ArtId = before;
            thing.IndexedWorld?.NoteFixture(thing);
        }

        /// <summary><c>SAT_SET_WRITTEN_START</c>: which page a book or a note opens on.</summary>
        public void SetWrittenStart(object obj, int start)
        {
            if (obj is WorldObject text && text.Type == ObjectType.Written) text.WrittenStartLine = start;
        }

        public void ToggleMonsterGenerator(int id) => _world.ToggleMonsterGenerator(id);

        // ---- the place ----

        public void Teleport(object obj, int mapId, int x, int y) => _world.Teleport(obj, mapId, x, y);
        public void ToggleSectorBlocked(int x, int y) => _world.ToggleSectorBlocked(x, y);
        public void UnfogTownmap(int map) => _world.UnfogTownmap(map);

        // ---- scripts and what they say ----

        public object[] ResolveFocus(int sfoType, int sfoValue, ScriptContext ctx) => _world.ResolveFocus(sfoType, sfoValue, ctx);
        public ScriptFile GetScript(int num) => _world.GetScript(num);
        public void RunObjectScript(object triggerer, object attachee, int sap, int line) => _world.RunObjectScript(triggerer, attachee, sap, line);
        public void SetSapScript(object obj, int sap, int num) => _world.SetSapScript(obj, sap, num);

        public void ScheduleScriptCall(int scriptNum, int line, object triggerer, object attachee, int seconds, bool atTimeOfDay)
            => _world.ScheduleScriptCall(scriptNum, line, triggerer, attachee, seconds, atTimeOfDay);

        public void RemoveScriptCall(int scriptNum, object attachee) => _world.RemoveScriptCall(scriptNum, attachee);

        public void StartDialog(object obj, int dialogLine, int scriptNum, int scriptLine) => _world.StartDialog(obj, dialogLine, scriptNum, scriptLine);

        /// <summary><c>SAT_FLOAT_LINE</c>: a line of the script's own dialogue over somebody's head.</summary>
        public void FloatLine(object obj, int scriptNum, int lineNum) => _world.SayLine(obj as WorldObject, scriptNum, lineNum);

        /// <summary><c>SAT_PRINT_LINE</c>: the same in the message window. A script with nothing attached prints nothing
        /// (<c>script_print_line</c>, script.c:2958).</summary>
        public void PrintLine(object obj, int scriptNum, int lineNum, int messageKind)
        {
            if (Object(obj) is WorldObject attachee) _world.PrintLine(attachee, scriptNum, lineNum, messageKind);
        }

        public void FloatNewspaperHeadline(object npc) => _world.FloatNewspaperHeadline(npc);
        public void ShowWritten(object pc, int writtenType, int num) => _world.ShowWritten(pc, writtenType, num);
        public void StartSchematicUi(object crafter) => _world.StartSchematicUi(crafter);

        // ---- pictures and sounds ----

        /// <summary><c>SAT_PLAY_SOUND</c>: from nowhere.</summary>
        public void PlaySound(int soundId)
        {
            if (!_cutscenes.Postpones(() => PlaySound(soundId)) && _audio) _audio.PlayUi(soundId);
        }

        /// <summary><c>SAT_PLAY_SOUND_ON</c>: from where somebody stands.</summary>
        public void PlaySoundOn(int soundId, object obj)
        {
            if (!_cutscenes.Postpones(() => PlaySoundOn(soundId, obj)) && Object(obj) is WorldObject source && _audio)
                _audio.PlayAt(soundId, source.transform.position);
        }

        /// <summary><c>SAT_PLAY_SOUND_SCHEME</c>.</summary>
        public void PlaySoundScheme(int musicScheme, int ambientScheme) => _world.SetScheme(musicScheme, ambientScheme);

        public void PlaySpellEyeCandy(object obj, int fx) => _effects.PlayOfSpell(obj as WorldObject, fx);
        public void StopSpellEyeCandy(object obj, int fx) => _effects.StopOfSpell(obj as WorldObject, fx);
        public void PlayScriptEyeCandy(object obj, int num) => _effects.Play(obj as WorldObject, num);
        public void StopScriptEyeCandy(object obj, int num) => _effects.Stop(obj as WorldObject, num);

        public void Fade(int seconds, int soundId, int movieId, int delaySeconds) => _world.Fade(seconds, soundId, movieId, delaySeconds);

        public void FadeAndTeleport(int seconds, int soundId, int movieId, object obj, int mapId, int x, int y)
            => _world.FadeAndTeleport(seconds, soundId, movieId, obj, mapId, x, y);

        public void QueueSlide(int slide) => _world.QueueSlide(slide);
        public void EndGameAndPlaySlides() => _world.EndGameAndPlaySlides();
    }
}
