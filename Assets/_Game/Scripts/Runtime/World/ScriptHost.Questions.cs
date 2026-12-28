using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // The conditions (SCT_*) and the actions that only read (SAT_GET_*).
    public sealed partial class ScriptHost
    {
        private const int NothingNear = 9999;
        private const int DumbIntelligence = 4; // LOW_INTELLIGENCE (stat.h)
        private const int Unarmed = 1; // TIG_ART_WEAPON_TYPE_UNARMED

        // ---- the clock ----

        private GameCalendar Calendar => _world.Clock ? _world.Clock.Calendar : null;

        /// <summary><c>SCT_DAYTIME</c>, <c>game_time_is_day</c>: from 6 to 18 o'clock.</summary>
        public bool IsDaytime() => !_world.Clock || _world.Clock.IsDay;

        public int GetCurrentHour() => Calendar?.Hour ?? 0;
        public int GetCurrentMinute() => Calendar?.Minute ?? 0;
        public int GetHoursSinceStartup() => Calendar is GameCalendar now ? now.Hour + 24 * now.Days : 0;

        /// <summary>The first day is 1 (timeevent.c:259).</summary>
        public int GetDaySinceStartup() => (Calendar?.Days ?? 0) + 1;

        // ---- where ----

        public bool HasNearbyPlayer(object triggerer) => _world.HasNearbyPlayer(triggerer);

        /// <summary><c>SAT_GET_LOCATION</c>: the tile, counted over the whole map.</summary>
        public (int x, int y) GetLocation(object obj)
        {
            if (!(obj is WorldObject body)) return (0, 0);
            Vector2Int tile = _world.GlobalTileOf(body);
            return (tile.x, tile.y);
        }

        /// <summary><c>SAT_DISTANCE_BETWEEN</c>, <c>object_dist</c>. Far away when one of the two is missing.</summary>
        public int DistanceBetween(object a, object b)
        {
            if (!(a is WorldObject first) || !(b is WorldObject second)) return NothingNear;
            return Distance(_world.GlobalTileOf(first), _world.GlobalTileOf(second));
        }

        private static int Distance(Vector2Int a, Vector2Int b) => Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));

        /// <summary><c>SCT_OBJ_IS_AT_LOCATION</c>.</summary>
        public bool IsAtTile(object obj, int x, int y) => Object(obj) is WorldObject body && _world.GlobalTileOf(body) == new Vector2Int(x, y);

        /// <summary><c>SCT_OBJ_WITHIN_RANGE</c>.</summary>
        public bool IsWithinRange(object obj, int x, int y, int range)
            => Object(obj) is WorldObject body && Distance(_world.GlobalTileOf(body), new Vector2Int(x, y)) <= range;

        /// <summary><c>SAT_GET_AREA</c>, <c>area_of_object</c> (script.c:2260, retail call at 0x449484).</summary>
        public int GetArea(object obj) => Object(obj) is WorldObject body ? _world.AreaOfObject(body) : 0;

        public bool SectorIsBlocked(int x, int y) => _world.SectorIsBlocked(x, y);
        public int GetScrollDistance() => _world.GetScrollDistance();

        // ---- anything ----

        /// <summary><c>OBJ_F_TYPE</c>, -1 for nothing.</summary>
        public int GetObjectType(object obj) => obj is WorldObject thing ? (int)thing.Type : -1;

        /// <summary><c>SCT_OBJ_IS_NAMED</c>: its own name or that of its prototype.</summary>
        public bool IsNamed(object obj, int name)
            => obj is WorldObject thing && (thing.NameIndex == name || _protos.Get(thing.PrototypeNumber)?.NameIndex == name);

        /// <summary><c>SCT_OBJ_IS_SWITCHED_OFF</c>.</summary>
        public bool IsSwitchedOff(object obj) => obj is WorldObject thing && thing.Off;

        public bool IsInvulnerable(object obj) => Object(obj) is WorldObject thing && thing.Invulnerable;
        public bool IsBusted(object obj) => Object(obj) is WorldObject thing && ObjectBreakage.IsBusted(thing);
        public bool MonsterGeneratorDisabled(int id) => _world.MonsterGeneratorDisabled(id);

        // ---- doors and chests ----

        /// <summary><c>SCT_OBJ_IS_OPEN</c>.</summary>
        public bool IsOpen(object obj) => obj is WorldObject portal && portal.Type == ObjectType.Portal && portal.IsOpen;

        /// <summary><c>SCT_CAN_OPEN_PORTAL</c>, by the rules for somebody who walks through: the script of the lock, its side and
        /// the keys of the party.</summary>
        public bool CanOpenPortal(object actor, object portal, int direction)
            => _world.MayUnlockPortal(actor as WorldObject, portal as WorldObject, direction);

        /// <summary><c>SCT_OBJ_CAN_OPEN_CONTAINER</c>, <c>ai_attempt_open_container</c> (script.c:1002).</summary>
        public bool CanOpenContainer(object actor, object container)
            => container is WorldObject chest && chest.Type == ObjectType.Container && _world.MayOpenContainer(actor as WorldObject, chest);

        // ---- creatures ----

        /// <summary><c>SCT_OBJ_IS_DEAD</c>. Whoever is about to die counts too.</summary>
        public bool IsDead(object obj) => obj is WorldObject body && (body.IsDead || _world.IsDying(body));

        /// <summary><c>SCT_OBJ_IS_IN_COMBAT</c>: it has taken up its stance.</summary>
        public bool IsInCombat(object obj) => Object(obj) is WorldObject body && body.IsInCombat;

        /// <summary><c>SCT_OBJ_CAN_SEE_OBJ</c>, <c>ai_can_see</c> (script.c:1069).</summary>
        public bool CanSeeObj(object observer, object target)
            => Object(observer) is WorldObject who && Object(target) is WorldObject whom && AiKos.SeeShortfall(who, whom, _world) == 0;

        /// <summary><c>SCT_OBJ_CAN_HEAR_OBJ</c>, <c>ai_can_hear</c> at normal loudness (script.c:1080).</summary>
        public bool CanHearObj(object listener, object source)
            => Object(listener) is WorldObject who && Object(source) is WorldObject whom
               && AiKos.HearShortfall(who, whom, _world, AiKos.LoudnessNormal) == 0;

        /// <summary><c>SCT_OBJ_IS_ANIMAL</c>.</summary>
        public bool IsAnimal(object obj) => HasProtoFlag(obj, WorldObject.OcfAnimal);

        /// <summary><c>SCT_OBJ_IS_UNDEAD</c>.</summary>
        public bool IsUndead(object obj) => HasProtoFlag(obj, WorldObject.OcfUndead);

        private bool HasProtoFlag(object obj, int flag)
            => obj is WorldObject npc && npc.Type == ObjectType.Npc && ((_protos.Get(npc.PrototypeNumber)?.CritterFlags ?? 0) & flag) != 0;

        /// <summary><c>SCT_OBJ_IS_MONSTER_OF_TYPE</c>, by its picture.</summary>
        public bool IsMonsterOfType(object obj, int specie) => obj is WorldObject body && ArtId.MonsterSpecie(body.ArtId) == specie;

        /// <summary><c>SCT_OBJ_FOLLOWING_PC</c>.</summary>
        public bool IsFollowingPc(object obj) => _world.Player && IsFollowingPc(obj, _world.Player);

        public bool IsFollowingPc(object obj, object leader) => _world.LeaderOf(obj as WorldObject) == leader as WorldObject;

        /// <summary>It waits where it was told to.</summary>
        public bool IsWaitingForLeader(object obj) => Npc(obj) is WorldObject npc && (npc.NpcFlags & WorldObject.OnfAiWaitHere) != 0;

        public bool IsJilted(object obj) => Npc(obj) is WorldObject npc && (npc.NpcFlags & WorldObject.OnfJilted) != 0;
        public bool HasSurrendered(object obj) => Object(obj) is WorldObject body && body.HasSurrendered;

        public bool IsProwling(object obj)
            => Object(obj) is WorldObject body && Interaction.IsCreature(body) && (body.CritterFlags & WorldObject.OcfConcealed) != 0;

        public bool HasBadAssociates(object obj) => Object(obj) is WorldObject body && _world.HasBadAssociates(body);
        public bool HasMaximumFollowers(object obj) => Object(obj) is WorldObject body && _world.HasMaximumFollowers(body);

        /// <summary><c>SCT_OBJ_MET_PC_BEFORE</c>, <c>reaction_met_before</c>. Whom nobody has spoken to has no creature yet.</summary>
        public bool HasMetPc(object obj) => obj is WorldObject body && body.Critter is NpcCharacter npc && npc.Met;

        /// <summary><c>SCT_OBJ_IS_IN_DIALOG</c>.</summary>
        public bool IsInDialog(object obj)
            => _world.DialogSpeaker && obj is WorldObject body && (body == _world.DialogSpeaker || body == _world.Player);

        public int GetReaction(object npc, object pc) => _world.GetReaction(npc, pc);

        public int GetFaction(object obj) => Npc(obj) is WorldObject npc ? npc.Faction : 0;
        public int GetOrigin(object obj) => Npc(obj) is WorldObject npc ? npc.Origin : 0;
        public int GetSocialClass(object obj) => Npc(obj) is WorldObject npc ? npc.SocialClass : 0;

        public (int current, int max) GetHitPoints(object obj)
            => Critter(obj) is Critter critter ? (critter.Stats.Hp, critter.Stats.MaxHp) : (0, 0);

        public (int current, int max) GetFatiguePoints(object obj)
            => Critter(obj) is Critter critter ? (critter.Stats.Fatigue, critter.Stats.MaxFatigue) : (0, 0);

        /// <summary><c>SAT_GET_STAT</c> (script.c:1746): any of the 28. Alone here a creature the original calls dumb has an
        /// intelligence of 1 (<c>critter_is_dumb</c>, 0x45FC00).</summary>
        public int GetStat(object obj, int stat)
        {
            int level = StatLevels.Of(obj, stat);
            return stat == StatLevels.Intelligence && level > DumbIntelligence && Critter(obj) is PlayerCharacter && _hero.IsDumb ? 1 : level;
        }

        /// <summary><c>SAT_GET_SKILL</c>: the level from 0 to 20. The first twelve are the basic skills, the others those of
        /// technology.</summary>
        public int GetSkill(object obj, int skill)
        {
            if (!(obj is WorldObject body) || body.Critter == null) return 0;
            if (skill >= 0 && skill < 12) return Advancement.SkillLevel(body.Critter, (BasicSkill)skill);
            return skill >= 12 && skill < 16 ? Advancement.SkillLevel(body.Critter, (TechSkill)(skill - 12)) : 0;
        }

        // ---- the player's story ----

        /// <summary><c>SCT_RUMOR_KNOWN</c>, for a player only.</summary>
        public bool RumorKnown(object obj, int rumorId)
            => obj is WorldObject body && body == _world.Player && (_player.Character?.Story.RumorKnown(rumorId) ?? false);

        public bool RumorQuelled(int rumorId) => _state?.RumorQuelled(rumorId) ?? false;
        public bool HasBlessing(object obj, int id) => StoryOf(obj)?.HasBlessing(id) ?? false;
        public bool HasCurse(object obj, int id) => StoryOf(obj)?.HasCurse(id) ?? false;
        public bool HasReputation(object obj, int id) => StoryOf(obj)?.HasReputation(id) ?? false;

        private static CharacterStory StoryOf(object obj)
            => Object(obj) is WorldObject body && body.Type == ObjectType.Pc ? (body.Critter as PlayerCharacter)?.Story : null;

        // ---- magick ----

        /// <summary><c>SCT_KNOWS_SPELL</c>.</summary>
        public bool KnowsSpell(object obj, int spell) => Object(obj) is WorldObject body && body.KnowsSpell(spell);

        public int GetSpellMastery(object obj) => Object(obj) is WorldObject body ? body.SpellMastery : -1;
        public uint GetSpellFlags(object obj) => Object(obj) is WorldObject body ? body.SpellFlags : 0;

        public bool IsInfluencedBySpell(object obj, int spellId)
            => Object(obj) is WorldObject body && (Casting.Maintenance?.IsInfluencedBySpell(body, spellId) ?? false);

        // ---- things in a pack ----

        /// <summary><c>SCT_HAS_GOLD</c>.</summary>
        public int GetGold(object obj) => (obj as WorldObject)?.Critter?.Gold ?? 0;

        /// <summary><c>item_find_by_name</c>, by the name the thing goes by, its own before that of its prototype.</summary>
        public bool HasItemNamed(object obj, int nameId) => FindItemNamed(obj as WorldObject, nameId);

        /// <summary><c>SCT_OBJ_IS_WIELDING_ITEM</c>: on any slot of the body.</summary>
        public bool IsWieldingItemNamed(object obj, int nameId)
            => obj is WorldObject body && body.Inventory != null
               && body.Inventory.Exists(item => item && EquipmentSlots.IsWornLoc(item.InvLocation) && item.NameIndex == nameId);

        public bool ItemsAreBeingRewielded() => _packs.IsRewielding;

        public bool IsIdentified(object obj)
            => Object(obj) is WorldObject item && Interaction.IsItemType(item.Type) && NpcItemServices.IsIdentified(item);

        /// <summary><c>SAT_GET_MAGICTECH_ADJUSTMENT</c>: what the aptitude of the target takes from the thing's effect
        /// (<c>sub_461620</c>, item.c).</summary>
        public int MagictechAdjustmentRatio(object item, object source, object target)
            => item is WorldObject thing && source is WorldObject user && target is WorldObject victim
                ? ItemPower.AdjustmentRatio(thing.ItemComplexity, AptitudeOf(user), AptitudeOf(victim)) : 0;

        /// <summary><c>SAT_GET_MAGICTECH_ADJUSTMENT_EX</c>: how much of the thing's power its user brings out
        /// (<c>item_effective_power_ratio</c>, item.c), in percent.</summary>
        public int ItemEffectivePowerRatio(object item, object source)
            => item is WorldObject thing && source is WorldObject user ? ItemPower.EffectivePowerRatio(thing.ItemComplexity, AptitudeOf(user)) : 100;

        // None for what is no creature: the original asks for the type.
        private static int? AptitudeOf(WorldObject body)
            => body.Type == ObjectType.Npc || body.Type == ObjectType.Pc ? body.Critter?.MagickAptitude ?? 0 : (int?)null;

        /// <summary><c>SAT_GET_ARMOR</c>: the armour that the creature's picture shows.</summary>
        public int GetArmorAppearance(object obj)
        {
            if (!(Object(obj) is WorldObject body)) return 0;
            int type = ArtId.Type(body.ArtId);
            return type == ArtId.TypeCritter ? (int)((body.ArtId >> 20) & 0xF) : type == ArtId.TypeMonster ? (int)((body.ArtId >> 20) & 0x7) : 0;
        }

        /// <summary><c>SAT_GET_ARMOR_COVERAGE</c>, <c>item_armor_coverage</c>: from the number of its picture in the
        /// pack.</summary>
        public int GetArmorCoverage(object obj)
        {
            if (!(Object(obj) is WorldObject armor) || armor.Type != ObjectType.Armor) return -1;
            return (int)((ArtId.WithItemDisposition(armor.ArtId, ArtId.ItemDispositionInventory) >> 14) & 0x7);
        }

        /// <summary><c>SAT_GET_WEAPON_TYPE</c>: from the picture of the weapon in hand.</summary>
        public int GetWeaponType(object obj)
        {
            WorldObject weapon = Object(obj) is WorldObject body && body.Inventory != null
                ? body.Inventory.Find(item => item && item.Type == ObjectType.Weapon && item.InvLocation == EquipmentSlots.LocOf(EquipmentSlots.Weapon)) : null;
            return weapon ? (int)((weapon.ArtId >> 6) & 15) : Unarmed;
        }
    }
}
