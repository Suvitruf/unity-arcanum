using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Art;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Makes the things of the scene: of a record of the map, or of a prototype alone. What comes out carries the values of
    /// the game's data and its picture, and nothing else knows of it yet. Whoever asked for it lays the save over it and
    /// puts it into the world.
    /// </summary>
    public sealed class ObjectBuilder : IObjectPictures
    {
        private const float PixelsPerUnit = ArcanumSectorDemo.PixelsPerUnit;
        private const int OF_Off = 0x2;                     // OBJ_F_FLAGS bit: object is switched off (hidden)
        private const int OF_Invulnerable = 0x400000;       // OBJ_F_FLAGS bit: damage-immune (obj_flags.h:33)
        private const int OF_ClickThrough = 0x800;          // OBJ_F_FLAGS bit: cursor ignores it (trees, ground clutter)
        private const int OSCF_NoAutoAnimate = 0x1;         // OBJ_F_SCENERY_FLAGS bit: frames are STATES, don't loop them

        /// <summary>Every point of a thing that a script can hang on.</summary>
        internal static readonly Sap[] AttachmentPoints = (Sap[])Enum.GetValues(typeof(Sap));

        private readonly ProtoLibrary _protos;
        private readonly GameTexts _texts;
        private readonly ObjectArt _pictures;
        private readonly ArtCache _art;
        private readonly WorldMaterials _materials;
        private readonly WorldLight _light;
        private readonly SunShadows _sunShadows;
        private readonly Func<bool> _isAnimated;

        /// <param name="isAnimated">Whether scenery of several frames plays them.</param>
        public ObjectBuilder(ProtoLibrary protos, GameTexts texts, ObjectArt pictures, ArtCache art,
            WorldMaterials materials, WorldLight light, SunShadows sunShadows, Func<bool> isAnimated)
        {
            _protos = protos;
            _texts = texts;
            _pictures = pictures;
            _art = art;
            _materials = materials;
            _light = light;
            _sunShadows = sunShadows;
            _isAnimated = isAnimated;
            Pictures = new WeakReference<IObjectPictures>(this);
        }

        /// <summary>For everything that draws itself anew when its art changes. One for all of them.</summary>
        internal WeakReference<IObjectPictures> Pictures { get; }

        // ── things of the map ─────────────────────────────────────────────────────────────────────────

        /// <summary>The thing of a record, with the picture it was given.</summary>
        /// <param name="sectorKey">Names an object that came out of a sector's own list: most of those (walls, scenery,
        /// portals, traps) carry no object id, and the key stands in for it.</param>
        internal WorldObject Placed(SpriteRenderer sr, ObjectInstance obj, int gx, int gy, uint artId, string sectorKey)
        {
            var wo = sr.gameObject.AddComponent<WorldObject>();
            ObjectProtoInfo statProto = _protos.Get(obj.PrototypeNumber);
            wo.Type = obj.Type;
            wo.Tile = new Vector2Int(gx, gy);
            wo.ArtId = artId;
            wo.DisplayName = NameOf(obj);
            wo.PrototypeNumber = obj.PrototypeNumber;
            // OBJ_F_CRITTER_DESCRIPTION_UNKNOWN — shown until the PC has met the critter (engine
            // critter_description_get: "Half Elf Priest" until you talk to Arbalah, then her name).
            if (obj.Type == ObjectType.Npc || obj.Type == ObjectType.Pc)
            {
                int? unk = obj.DescriptionUnknown ?? statProto?.DescriptionUnknown;
                if (unk.HasValue)
                    wo.UnknownName = _texts.Description(unk.Value);
            }
            wo.NameIndex = obj.NameIndex ?? statProto?.NameIndex ?? 0; // OBJ_F_NAME (unique NPCs set it on the instance)
            // Dialog scripts usually live on the prototype, not the instance — fall back to it.
            wo.DialogNum = obj.DialogNum != 0 ? obj.DialogNum : (statProto?.DialogNum ?? 0);
            wo.ReactionBase = obj.ReactionBase ?? statProto?.ReactionBase ?? 50; // dialog reaction
            wo.Portrait = obj.Portrait ?? statProto?.Portrait ?? 0; // party-UI portrait id
            // Real stats: instance override (rare) else the prototype's authored base stats (the common case).
            if (!Interaction.IsItemType(wo.Type)) FillLight(wo, obj, statProto);
            FillLook(wo, obj, statProto);
            wo.Material = obj.Material ?? statProto?.Material ?? 0;
            wo.SoundEffect = obj.SoundEffect ?? statProto?.SoundEffect ?? 0;
            wo.SpellFlags = obj.SpellFlags ?? statProto?.SpellFlags ?? 0;
            wo.ObjectFlags = (uint)(obj.Flags ?? statProto?.Flags ?? 0);
            wo.WallFlags = (uint)(obj.WallFlags ?? statProto?.WallFlags ?? 0);
            wo.TileKey = DrawOrder.KeyOf(wo.Type, wo.Facing, obj.OffsetX, obj.OffsetY);
            wo.PortalFlags = (uint)(obj.PortalFlags ?? statProto?.PortalFlags ?? 0);
            wo.ContainerFlags = (uint)(obj.ContainerFlags ?? statProto?.ContainerFlags ?? 0);
            wo.SceneryFlags = (uint)(obj.SceneryFlags ?? statProto?.SceneryFlags ?? 0);
            wo.TrapFlags = (uint)(obj.TrapFlags ?? statProto?.TrapFlags ?? 0);
            wo.TrapDifficulty = obj.TrapDifficulty ?? statProto?.TrapDifficulty ?? 0;
            wo.DestroyedArtId = obj.DestroyedArtId ?? statProto?.DestroyedArtId ?? uint.MaxValue;
            wo.SceneryRespawnDelay = obj.SceneryRespawnDelay ?? statProto?.SceneryRespawnDelay ?? 0;
            wo.CritterFlags2 = (uint)(obj.CritterFlags2 ?? statProto?.CritterFlags2 ?? 0);
            wo.CritHitChart = obj.CritHitChart ?? statProto?.CritHitChart ?? 0;
            wo.ManaStore = obj.ManaStore ?? statProto?.ManaStore ?? 0;
            wo.ItemFlags = obj.ItemFlags ?? statProto?.ItemFlags ?? 0;
            wo.ItemComplexity = obj.ItemComplexity ?? statProto?.ItemComplexity ?? 0;
            wo.ExperienceWorth = obj.ExperienceWorth ?? statProto?.ExperienceWorth ?? 0;
            wo.ExperiencePool = obj.ExperiencePool ?? statProto?.ExperiencePool ?? 0;
            // Merchant data: the barter markup % and the store container this NPC trades from (engine
            // critter_substitute_inventory_get — barter shows the store's goods, not the NPC's own pack),
            // plus the sale-veto script and the override dlg that carries per-NPC barter chatter.
            wo.RetailPriceMultiplier = obj.RetailPriceMultiplier ?? statProto?.RetailPriceMultiplier ?? 0;
            wo.SubstituteInventoryOid = ObjectInstance.OidKey(obj.SubstituteInventoryOid);
            wo.InventorySource = obj.InventorySource ?? statProto?.InventorySource ?? 0;
            wo.GeneratorData = obj.GeneratorData ?? 0;
            wo.BuyObjectScriptNum = obj.BuyObjectScriptNum != 0 ? obj.BuyObjectScriptNum : (statProto?.BuyObjectScriptNum ?? 0);
            wo.DialogOverrideNum = obj.DialogOverrideNum != 0 ? obj.DialogOverrideNum : (statProto?.DialogOverrideNum ?? 0);
            // Hostility data (ai_check_kos): ONF flags, the ai_params row, social class, faction, KOS veto script.
            wo.NpcFlags = obj.NpcFlags ?? statProto?.NpcFlags ?? 0;
            wo.Waypoints = obj.Waypoints;
            wo.WaypointCurrent = obj.WaypointCurrent ?? 0;
            wo.NpcWait = obj.NpcWait ?? statProto?.NpcWait ?? 0;
            wo.CombatMemory = Saves.NpcCombatMemory.From(obj.CombatFocus ?? statProto?.CombatFocus,
                obj.LastAttacker ?? statProto?.LastAttacker, obj.EnemyOids ?? statProto?.EnemyOids);
            wo.FleeingFromOid = ObjectInstance.OidKey(obj.FleeingFrom ?? statProto?.FleeingFrom);
            wo.LeaderOid = ObjectInstance.OidKey(obj.NpcLeader ?? statProto?.NpcLeader);
            List<string> followerOids = obj.FollowerOids ?? statProto?.FollowerOids;
            wo.FollowerOids = followerOids != null ? new List<string>(followerOids) : null;
            wo.LockDifficulty = obj.LockDifficulty ?? statProto?.LockDifficulty ?? 0;
            wo.NotifyNpc = obj.NotifyNpc ?? statProto?.NotifyNpc ?? 0;
            wo.KeyId = obj.KeyId ?? statProto?.KeyId ?? 0;
            wo.HpPoints = obj.HpPoints ?? statProto?.HpPoints ?? 0;
            wo.HpAdjustment = obj.HpAdjustment ?? statProto?.HpAdjustment ?? 0;
            wo.FatiguePoints = obj.FatiguePoints ?? statProto?.FatiguePoints ?? 0;
            wo.FatigueAdjustment = obj.FatigueAdjustment ?? statProto?.FatigueAdjustment ?? 0;
            wo.AutoLevelScheme = obj.AutoLevelScheme ?? statProto?.AutoLevelScheme ?? 0;
            wo.CritterFlags = obj.CritterFlags ?? statProto?.CritterFlags ?? 0;
            wo.AiPacket = obj.AiData ?? statProto?.AiData ?? 0;
            wo.SocialClass = obj.SocialClass ?? statProto?.SocialClass ?? 0;
            wo.Origin = obj.Origin ?? statProto?.Origin ?? 0;
            wo.Faction = obj.Faction ?? statProto?.Faction ?? 0;
            // Day/night home tiles (ai_standpoints_process) + the map the standpoints live on.
            wo.StandpointDay = obj.StandpointDay ?? statProto?.StandpointDay ?? 0;
            wo.StandpointNight = obj.StandpointNight ?? statProto?.StandpointNight ?? 0;
            wo.TeleportMap = obj.TeleportMap ?? statProto?.TeleportMap ?? 0;
            wo.WillKosScriptNum = obj.WillKosScriptNum != 0 ? obj.WillKosScriptNum : (statProto?.WillKosScriptNum ?? 0);
            wo.StatBase = obj.StatBase ?? statProto?.StatBase;
            // The effect list is one field with its causes beside it: a placed object that has its own
            // replaces the prototype's whole (Sebastian's prototype says half-orc, his object human).
            wo.AuthoredEffects = obj.Effects ?? statProto?.Effects;
            wo.AuthoredEffectCauses = obj.Effects != null ? obj.EffectCauses ?? statProto?.EffectCauses : statProto?.EffectCauses;
            wo.SpellTech = obj.SpellTech ?? statProto?.SpellTech;
            wo.BasicSkills = obj.BasicSkills ?? statProto?.BasicSkills;
            wo.TechSkills = obj.TechSkills ?? statProto?.TechSkills;
            wo.Resistances = obj.Resistances ?? statProto?.Resistances;
            wo.NaturalDamage = obj.NaturalDamage ?? statProto?.NaturalDamage;
            wo.UnarmedBonusDamage = obj.UnarmedBonusDamage ?? statProto?.UnarmedBonusDamage;
            wo.ArmorAc = obj.ArmorAc ?? statProto?.ArmorAc;
            wo.ArmorResist = obj.ArmorResist ?? statProto?.ArmorResist;

            wo.UseScriptNum = obj.UseScriptNum != 0 ? obj.UseScriptNum : (statProto?.UseScriptNum ?? 0);
            wo.ExamineScriptNum = obj.ExamineScriptNum != 0 ? obj.ExamineScriptNum : (statProto?.ExamineScriptNum ?? 0);
            wo.HeartbeatScriptNum = obj.HeartbeatScriptNum != 0 ? obj.HeartbeatScriptNum : (statProto?.HeartbeatScriptNum ?? 0);
            wo.FirstHeartbeatScriptNum = obj.FirstHeartbeatScriptNum != 0 ? obj.FirstHeartbeatScriptNum : (statProto?.FirstHeartbeatScriptNum ?? 0);
            wo.ResurrectScriptNum = obj.ResurrectScriptNum != 0 ? obj.ResurrectScriptNum : (statProto?.ResurrectScriptNum ?? 0);
            wo.DyingScriptNum = obj.DyingScriptNum != 0 ? obj.DyingScriptNum : (statProto?.DyingScriptNum ?? 0);
            wo.EnterCombatScriptNum = obj.EnterCombatScriptNum != 0 ? obj.EnterCombatScriptNum : (statProto?.EnterCombatScriptNum ?? 0);
            wo.NewSectorScriptNum = obj.NewSectorScriptNum != 0 ? obj.NewSectorScriptNum : (statProto?.NewSectorScriptNum ?? 0);
            wo.View = sr;
            wo.Blocks = obj.Type == ObjectType.Wall;
            // Non-pickable background (trees, bushes, ground clutter): the engine's cursor passes through anything
            // flagged OF_CLICK_THROUGH (target.c) — no highlight, no rollover, no click. Effective flags = instance else proto.
            wo.ClickThrough = ((obj.Flags ?? statProto?.Flags ?? 0) & OF_ClickThrough) != 0;
            // Authored OF_OFF: the object starts hidden (the engine draws/ticks it only once a script or its
            // own gate heartbeat toggles it on — e.g. Arbalah, hidden until the Brehgo quest reveals her).
            // 336 shipped NPC mobs carry this; we previously honoured it for scenery only, so authored-off
            // NPCs wrongly rendered (a big part of the "overcrowded map" look). A saved delta overrides below.
            wo.Off = ((obj.Flags ?? statProto?.Flags ?? 0) & OF_Off) != 0;
            wo.Invulnerable = ((obj.Flags ?? statProto?.Flags ?? 0) & OF_Invulnerable) != 0;
            wo.IsOpen = obj.Type == ObjectType.Portal && ((artId >> 14) & 0x1F) != 0; // portal frame ≠ 0 = open
            if (obj.Type == ObjectType.Portal)
                wo.PortalOpenable = FrameCount(_pictures.Find(artId)) > 1; // single-frame = "Non Opening"
            wo.Pictures = Pictures;
            wo.Oid = ObjectInstance.HasObjectId(obj.Oid) ? ObjectInstance.OidKey(obj.Oid) : sectorKey;
            wo.ParentOid = ObjectInstance.OidKey(obj.ParentOid);
            wo.HpDamage = obj.HpDamage; // damage taken; applied to current HP when the Critter is built (spawn-wounded)
            if (Interaction.IsItemType(wo.Type))
            {
                FillItem(wo, obj, statProto);
                NameKey(wo);
            }
            else FillScripts(wo, obj, statProto);

            return wo;
        }

        /// <summary>A record that lies in a pack: a thing without a picture on the map, inactive until it is laid
        /// down.</summary>
        internal WorldObject Packed(Transform parent, ObjectInstance obj, uint artId)
        {
            var go = new GameObject($"Item_{obj.PrototypeNumber}");
            go.transform.SetParent(parent, false);
            go.SetActive(false);
            var wo = go.AddComponent<WorldObject>();
            wo.Type = obj.Type;
            wo.ArtId = artId;
            wo.DisplayName = NameOf(obj);
            wo.PrototypeNumber = obj.PrototypeNumber;
            wo.InvLocation = obj.InvLocation;
            ObjectProtoInfo proto = _protos.Get(obj.PrototypeNumber);
            FillLook(wo, obj, proto);
            FillItem(wo, obj, proto);
            NameKey(wo);
            wo.Oid = ObjectInstance.OidKey(obj.Oid);
            wo.ParentOid = ObjectInstance.OidKey(obj.ParentOid);
            // The inventory icon is the item art at the "inventory" disposition (a compact, cell-shaped
            // frame) — not the ground art. The .pro stores OBJ_F_ITEM_INV_AID as 0 (the engine derives it),
            // so derive it ourselves: take the ground art id and set its disposition to inventory.
            uint? invAid = obj.InvAid ?? _protos.Get(obj.PrototypeNumber)?.InvAid;
            if ((!invAid.HasValue || invAid.Value == 0) && ArtId.Type(artId) == ArtId.TypeItem)
                invAid = ArtId.WithItemDisposition(artId, ArtId.ItemDispositionInventory);

            wo.DeferIcon(_art, IconPath(invAid, artId));
            return wo;
        }

        // ── things of a prototype alone ───────────────────────────────────────────────────────────────

        /// <summary>An item as its prototype has it, in a pack or on its way there: the gear of the start, whatever a script
        /// makes, and what a save brings back. Null when the number is not that of an item.</summary>
        /// <param name="oid">Its id, if it already had one.</param>
        internal WorldObject Item(int protoNum, int invLocation, string oid, Transform parent)
        {
            ObjectProtoInfo proto = _protos.Get(protoNum);
            if (proto == null || !Interaction.IsItemType(proto.Type)) return null;
            uint artId = proto.CurrentArtId;

            // Art may be missing in a module. A valid item still exists and uses a one-cell footprint.
            uint? invAid = proto.InvAid;
            if ((!invAid.HasValue || invAid.Value == 0) && ArtId.Type(artId) == ArtId.TypeItem)
                invAid = ArtId.WithItemDisposition(artId, ArtId.ItemDispositionInventory);

            var go = new GameObject($"StartItem_{protoNum}");
            go.transform.SetParent(parent, false);
            go.SetActive(false);
            var wo = go.AddComponent<WorldObject>();
            wo.Type = proto.Type;
            wo.ArtId = artId;
            wo.PrototypeNumber = protoNum;
            wo.InvLocation = invLocation;
            FillLook(wo, null, proto);
            FillItem(wo, null, proto);
            wo.DisplayName = proto.Description.HasValue ? _texts.Description(proto.Description.Value) : null;
            NameKey(wo);
            wo.Oid = oid ?? $"START_{protoNum}_{invLocation}";
            wo.DeferIcon(_art, IconPath(invAid, artId));
            return wo;
        }

        /// <summary>What is neither a creature nor an item, without a place and a picture yet.</summary>
        /// <param name="artId">Its art, when it no longer is that of the prototype.</param>
        internal WorldObject Thing(int protoNum, Transform parent, uint? artId = null)
        {
            ObjectProtoInfo proto = _protos.Get(protoNum);
            if (proto == null) return null;
            var go = new GameObject($"DynamicObject_{protoNum}");
            go.transform.SetParent(parent, false);
            var body = go.AddComponent<WorldObject>();
            body.Type = proto.Type;
            body.PrototypeNumber = protoNum;
            body.NameIndex = proto.NameIndex ?? 0;
            body.DisplayName = NameOf(protoNum);
            body.Material = proto.Material ?? 0;
            body.LockDifficulty = proto.LockDifficulty ?? 0;
            body.KeyId = proto.KeyId ?? 0;
            body.HpPoints = proto.HpPoints ?? 0;
            body.HpAdjustment = proto.HpAdjustment ?? 0;
            body.Resistances = proto.Resistances;
            body.ObjectFlags = (uint)(proto.Flags ?? 0);
            body.SpellFlags = proto.SpellFlags ?? 0;
            body.ArtId = artId ?? proto.CurrentArtId;
            FillLook(body, null, proto);
            return body;
        }

        /// <summary>A creature as its prototype has it. Null when the number is of something else, or of one without a
        /// picture.</summary>
        internal WorldObject Creature(int protoNum, Vector2Int tile, Transform parent)
        {
            ObjectProtoInfo proto = _protos.Get(protoNum);
            uint? aid = proto?.CurrentArtId;
            if (aid == null) return null;
            uint artId = aid.Value;
            int t = ArtId.Type(artId);
            if (t != ArtId.TypeCritter && t != ArtId.TypeMonster && t != ArtId.TypeUniqueNpc) return null;
            SpriteRenderer sr = PlaceCreature($"Summon_{protoNum}", parent, artId, IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit));
            if (!sr) return null;

            var wo = sr.gameObject.AddComponent<WorldObject>();
            wo.Type = ObjectType.Npc;
            wo.Faction = proto.Faction ?? 0;
            wo.SocialClass = proto.SocialClass ?? 0;
            wo.Origin = proto.Origin ?? 0;
            wo.Portrait = proto.Portrait ?? 0;
            if (proto.DescriptionUnknown is int unknown)
                wo.UnknownName = _texts.Description(unknown);
            wo.Tile = tile;
            wo.ArtId = artId;
            wo.NameIndex = proto.NameIndex ?? 0;
            wo.DisplayName = NameOf(protoNum) ?? _texts.Own("Summoned creature"); // the proto's real name
            FillLight(wo, null, proto);
            FillLook(wo, null, proto);
            wo.PrototypeNumber = protoNum;
            wo.StatBase = proto.StatBase;
            wo.AuthoredEffects = proto.Effects;
            wo.AuthoredEffectCauses = proto.EffectCauses;
            wo.HpPoints = proto.HpPoints ?? 0;
            wo.HpAdjustment = proto.HpAdjustment ?? 0;
            wo.FatiguePoints = proto.FatiguePoints ?? 0;
            wo.FatigueAdjustment = proto.FatigueAdjustment ?? 0;
            wo.AutoLevelScheme = proto.AutoLevelScheme ?? 0;
            wo.SpellTech = proto.SpellTech;
            wo.BasicSkills = proto.BasicSkills;
            wo.TechSkills = proto.TechSkills;
            wo.Resistances = proto.Resistances;
            wo.NaturalDamage = proto.NaturalDamage;
            wo.ArmorAc = proto.ArmorAc;
            wo.ArmorResist = proto.ArmorResist;
            wo.ReactionBase = proto.ReactionBase ?? 50;
            wo.ResurrectScriptNum = proto.ResurrectScriptNum;
            wo.SpellFlags = proto.SpellFlags ?? 0;
            wo.ObjectFlags = (uint)(proto.Flags ?? 0);
            wo.Off = (wo.ObjectFlags & OF_Off) != 0;
            wo.Invulnerable = (wo.ObjectFlags & OF_Invulnerable) != 0;
            wo.ClickThrough = (wo.ObjectFlags & OF_ClickThrough) != 0;
            wo.PortalFlags = (uint)(proto.PortalFlags ?? 0);
            wo.KeyId = proto.KeyId ?? 0;
            wo.ContainerFlags = (uint)(proto.ContainerFlags ?? 0);
            wo.SceneryFlags = (uint)(proto.SceneryFlags ?? 0);
            wo.TrapFlags = (uint)(proto.TrapFlags ?? 0);
            wo.TrapDifficulty = proto.TrapDifficulty ?? 0;
            wo.DestroyedArtId = proto.DestroyedArtId ?? uint.MaxValue;
            wo.SceneryRespawnDelay = proto.SceneryRespawnDelay ?? 0;
            wo.CritterFlags = proto.CritterFlags ?? 0;
            wo.CritterFlags2 = (uint)(proto.CritterFlags2 ?? 0);
            wo.CritHitChart = proto.CritHitChart ?? 0;
            wo.NpcFlags = proto.NpcFlags ?? 0;
            wo.NpcWait = proto.NpcWait ?? 0;
            wo.CombatMemory = Saves.NpcCombatMemory.From(proto.CombatFocus, proto.LastAttacker, proto.EnemyOids);
            wo.FleeingFromOid = ObjectInstance.OidKey(proto.FleeingFrom);
            wo.LeaderOid = ObjectInstance.OidKey(proto.NpcLeader);
            wo.FollowerOids = proto.FollowerOids != null ? new List<string>(proto.FollowerOids) : null;
            wo.AiPacket = proto.AiData ?? 0;
            wo.ExperienceWorth = proto.ExperienceWorth ?? 0;
            wo.ExperiencePool = proto.ExperiencePool ?? 0;
            wo.InventorySource = proto.InventorySource ?? 0;
            wo.View = sr;
            wo.Pictures = Pictures;
            return wo;
        }

        // ── what both have in common ──────────────────────────────────────────────────────────────────

        /// <summary>The values of an item, the same for one on the ground, in a pack and made of a prototype alone. Who it is,
        /// where it lies, its name and its picture are not among them.</summary>
        internal static void FillItem(WorldObject item, ObjectInstance instance, ObjectProtoInfo proto)
        {
            FillLight(item, instance, proto);
            item.NameIndex = instance?.NameIndex ?? proto?.NameIndex ?? 0;
            item.DescriptionIndex = instance?.Description ?? proto?.Description ?? 0;
            item.MagicWeightAdjustment = instance?.MagicWeightAdjustment ?? proto?.MagicWeightAdjustment ?? 0;
            item.Weight = instance?.Weight ?? proto?.Weight ?? 0;
            item.KeyId = instance?.KeyId ?? proto?.KeyId ?? 0;
            item.KeyRingIds = instance?.KeyRingIds ?? proto?.KeyRingIds;
            item.Worth = instance?.Worth ?? proto?.Worth ?? 0;
            item.GoldQuantity = instance?.GoldQuantity ?? proto?.GoldQuantity ?? 0;
            item.AmmoQuantity = instance?.AmmoQuantity ?? proto?.AmmoQuantity ?? 0;
            item.AmmoItemType = instance?.AmmoItemType ?? proto?.AmmoItemType ?? -1;
            item.Material = instance?.Material ?? proto?.Material ?? 0;
            item.SoundEffect = instance?.SoundEffect ?? proto?.SoundEffect ?? 0;
            item.ItemFlags = instance?.ItemFlags ?? proto?.ItemFlags ?? 0;
            item.ItemComplexity = instance?.ItemComplexity ?? proto?.ItemComplexity ?? 0;
            item.HpPoints = instance?.HpPoints ?? proto?.HpPoints ?? 0;
            item.HpAdjustment = instance?.HpAdjustment ?? proto?.HpAdjustment ?? 0;
            item.Resistances = instance?.Resistances ?? proto?.Resistances;
            item.GenericFlags = instance?.GenericFlags ?? proto?.GenericFlags ?? 0;
            item.GenericUsageBonus = instance?.GenericUsageBonus ?? proto?.GenericUsageBonus ?? 0;
            item.GenericUsageCountRemaining = instance?.GenericUsageCountRemaining ?? proto?.GenericUsageCountRemaining ?? 0;
            item.WrittenSubtype = instance?.WrittenSubtype ?? proto?.WrittenSubtype ?? -1;
            item.WrittenStartLine = instance?.TextStartLine ?? proto?.TextStartLine ?? 0;
            int spell = instance?.ItemSpell ?? proto?.ItemSpell ?? 10000;
            item.ItemSpell = spell < 0 || spell >= 10000 ? -1 : spell;
            item.AdditionalItemSpells = null;
            if (instance?.AdditionalItemSpells != null || proto?.AdditionalItemSpells != null)
            {
                item.AdditionalItemSpells = new int[4];
                for (int slot = 0; slot < 4; slot++)
                {
                    int id = instance?.AdditionalItemSpells?[slot] ?? proto?.AdditionalItemSpells?[slot] ?? 10000;
                    item.AdditionalItemSpells[slot] = id == 10000 ? -1 : id;
                }
            }
            item.ItemAiAction = instance?.ItemAiAction ?? proto?.ItemAiAction ?? 0;
            item.SpellMana = instance?.SpellMana ?? proto?.SpellMana ?? 0;
            item.ManaStore = instance?.ManaStore ?? proto?.ManaStore ?? 0;
            item.SpellFlags = instance?.SpellFlags ?? proto?.SpellFlags ?? 0;
            item.ObjectFlags = unchecked((uint)(instance?.Flags ?? proto?.Flags ?? 0));
            item.PortalFlags = unchecked((uint)(instance?.PortalFlags ?? proto?.PortalFlags ?? 0));
            item.ContainerFlags = unchecked((uint)(instance?.ContainerFlags ?? proto?.ContainerFlags ?? 0));
            item.SceneryFlags = unchecked((uint)(instance?.SceneryFlags ?? proto?.SceneryFlags ?? 0));
            item.CritterFlags2 = unchecked((uint)(instance?.CritterFlags2 ?? proto?.CritterFlags2 ?? 0));
            item.Off = (item.ObjectFlags & OF_Off) != 0;
            item.Invulnerable = (item.ObjectFlags & OF_Invulnerable) != 0;
            item.ClickThrough = (item.ObjectFlags & OF_ClickThrough) != 0;
            item.IsSummoned = (item.SpellFlags & 0x4000) != 0; // OSF_SUMMONED
            item.HpDamage = instance?.HpDamage ?? 0;
            item.WeaponData = ObjectInstanceReader.ResolveWeapon(instance, proto?.Weapon);
            item.UseArtId = instance?.UseArtId ?? proto?.UseArtId;
            item.InventoryArtId = instance?.InvAid ?? proto?.InvAid;
            item.PaperDollArtId = instance?.PaperDollArtId ?? proto?.PaperDollArtId;
            item.ArmorFlags = instance?.ArmorFlags ?? proto?.ArmorFlags ?? 2;
            item.ArmorMagicAc = instance?.ArmorMagicAc ?? proto?.ArmorMagicAc;
            item.ArmorMagicResist = (int[])(instance?.ArmorMagicResist ?? proto?.ArmorMagicResist)?.Clone();
            item.ArmorAc = instance?.ArmorAc ?? proto?.ArmorAc;
            item.UnarmedBonusDamage = instance?.UnarmedBonusDamage ?? proto?.UnarmedBonusDamage;
            item.ArmorSilentMove = instance?.ArmorSilentMove ?? proto?.ArmorSilentMove ?? 0;
            item.ItemDiscipline = instance?.ItemDiscipline ?? proto?.ItemDiscipline ?? -1;
            item.UnidentifiedDescription = instance?.ItemDescriptionUnknown ?? proto?.ItemDescriptionUnknown ?? 0;
            item.EffectsLine = instance?.ItemDescriptionEffects ?? proto?.ItemDescriptionEffects ?? 0;
            item.ArmorMagicSilentMove = instance?.ArmorMagicSilentMove ?? proto?.ArmorMagicSilentMove ?? 0;
            int[] armorResist = instance?.ArmorResist ?? proto?.ArmorResist;
            item.ArmorResist = armorResist != null ? (int[])armorResist.Clone() : null;

            item.DialogNum = ItemScript(instance?.DialogNum, proto?.DialogNum);
            item.UseScriptNum = ItemScript(instance?.UseScriptNum, proto?.UseScriptNum);
            item.ExamineScriptNum = ItemScript(instance?.ExamineScriptNum, proto?.ExamineScriptNum);
            item.HeartbeatScriptNum = ItemScript(instance?.HeartbeatScriptNum, proto?.HeartbeatScriptNum);
            item.FirstHeartbeatScriptNum = ItemScript(instance?.FirstHeartbeatScriptNum, proto?.FirstHeartbeatScriptNum);
            item.DyingScriptNum = ItemScript(instance?.DyingScriptNum, proto?.DyingScriptNum);
            item.ResurrectScriptNum = ItemScript(instance?.ResurrectScriptNum, proto?.ResurrectScriptNum);
            item.EnterCombatScriptNum = ItemScript(instance?.EnterCombatScriptNum, proto?.EnterCombatScriptNum);
            item.NewSectorScriptNum = ItemScript(instance?.NewSectorScriptNum, proto?.NewSectorScriptNum);
            item.WillKosScriptNum = ItemScript(instance?.WillKosScriptNum, proto?.WillKosScriptNum);
            item.BuyObjectScriptNum = ItemScript(instance?.BuyObjectScriptNum, proto?.BuyObjectScriptNum);
            item.DialogOverrideNum = ItemScript(instance?.DialogOverrideNum, proto?.DialogOverrideNum);
            FillScripts(item, instance, proto);
        }

        // Zero stands for no script, as it does for the things of the map.
        private static int ItemScript(int? instance, int? prototype) => instance.GetValueOrDefault() != 0
            ? instance.Value : prototype.GetValueOrDefault();

        /// <summary>The scripts that hang on it, with their flags and counters.</summary>
        internal static void FillScripts(WorldObject obj, ObjectInstance instance, ObjectProtoInfo proto)
        {
            // obj_arrayfield_fetch inherits the entire array only when the instance has no override.
            List<ObjectScriptAttachment> slots = instance?.ScriptAttachments ?? proto?.ScriptAttachments;
            if (slots == null) return; // older callers construct the named script fields directly
            foreach (Sap sap in AttachmentPoints) obj.SetScriptNumber(sap, 0);
            foreach (ObjectScriptAttachment saved in slots)
            {
                obj.SetScriptNumber((Sap)saved.AttachmentPoint, saved.Number);
                WorldObject.ScriptSlotState state = obj.ScriptSlot(saved.AttachmentPoint);
                state.Flags = saved.Flags;
                state.Counters = saved.Counters;
            }
        }

        /// <summary>The light it gives and the shadow it throws.</summary>
        internal static void FillLight(WorldObject body, ObjectInstance instance, ObjectProtoInfo proto)
        {
            body.ShadowArtId = instance?.ShadowAid ?? proto?.ShadowAid ?? body.ShadowArtId;
            uint aid = instance?.LightAid ?? proto?.LightAid ?? 0;
            if (ArtId.Type(aid) != ArtId.TypeLight) return;
            body.LightArtId = aid;
            body.LightFlags = instance?.LightFlags ?? proto?.LightFlags ?? 0;
            body.LightColor = instance?.LightColor ?? proto?.LightColor ?? 0;
            body.LightStartTime = Time.time;
        }

        // How its picture is laid down, and how large it is.
        private static void FillLook(WorldObject body, ObjectInstance instance, ObjectProtoInfo proto)
        {
            body.BlitFlags = instance?.BlitFlags ?? proto?.BlitFlags ?? 0;
            body.BlitAlpha = instance?.BlitAlpha ?? proto?.BlitAlpha ?? 255;
            body.BlitScale = instance?.BlitScale ?? proto?.BlitScale ?? 100;
        }

        /// <summary>object_examine (object.c:3944): a key is called by its key number's line of gamekey.mes, whatever its
        /// prototype is called.</summary>
        internal void NameKey(WorldObject item)
        {
            if (!item || item.Type != ObjectType.Key) return;
            string name = _texts.Key(item.KeyId);
            if (!string.IsNullOrEmpty(name)) item.DisplayName = name;
        }

        /// <summary>The name of whatever is made of the prototype (description.mes, gamedesc.mes). Null when it has
        /// none.</summary>
        internal string NameOf(int protoNum)
        {
            return _protos.Get(protoNum)?.Description is int name ? _texts.Description(name) : null;
        }

        /// <summary>The name of a record: its own <c>OBJ_F_DESCRIPTION</c>, else that of its prototype, as object_name has
        /// it.</summary>
        internal string NameOf(ObjectInstance obj)
        {
            int? desc = obj.Description;
            if (!desc.HasValue) desc = _protos.Get(obj.PrototypeNumber)?.Description;
            if (!desc.HasValue) return null;
            return _texts.Description(desc.Value);
        }

        // ── pictures ──────────────────────────────────────────────────────────────────────────────────

        /// <summary>The picture of its present art: a door that opens, a lever that is thrown. Null when this install has
        /// none.</summary>
        public Sprite PictureOf(WorldObject obj)
        {
            string path = Existing(_pictures.Find(obj.ArtId));
            return path != null ? SpriteOf(obj.ArtId, path) : null;
        }

        /// <summary>The one picture of a thing with this art that does not move: a creature as it faces, a wall and a door as
        /// they stand, scenery and a container in the state they are in (bits 14–18), a trap in the one moment of its effect
        /// that its art names, anything else as it begins.</summary>
        internal Sprite SpriteOf(uint artId, string path)
        {
            if (_art == null) return null;
            int rotation = (int)((artId >> 11) & 7), state = (int)((artId >> 14) & 0x1F);
            switch (ArtId.Type(artId))
            {
                case ArtId.TypeCritter:
                    return _art.Critter(path, CritterArtResolver.RotationOf(artId), 0, CritterArtResolver.PaletteOf(artId));
                case ArtId.TypeWall:
                    return _art.Wall(path, rotation); // the mirror of the cardinals 1 and 3 is left to the renderer
                case ArtId.TypePortal:
                    return _art.Portal(path, rotation, state, flip: rotation / 2 == 1 || rotation / 2 == 3);
                case ArtId.TypeScenery:
                case ArtId.TypeContainer:
                    return state == 0 ? _art.Simple(path) : _art.Roof(path, state, flip: false);
                case ArtId.TypeEyeCandy:
                    return _art.Critter(path, (int)((artId >> 9) & 7), (int)((artId >> 12) & 0x7F), CritterArtResolver.PaletteOf(artId));
                default:
                    return _art.Simple(path);
            }
        }

        /// <summary>How many frames a picture has. A door of one cannot be opened (portal_open).</summary>
        internal int FrameCount(string path) => _art != null ? _art.FrameCount(path) : 0;

        // The picture in a pack: the one made for it, else that on the ground.
        private string IconPath(uint? inPack, uint artId)
        {
            string path = inPack.HasValue && inPack.Value != 0 ? Existing(_pictures.Find(inPack.Value)) : null;
            return path ?? Existing(_pictures.Find(artId));
        }

        private string Existing(string path) => _pictures.Has(path) ? path : null;

        // All sprites of a critter animation (one .art file = one anim) for a given facing rotation.
        // Missing/undecodable art yields an EMPTY frame array.
        internal (Sprite[] Frames, float Fps) Animation(string path, int rotation, int palette = 0)
            => _art != null ? _art.CritterAnimation(path, rotation, palette) : (Array.Empty<Sprite>(), 0f);

        // Plays a multi-frame object sprite (lantern/torch flames, fires, fountains, flags). Single-frame
        // art is left static. Each instance starts on a different frame so a row of lamps isn't in lockstep.
        internal void Animate(SpriteRenderer sr, string artPath, int gx, int gy, uint sceneryFlags)
        {
            // object.c:sub_43F710 leaves state frames and explicit animation goals alone.
            if ((sceneryFlags & OSCF_NoAutoAnimate) != 0) return;
            if (!_isAnimated() || !sr || artPath == null || _art == null || !_art.CanAnimate(artPath)) return;
            if (sr.GetComponent<SpriteFrameAnimator>()) return;

            (Sprite[] frames, float fps) = Animation(artPath, 0);
            if (frames != null && frames.Length > 1)
                sr.gameObject.AddComponent<SpriteFrameAnimator>()
                    .Init(frames, fps > 0f ? fps : 8f, (gx * 7 + gy * 13) % frames.Length);
        }

        // The sorting order of an object and its Z come when it is registered (DrawOrder).
        internal SpriteRenderer Place(string name, Transform parent, Sprite sprite, Vector3 localPos, int sortingOrder = 0)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sharedMaterial = _materials.AtFeet;
            sr.sortingOrder = sortingOrder;
            return sr;
        }

        /// <summary>A creature that stands there, with its shadow. Null when this install has no picture of it.</summary>
        internal SpriteRenderer PlaceCreature(string name, Transform parent, uint artId, Vector3 position)
        {
            string path = Existing(_pictures.Find(artId));
            if (path == null) return null;
            (Sprite[] frames, float fps) = Animation(path, CritterArtResolver.RotationOf(artId), CritterArtResolver.PaletteOf(artId));
            if (frames == null || frames.Length == 0 || frames[0] == null) return null;
            SpriteRenderer view = Place(name, parent, frames[0], position);
            if (frames.Length > 1) view.gameObject.AddComponent<SpriteFrameAnimator>().Init(frames, fps, 0, artId);
            view.gameObject.AddComponent<CritterShadow>().Init(_light, _sunShadows, _materials);
            return view;
        }

        internal static Transform NewChild(string name, Transform parent)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }
    }
}
