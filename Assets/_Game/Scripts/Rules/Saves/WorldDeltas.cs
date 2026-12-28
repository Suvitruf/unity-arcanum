using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Saves
{
    /// <summary>
    /// The runtime world-delta store — our in-memory <c>Save\Current</c> (documentation_unity/saves.md). When an
    /// object materializes from map data it gets a BASELINE snapshot of its mutable fields and any saved
    /// delta is applied; when its sector unloads (or a save is requested) the live state is compared to
    /// the baseline and only the differences are kept, per map, keyed by OID — the engine's per-sector
    /// <c>.dif</c> + per-field <c>modified</c>-bitmap design at object granularity.
    /// </summary>
    public sealed class WorldDeltas
    {
        private const string PlayerRoot = "PLAYER"; // items parented here live in the save's player section
        private static readonly Sap[] ScriptAttachmentPoints = (Sap[])System.Enum.GetValues(typeof(Sap));

        // An object keeps a link to its baseline (WorldObject.SaveBaseline): a save asks for the baseline of
        // every object in the world, and hashing thousands of long ids took most of the time.
        internal sealed class Baseline
        {
            public object Store;      // the mark of its store, null once the baseline is replaced or released
            public string Oid;
            public bool HasRecord;    // the map's table holds a delta under this id
            public string Map;
            public CritterStatusRecord Status;
            public bool Dead, Off, Locked, Follower, Met, FirstHeartbeatDone;
            public Dictionary<int, int> ScriptNumbers;
            public Dictionary<int, long> ScriptSlots;
            public int HpDamage, FatigueDamage, InvLocation, Reaction, Gold, NpcFlags;
            public int HpAdjustment, Alignment;
            public long StandpointDay, StandpointNight;
            public int TeleportMap, WaypointCurrent;
            public int MagickPointsBase, TechPointsBase, AutoLevelScheme;
            public string LeaderOid, FleeingFromOid, WhosInMeOid;
            public NpcCombatMemory CombatMemory;
            public List<string> FollowerOids;
            public long WaitUntilMs, RespawnAtMs, RelockAtMs, UnjamAtMs, RestockAtMs, DecayAtMs;
            public int InventorySource, GeneratorData;
            public int ExperienceWorth, ExperiencePool;
            public int ManaStore, ManaRechargeDebt;
            public float ManaRechargeElapsed;
            public int PoisonLevel, CritterFlags;
            public float PoisonDamageSeconds, PoisonRecoverySeconds;
            public uint ObjectFlags, SpellFlags, CritterFlags2, PortalFlags, ContainerFlags, SceneryFlags, TrapFlags;
            public uint ArtId;
            public string ParentOid;
            public Vector2Int Tile;
        }

        private const string SectorKeyPrefix = "s";
        private static readonly string NullIdKey = ObjectInstance.OidKey(new byte[24]);

        /// <summary>The key of an object that has no object id of its own — a wall, a piece of scenery, a
        /// portal, a trap out of a sector's object list: the sector's id and the object's place in that
        /// list, both in hex (<c>s5234c0582.1f</c>). The list is read in file order, so the same data
        /// gives the same key in every session.</summary>
        public static string SectorObjectKey(long sectorId, int ordinal)
            => SectorKeyPrefix + sectorId.ToString("x") + "." + ordinal.ToString("x");

        /// <summary>Whether a key was made by <see cref="SectorObjectKey"/>: the letter, hex digits, one
        /// dot, hex digits. (An object id's key is hex pairs with dashes; the made-up ids of things that
        /// never were in map data — <c>PLAYER</c>, <c>START_…</c> — are in capitals.)</summary>
        public static bool IsSectorObjectKey(string key)
        {
            if (key == null || key.Length < 4 || !key.StartsWith(SectorKeyPrefix, System.StringComparison.Ordinal)) return false;
            int dot = key.IndexOf('.');
            if (dot < 2 || dot == key.Length - 1) return false;
            for (int i = 1; i < key.Length; i++)
                if (i != dot && !System.Uri.IsHexDigit(key[i])) return false;
            return true;
        }

        internal static long? SectorFromObjectKey(string key)
        {
            if (!IsSectorObjectKey(key)) return null;
            string hex = key.Substring(1, key.IndexOf('.') - 1);
            return long.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out long id) && id >= 0 && id < (1L << 52) ? id : null;
        }

        /// <summary>For converting a moved critter's transform back to a tile at flush (set by the world).</summary>
        public float PixelsPerUnit = 100f;

        /// <summary>The render-space origin in GLOBAL tiles (<c>center·64</c>) — render coordinates are
        /// relative to the boot/transition centre sector, which DIFFERS between sessions, so positions are
        /// stored global and converted on the way in/out. The world updates this on boot and map change.</summary>
        public Vector2Int RenderOrigin;

        private readonly Dictionary<string, Dictionary<string, ObjectDelta>> _maps
            = new Dictionary<string, Dictionary<string, ObjectDelta>>();

        internal IReadOnlyDictionary<string, ObjectDelta> RecordsFor(string map)
            => _maps.TryGetValue(map, out var records) ? records : null;
        // Reuse only a delta that was completely empty and never handed to the save model.
        private ObjectDelta _emptyDelta;
        private readonly Dictionary<string, Baseline> _baselines = new Dictionary<string, Baseline>();
        // What an object knows its store by. It does not hold the store: that has the records of the whole game.
        private readonly object _mark = new object();

        /// <summary>Seeds the store from the loaded save (call once at boot, before any sector loads).</summary>
        public void LoadFrom(WorldSaveData world)
        {
            _maps.Clear();
            if (world?.Maps == null) return;
            foreach (KeyValuePair<string, Dictionary<string, ObjectDelta>> m in world.Maps)
            {
                var table = new Dictionary<string, ObjectDelta>(m.Value);
                table.Remove(NullIdKey); // written before sector keys: it names no object
                _maps[m.Key] = table;
            }
            foreach (Baseline baseline in _baselines.Values) baseline.HasRecord = For(baseline.Map, baseline.Oid) != null;
        }

        /// <summary>Writes the store into the save model (call when capturing a save). The tables are new,
        /// the deltas are the store's own: a delta is never written to once it is stored, a change makes a new one.</summary>
        public void WriteTo(WorldSaveData world)
        {
            world.Maps = new Dictionary<string, Dictionary<string, ObjectDelta>>();
            foreach (KeyValuePair<string, Dictionary<string, ObjectDelta>> m in _maps)
                if (m.Value.Count > 0)
                    world.Maps[m.Key] = new Dictionary<string, ObjectDelta>(m.Value);
        }

        /// <summary>Lays the corrections of a patch over the changes stored for a map, before its objects are
        /// made (map_load_mobile reads the patch after the differences of the save).</summary>
        public void Patch(string map, Formats.Objects.ObjectPatch patch, System.Func<int, Formats.Script.ScriptFile> script)
        {
            if (map == null || patch == null || !_maps.TryGetValue(map, out Dictionary<string, ObjectDelta> table)) return;
            foreach (string oid in new List<string>(table.Keys))
            {
                if (!patch.Has(oid)) continue;
                ObjectDelta delta = table[oid].Clone();
                patch.Apply(oid, new DeltaPatchTarget(delta), script);
                if (delta.IsEmpty) table.Remove(oid);
                else table[oid] = delta;
            }
        }

        /// <summary>
        /// A freshly materialized object checks in: its authored state becomes the baseline, then any
        /// saved delta is applied on top (engine <c>map_load_mobile</c>: base, then save overlay).
        /// Returns false when the object must NOT exist here — consumed, or carried by the player.
        /// </summary>
        /// <summary>NPCs whose saved delta says "mid-fight" — the demo re-arms them (MakeHostile) once
        /// the load settles and their inventories exist (drained from its Update).</summary>
        public readonly List<WorldObject> PendingHostile = new List<WorldObject>();

        public bool OnMaterialized(WorldObject wo, string map)
        {
            if (!wo || string.IsNullOrEmpty(wo.Oid)) return true; // no identity → not persistable

            ObjectDelta delta = For(map, wo.Oid);
            Forget(wo.Oid);
            Baseline baseline = Capture(wo, map);
            baseline.Store = _mark;
            baseline.Oid = wo.Oid;
            baseline.HasRecord = delta != null;
            _baselines[wo.Oid] = baseline;
            wo.SaveBaseline = baseline;

            if (delta == null) return true;
            if (delta.Removed == true || delta.ParentOid == PlayerRoot) return false;

            if (delta.TileX != null && delta.TileY != null) // stored GLOBAL → this session's render space
                wo.Tile = new Vector2Int(delta.TileX.Value - RenderOrigin.x, delta.TileY.Value - RenderOrigin.y);
            wo.OriginalShapeArt = delta.OriginalShapeArt;
            if (delta.ArtId != null) wo.ArtId = wo.Type == ObjectType.Portal ? KeepsKind(wo.ArtId, delta.ArtId.Value) : delta.ArtId.Value;
            if (delta.CritterFlags.HasValue) wo.CritterFlags = delta.CritterFlags.Value;
            if (delta.ObjectFlags.HasValue) wo.ObjectFlags = delta.ObjectFlags.Value;
            if (delta.SpellFlags.HasValue) wo.SpellFlags = delta.SpellFlags.Value;
            if (delta.CritterFlags2.HasValue) wo.CritterFlags2 = delta.CritterFlags2.Value;
            if (delta.PortalFlags.HasValue) wo.PortalFlags = delta.PortalFlags.Value;
            if (delta.ContainerFlags.HasValue) wo.ContainerFlags = delta.ContainerFlags.Value;
            if (delta.SceneryFlags.HasValue) wo.SceneryFlags = delta.SceneryFlags.Value;
            if (delta.TrapFlags.HasValue) wo.TrapFlags = delta.TrapFlags.Value;
            if (delta.Dead != null) wo.IsDead = delta.Dead.Value;
            if (delta.HpDamage != null) wo.HpDamage = delta.HpDamage.Value;
            if (delta.ExperienceWorth != null) wo.ExperienceWorth = delta.ExperienceWorth.Value;
            if (delta.ExperiencePool != null) wo.ExperiencePool = delta.ExperiencePool.Value;
            if (delta.ManaStore != null) wo.ManaStore = delta.ManaStore.Value;
            if (delta.ManaRechargeDebt != null) wo.ManaRechargeDebt = delta.ManaRechargeDebt.Value;
            if (delta.ManaRechargeElapsed != null) wo.ManaRechargeElapsed = delta.ManaRechargeElapsed.Value;
            if (delta.Off != null) wo.Off = delta.Off.Value;
            if (delta.Locked != null) wo.Locked = delta.Locked.Value;
            if (delta.InvLocation != null) wo.InvLocation = delta.InvLocation.Value;
            if (delta.ParentOid != null) wo.ParentOid = delta.ParentOid;
            if (delta.Follower != null) wo.IsFollower = delta.Follower.Value;
            wo.StandpointDay = delta.StandpointDay ?? wo.StandpointDay;
            wo.StandpointNight = delta.StandpointNight ?? wo.StandpointNight;
            wo.TeleportMap = delta.TeleportMap ?? wo.TeleportMap;
            wo.WaypointCurrent = delta.WaypointCurrent ?? wo.WaypointCurrent;
            if (delta.NpcFlags != null) wo.NpcFlags = delta.NpcFlags.Value; // wait-here/spread-out orders survive
            if (delta.CombatMemory != null) wo.CombatMemory = delta.CombatMemory.Clone();
            if (delta.FleeingFromOid != null) wo.FleeingFromOid = delta.FleeingFromOid.Length == 0 ? null : delta.FleeingFromOid;
            if (delta.LeaderOid != null) wo.LeaderOid = delta.LeaderOid.Length == 0 ? null : delta.LeaderOid;
            if (delta.WhosInMeOid != null) wo.WhosInMeOid = delta.WhosInMeOid.Length == 0 ? null : delta.WhosInMeOid;
            if (delta.FollowerOids != null) wo.FollowerOids = new List<string>(delta.FollowerOids);
            if (delta.RespawnAtMs.HasValue) wo.RespawnAtMs = delta.RespawnAtMs.Value;
            if (delta.RelockAtMs.HasValue) wo.RelockAtMs = delta.RelockAtMs.Value;
            if (delta.AdditionalLockEvents != null) wo.AdditionalLockEvents = new List<long>(delta.AdditionalLockEvents);
            if (delta.UnjamAtMs.HasValue) wo.UnjamAtMs = delta.UnjamAtMs.Value;
            wo.ClosesItself = delta.ClosesItself == true;
            if (delta.RestockAtMs.HasValue) wo.RestockAtMs = delta.RestockAtMs.Value;
            if (delta.DecayAtMs.HasValue) wo.DecayAtMs = delta.DecayAtMs.Value;
            if (delta.InventorySource.HasValue) wo.InventorySource = delta.InventorySource.Value;
            if (delta.GeneratorData.HasValue) wo.GeneratorData = delta.GeneratorData.Value;
            if (delta.WaitUntilMs.HasValue) wo.WaitUntilMs = delta.WaitUntilMs.Value;
            if (delta.HpAdjustment.HasValue) wo.HpAdjustment = delta.HpAdjustment.Value;
            if (delta.AutoLevelScheme.HasValue) wo.AutoLevelScheme = delta.AutoLevelScheme.Value;
            delta.Growth?.Restore(wo); // before the alignment below, which edits the restored stat array
            if (delta.Alignment.HasValue)
            {
                int[] stats = wo.StatBase != null ? (int[])wo.StatBase.Clone() : new int[20];
                if (stats.Length < 20) System.Array.Resize(ref stats, 20);
                stats[19] = delta.Alignment.Value;
                wo.StatBase = stats;
            }
            // Hostility can't re-attach here — the NPC is mid-spawn (its inventory/weapon aren't
            // materialized yet), so the demo re-arms these after the load settles.
            if (delta.Hostile == true && wo.IsDead != true) PendingHostile.Add(wo);
            if (delta.FirstHeartbeatDone != null) wo.FirstHeartbeatDone = delta.FirstHeartbeatDone.Value;
            if (delta.HeartbeatRemoved == true) wo.HeartbeatScriptNum = 0; // greet-once scripts stay removed
            if (delta.ScriptNumbers != null)
                foreach (KeyValuePair<int, int> s in delta.ScriptNumbers)
                    wo.SetScriptNumber((Sap)s.Key, s.Value); // explicit replacements supersede legacy removal
            if (delta.ScriptSlots != null)
                foreach (KeyValuePair<int, long> s in delta.ScriptSlots)
                {
                    WorldObject.ScriptSlotState slot = wo.ScriptSlot(s.Key);
                    slot.Flags = (uint)(s.Value & 0xFFFFFFFF);
                    slot.Counters = (uint)((s.Value >> 32) & 0xFFFFFFFF);
                }

            if (delta.Reaction != null || delta.Met != null || delta.Gold != null)
                if (wo.EnsureCritter() is NpcCharacter npc)
                {
                    if (delta.Reaction != null) npc.Reaction = delta.Reaction.Value;
                    if (delta.Met != null) npc.Met = delta.Met.Value;
                    if (delta.Gold != null) npc.Gold = delta.Gold.Value;
                }

            if (delta.Status != null) SpellSaveMapper.RestoreStatus(delta.Status, wo.EnsureCritter());
            if (delta.MagickPointsBase.HasValue || delta.TechPointsBase.HasValue)
                wo.EnsureCritter()?.RestoreAptitudePoints(delta.MagickPointsBase, delta.TechPointsBase);
            if (delta.ActiveEffects != null) SpellSaveMapper.RestoreEffects(delta.ActiveEffects, wo.EnsureCritter());
            // EnsureCritter fits authored wounds to the spawn maximum. A saved wound may
            // exceed that maximum until all independent and spell-owned effects have rebound.
            if ((delta.HpDamage.HasValue || delta.FatigueDamage.HasValue) && wo.EnsureCritter() is Critter actor)
            {
                if (!wo.IsDead && delta.HpDamage.HasValue) actor.Stats.HpDamage = delta.HpDamage.Value;
                if (delta.FatigueDamage.HasValue) actor.Stats.FatigueDamage = delta.FatigueDamage.Value;
            }
            if (delta.PoisonLevel.HasValue && wo.EnsureCritter() is Critter poisoned)
            {
                poisoned.Stats.PoisonLevel = delta.PoisonLevel.Value;
                if (delta.PoisonDamageSeconds.HasValue) poisoned.Stats.PoisonDamageSeconds = delta.PoisonDamageSeconds.Value;
                if (delta.PoisonRecoverySeconds.HasValue) poisoned.Stats.PoisonRecoverySeconds = delta.PoisonRecoverySeconds.Value;
            }
            return true;
        }

        // A door never becomes a window. Saves made before December 27, 2026 hold the bit of the kind the other way round,
        // and in three doors the number of another picture.
        private static uint KeepsKind(uint own, uint saved) => (own & ~Interaction.PortalState) | (saved & Interaction.PortalState);

        /// <summary>Diffs an object against its baseline and stores (or clears) its delta — call when its
        /// sector unloads and for every live object when a save is captured.</summary>
        public void Flush(WorldObject wo)
        {
            if (!wo) return;
            Baseline b = BaselineOf(wo);
            if (b == null) return;
            if (IsUntouched(wo, b))
            {
                if (b.HasRecord) Set(b, null);
                return;
            }

            ObjectDelta d = _emptyDelta ?? new ObjectDelta();
            _emptyDelta = null;
            if (wo.IsDead != b.Dead) d.Dead = wo.IsDead;
            if (wo.Off != b.Off && !wo.FollowsTheHour) d.Off = wo.Off;
            // A door's or a chest's lock is a bit of its flags, saved with them below; only another kind of
            // object keeps the word a script gave it here.
            if (wo.Locked != b.Locked && !ObjectLocks.IsLockable(wo)) d.Locked = wo.Locked;
            d.OriginalShapeArt = wo.OriginalShapeArt;
            if (wo.ArtId != b.ArtId) d.ArtId = wo.ArtId;
            if (wo.CritterFlags != b.CritterFlags) d.CritterFlags = wo.CritterFlags;
            if (!SameFlags(wo, b)) d.ObjectFlags = wo.ObjectFlags;
            if (wo.SpellFlags != b.SpellFlags) d.SpellFlags = wo.SpellFlags;
            if (wo.CritterFlags2 != b.CritterFlags2) d.CritterFlags2 = wo.CritterFlags2;
            if (wo.PortalFlags != b.PortalFlags) d.PortalFlags = wo.PortalFlags;
            if (wo.ContainerFlags != b.ContainerFlags) d.ContainerFlags = wo.ContainerFlags;
            if (wo.SceneryFlags != b.SceneryFlags) d.SceneryFlags = wo.SceneryFlags;
            if (wo.TrapFlags != b.TrapFlags) d.TrapFlags = wo.TrapFlags;
            if (wo.InvLocation != b.InvLocation) d.InvLocation = wo.InvLocation;
            if (wo.ParentOid != b.ParentOid) d.ParentOid = wo.ParentOid;
            if (wo.IsFollower != b.Follower) d.Follower = wo.IsFollower;
            if (wo.Type == ObjectType.Npc)
            {
                if (wo.StandpointDay != b.StandpointDay) d.StandpointDay = wo.StandpointDay;
                if (wo.StandpointNight != b.StandpointNight) d.StandpointNight = wo.StandpointNight;
                if (wo.TeleportMap != b.TeleportMap) d.TeleportMap = wo.TeleportMap;
                if (wo.WaypointCurrent != b.WaypointCurrent) d.WaypointCurrent = wo.WaypointCurrent;
            }
            if (wo.NpcFlags != b.NpcFlags) d.NpcFlags = wo.NpcFlags;
            if (!NpcCombatMemory.Same(wo.CombatMemory, b.CombatMemory)) d.CombatMemory = wo.CombatMemory?.Clone() ?? new NpcCombatMemory();
            if (wo.FleeingFromOid != b.FleeingFromOid) d.FleeingFromOid = wo.FleeingFromOid ?? "";
            if (wo.LeaderOid != b.LeaderOid) d.LeaderOid = wo.LeaderOid ?? "";
            if (wo.WhosInMeOid != b.WhosInMeOid) d.WhosInMeOid = wo.WhosInMeOid ?? "";
            if (!SameFollowerOrder(wo.FollowerOids, b.FollowerOids))
                d.FollowerOids = wo.FollowerOids != null ? new List<string>(wo.FollowerOids) : new List<string>();
            if (wo.RespawnAtMs != b.RespawnAtMs) d.RespawnAtMs = wo.RespawnAtMs;
            if (wo.RelockAtMs != b.RelockAtMs) d.RelockAtMs = wo.RelockAtMs;
            if (wo.AdditionalLockEvents?.Count > 0) d.AdditionalLockEvents = wo.AdditionalLockEvents.ToArray();
            if (wo.UnjamAtMs != b.UnjamAtMs) d.UnjamAtMs = wo.UnjamAtMs;
            if (wo.ClosesItself) d.ClosesItself = true;
            if (wo.RestockAtMs != b.RestockAtMs) d.RestockAtMs = wo.RestockAtMs;
            if (wo.DecayAtMs != b.DecayAtMs) d.DecayAtMs = wo.DecayAtMs;
            if (wo.InventorySource != b.InventorySource) d.InventorySource = wo.InventorySource;
            if (wo.GeneratorData != b.GeneratorData) d.GeneratorData = wo.GeneratorData;
            if (wo.WaitUntilMs != b.WaitUntilMs) d.WaitUntilMs = wo.WaitUntilMs;
            if (wo.HpAdjustment != b.HpAdjustment) d.HpAdjustment = wo.HpAdjustment;
            if (wo.AutoLevelScheme != b.AutoLevelScheme) d.AutoLevelScheme = wo.AutoLevelScheme;
            if (wo.HasGrown) d.Growth = CritterGrowthRecord.Capture(wo);
            int alignment = wo.StatBase != null && wo.StatBase.Length > 19 ? wo.StatBase[19] : 0;
            if (alignment != b.Alignment) d.Alignment = alignment;
            if (wo.ExperienceWorth != b.ExperienceWorth) d.ExperienceWorth = wo.ExperienceWorth;
            if (wo.ExperiencePool != b.ExperiencePool) d.ExperiencePool = wo.ExperiencePool;
            if (wo.ManaStore != b.ManaStore) d.ManaStore = wo.ManaStore;
            if (wo.ManaRechargeDebt != b.ManaRechargeDebt) d.ManaRechargeDebt = wo.ManaRechargeDebt;
            if (wo.ManaRechargeElapsed != b.ManaRechargeElapsed) d.ManaRechargeElapsed = wo.ManaRechargeElapsed;
            // Only a combat focus restores aggression. Surrender retains its own danger source.
            if (wo.Type == ObjectType.Npc && !wo.IsDead && NpcCombatant.TryGet(wo, out NpcCombatant brain) && brain.enabled && !brain.Panicked)
                d.Hostile = true;
            if (wo.FirstHeartbeatDone != b.FirstHeartbeatDone) d.FirstHeartbeatDone = wo.FirstHeartbeatDone;
            if (b.ScriptNumbers != null || wo.HasAttachedScripts)
            {
                foreach (Sap sap in ScriptAttachmentPoints)
                {
                    int number = wo.ScriptNumber(sap);
                    int authored = b.ScriptNumbers != null && b.ScriptNumbers.TryGetValue((int)sap, out int n) ? n : 0;
                    if (number != authored)
                        (d.ScriptNumbers ??= new Dictionary<int, int>())[(int)sap] = number;
                }
            }

            // Critters move via their transform (WorldObject.Tile stays the authored spawn) — persist where
            // they actually ARE, so corpses stay where they fell and followers hold their spot.
            if (wo.Type == ObjectType.Npc || wo.Type == ObjectType.Pc)
            {
                Vector2Int live = IsoProjection.WorldToTile(wo.transform.position, PixelsPerUnit);
                if (live != b.Tile) { d.TileX = live.x + RenderOrigin.x; d.TileY = live.y + RenderOrigin.y; } // → GLOBAL
            }

            // Current HP lives on the critter once one exists (combat damage), else on the WorldObject.
            int hpDamage = wo.Critter != null ? wo.Critter.Stats.HpDamage : wo.HpDamage;
            if (wo.IsDead && wo.Critter != null) hpDamage = System.Math.Max(hpDamage, b.HpDamage); // keep the kill sentinel
            if (hpDamage != b.HpDamage) d.HpDamage = hpDamage;

            if (wo.Critter != null)
            {
                if (wo.Critter.Stats.FatigueDamage != b.FatigueDamage) d.FatigueDamage = wo.Critter.Stats.FatigueDamage;
                if (wo.Critter.BaseMagickPoints != b.MagickPointsBase) d.MagickPointsBase = wo.Critter.BaseMagickPoints;
                if (wo.Critter.BaseTechPoints != b.TechPointsBase) d.TechPointsBase = wo.Critter.BaseTechPoints;
            }

            if (wo.Critter is NpcCharacter npc)
            {
                if (npc.Reaction != b.Reaction) d.Reaction = npc.Reaction;
                if (npc.Met != b.Met) d.Met = npc.Met;
                if (npc.Gold != b.Gold) d.Gold = npc.Gold;
            }

            Dictionary<int, long> slots = null;
            if (wo.ScriptSlotsView != null)
                foreach (KeyValuePair<int, WorldObject.ScriptSlotState> s in wo.ScriptSlotsView)
                {
                    long value = s.Value.Flags | ((long)s.Value.Counters << 32);
                    long authored = b.ScriptSlots != null && b.ScriptSlots.TryGetValue(s.Key, out long saved) ? saved : 0;
                    if (value != authored) (slots ??= new Dictionary<int, long>())[s.Key] = value;
                }
            d.ScriptSlots = slots;
            CritterStatusRecord status = SpellSaveMapper.CaptureStatus(wo.Critter);
            if (status != null && !status.SameAs(b.Status)) d.Status = status;
            if (wo.Critter != null)
            {
                List<ActiveEffectRecord> effects = SpellSaveMapper.CaptureEffects(wo.Critter);
                // Keep an explicit empty list when loading must remove authored effects.
                if (effects.Count > 0 || wo.HasLiveAuthoredEffects) d.ActiveEffects = effects;
            }
            if (wo.Critter != null && (wo.Critter.Stats.PoisonLevel != b.PoisonLevel ||
                wo.Critter.Stats.PoisonDamageSeconds != b.PoisonDamageSeconds ||
                wo.Critter.Stats.PoisonRecoverySeconds != b.PoisonRecoverySeconds))
            {
                d.PoisonLevel = wo.Critter.Stats.PoisonLevel;
                d.PoisonDamageSeconds = wo.Critter.Stats.PoisonDamageSeconds;
                d.PoisonRecoverySeconds = wo.Critter.Stats.PoisonRecoverySeconds;
            }

            if (d.IsEmpty)
            {
                _emptyDelta = d;
                if (b.HasRecord) Set(b, null);
            }
            else Set(b, d);
        }

        /// <summary>A thing without a mind that is as the map data made it: nearly every wall and
        /// piece of scenery, thousands of them at each save. It says so only when the comparisons of
        /// <see cref="Flush"/> would find nothing; a field added there belongs here too.</summary>
        internal static bool IsUntouched(WorldObject wo, Baseline b)
            => wo.Type != ObjectType.Npc && wo.Type != ObjectType.Pc && wo.Critter == null && !wo.HasGrown
               && wo.ArtId == b.ArtId && wo.OriginalShapeArt == null && SameFlags(wo, b) && wo.SpellFlags == b.SpellFlags
               && wo.IsDead == b.Dead && (wo.Off == b.Off || wo.FollowsTheHour) && wo.Locked == b.Locked && wo.IsFollower == b.Follower
               && wo.HpDamage == b.HpDamage && wo.HpAdjustment == b.HpAdjustment
               && wo.PortalFlags == b.PortalFlags && wo.ContainerFlags == b.ContainerFlags && wo.SceneryFlags == b.SceneryFlags
               && wo.TrapFlags == b.TrapFlags && wo.CritterFlags == b.CritterFlags && wo.CritterFlags2 == b.CritterFlags2 && wo.NpcFlags == b.NpcFlags
               && wo.InvLocation == b.InvLocation && wo.ParentOid == b.ParentOid
               && wo.RespawnAtMs == b.RespawnAtMs && wo.RelockAtMs == b.RelockAtMs && wo.UnjamAtMs == b.UnjamAtMs && !wo.ClosesItself
               && wo.RestockAtMs == b.RestockAtMs && wo.DecayAtMs == b.DecayAtMs && wo.WaitUntilMs == b.WaitUntilMs
               && !(wo.AdditionalLockEvents?.Count > 0) && wo.InventorySource == b.InventorySource && wo.GeneratorData == b.GeneratorData
               && wo.ExperienceWorth == b.ExperienceWorth && wo.ExperiencePool == b.ExperiencePool && wo.AutoLevelScheme == b.AutoLevelScheme
               && wo.ManaStore == b.ManaStore && wo.ManaRechargeDebt == b.ManaRechargeDebt && wo.ManaRechargeElapsed == b.ManaRechargeElapsed
               && wo.FirstHeartbeatDone == b.FirstHeartbeatDone && wo.StatBase == null && b.Alignment == 0
               && wo.LeaderOid == b.LeaderOid && wo.FleeingFromOid == b.FleeingFromOid && wo.WhosInMeOid == b.WhosInMeOid
               && wo.CombatMemory == null && b.CombatMemory == null && wo.FollowerOids == null && b.FollowerOids == null
               && HasAuthoredScripts(wo, b);

        // The clock switches a lamp of the streets on and off, and will do so again after a load: OF_OFF of
        // one is not a change. Without this every lamp of a town would go into the save at each dusk. Nor is it one that a
        // creature stands in water: its tile says so.
        private static bool SameFlags(WorldObject wo, Baseline b)
            => ((wo.ObjectFlags ^ b.ObjectFlags) & (wo.FollowsTheHour ? ~2u : WorldState.IsCritter(wo) ? ~WorldObject.Wading : ~0u)) == 0;

        private static bool HasAuthoredScripts(WorldObject wo, Baseline b)
        {
            if (b.ScriptNumbers != null || wo.HasAttachedScripts)
                foreach (Sap sap in ScriptAttachmentPoints)
                    if (wo.ScriptNumber(sap) != (b.ScriptNumbers != null && b.ScriptNumbers.TryGetValue((int)sap, out int number) ? number : 0)) return false;
            if (wo.ScriptSlotsView != null)
                foreach (KeyValuePair<int, WorldObject.ScriptSlotState> slot in wo.ScriptSlotsView)
                    if ((slot.Value.Flags | ((long)slot.Value.Counters << 32))
                        != (b.ScriptSlots != null && b.ScriptSlots.TryGetValue(slot.Key, out long saved) ? saved : 0)) return false;
            return true;
        }

        /// <summary>Whether <see cref="Flush"/> would leave everything as it is. Only reads, so several
        /// threads may ask at once; false says no more than that Flush has to look.</summary>
        internal bool IsUnchanged(WorldObject wo)
        {
            Baseline b = wo.SaveBaseline;
            return b != null && b.Store == _mark && ReferenceEquals(b.Oid, wo.Oid) && !b.HasRecord && IsUntouched(wo, b);
        }

        private Baseline BaselineOf(WorldObject wo)
        {
            Baseline baseline = wo.SaveBaseline;
            if (baseline != null && baseline.Store == _mark && ReferenceEquals(baseline.Oid, wo.Oid)) return baseline;
            // A body made anew under the id of a placed object has no link yet.
            if (string.IsNullOrEmpty(wo.Oid) || !_baselines.TryGetValue(wo.Oid, out baseline)) return null;
            wo.Oid = baseline.Oid; // the same text, for the comparison above
            wo.SaveBaseline = baseline;
            return baseline;
        }

        private void Forget(string oid)
        {
            if (!_baselines.TryGetValue(oid, out Baseline baseline)) return;
            baseline.Store = null;
            _baselines.Remove(oid);
        }

        /// <summary>Drops the baseline of a sector's own object once its sector is gone (its changes were
        /// flushed first). There are hundreds of them in a sector, and nothing asks about one that is not
        /// in the world; an object with an id keeps its baseline — <see cref="HasBaseline"/> is how an
        /// item is known to come from map data.</summary>
        public void Release(WorldObject wo)
        {
            if (wo && IsSectorObjectKey(wo.Oid)) Forget(wo.Oid);
        }

        /// <summary>An item carried by the player (or a follower) that ORIGINATED in map data must not
        /// rematerialize there — mark its map entry as player-owned (the tombstone).</summary>
        public void MarkCarriedByPlayer(WorldObject item)
        {
            if (item == null || string.IsNullOrEmpty(item.Oid) || !_baselines.TryGetValue(item.Oid, out Baseline b)) return;
            Set(b, new ObjectDelta { ParentOid = PlayerRoot });
        }

        public void ForgetPlacement(string oid)
        {
            if (!_baselines.TryGetValue(oid, out Baseline baseline)) return;
            Set(baseline, null);
            Forget(oid);
        }

        /// <summary>An object consumed out of existence (e.g. a gold pile absorbed into a purse).</summary>
        public void MarkRemoved(WorldObject wo)
        {
            if (wo == null || string.IsNullOrEmpty(wo.Oid) || !_baselines.TryGetValue(wo.Oid, out Baseline b)) return;
            Set(b, new ObjectDelta { Removed = true });
        }

        /// <summary>Whether a change is stored for an object of a map.</summary>
        internal bool HasRecord(string map, string oid) => For(map, oid) != null;

        /// <summary>Whether this OID came from map data (has a baseline) — player-created items don't.</summary>
        public bool HasBaseline(string oid) => oid != null && _baselines.ContainsKey(oid);

        internal bool HasFollowerOf(string leaderOid)
        {
            foreach (var map in _maps.Values)
                foreach (ObjectDelta delta in map.Values)
                    if (delta?.LeaderOid == leaderOid) return true;
            return false;
        }

        internal Vector2Int? AuthoredTile(WorldObject obj)
            => BaselineOf(obj)?.Tile;

        private ObjectDelta For(string map, string oid)
            => map != null && _maps.TryGetValue(map, out Dictionary<string, ObjectDelta> table)
               && table.TryGetValue(oid, out ObjectDelta delta) ? delta : null;

        private void Set(Baseline baseline, ObjectDelta delta)
        {
            if (baseline.Map == null) return;
            if (!_maps.TryGetValue(baseline.Map, out Dictionary<string, ObjectDelta> table))
                _maps[baseline.Map] = table = new Dictionary<string, ObjectDelta>();
            if (delta == null) table.Remove(baseline.Oid);
            else table[baseline.Oid] = delta;
            baseline.HasRecord = delta != null;
        }

        private static Baseline Capture(WorldObject wo, string map) => new Baseline
        {
            Map = map,
            Dead = wo.IsDead,
            Off = wo.Off,
            Locked = wo.Locked,
            Follower = wo.IsFollower,
            Met = false,               // authored objects are always un-met
            FirstHeartbeatDone = wo.FirstHeartbeatDone,
            ScriptNumbers = CaptureScriptNumbers(wo),
            ScriptSlots = CaptureScriptSlots(wo),
            HpDamage = wo.HpDamage,
            FatigueDamage = wo.Critter?.Stats.FatigueDamage ?? 0,
            HpAdjustment = wo.HpAdjustment,
            AutoLevelScheme = wo.AutoLevelScheme,
            Alignment = wo.StatBase != null && wo.StatBase.Length > 19 ? wo.StatBase[19] : 0,
            MagickPointsBase = wo.Critter?.BaseMagickPoints ?? (wo.StatBase != null && wo.StatBase.Length > 22 ? wo.StatBase[22] : 0),
            TechPointsBase = wo.Critter?.BaseTechPoints ?? (wo.StatBase != null && wo.StatBase.Length > 23 ? wo.StatBase[23] : 0),
            ExperienceWorth = wo.ExperienceWorth,
            ExperiencePool = wo.ExperiencePool,
            ManaStore = wo.ManaStore,
            ManaRechargeDebt = wo.ManaRechargeDebt,
            ManaRechargeElapsed = wo.ManaRechargeElapsed,
            Status = SpellSaveMapper.CaptureStatus(wo.Critter),
            PoisonLevel = wo.Critter?.Stats.PoisonLevel ?? 0,
            PoisonDamageSeconds = wo.Critter?.Stats.PoisonDamageSeconds ?? -1f,
            PoisonRecoverySeconds = wo.Critter?.Stats.PoisonRecoverySeconds ?? -1f,
            CritterFlags = wo.CritterFlags,
            ObjectFlags = wo.ObjectFlags,
            SpellFlags = wo.SpellFlags,
            CritterFlags2 = wo.CritterFlags2,
            PortalFlags = wo.PortalFlags,
            ContainerFlags = wo.ContainerFlags,
            SceneryFlags = wo.SceneryFlags,
            TrapFlags = wo.TrapFlags,
            InvLocation = wo.InvLocation,
            Reaction = wo.ReactionBase, // NpcCharacter starts at ReactionBase
            Gold = 0,                   // critter purses start empty (piles are items)
            StandpointDay = wo.StandpointDay,
            StandpointNight = wo.StandpointNight,
            TeleportMap = wo.TeleportMap,
            WaypointCurrent = wo.WaypointCurrent,
            NpcFlags = wo.NpcFlags,
            FleeingFromOid = wo.FleeingFromOid,
            CombatMemory = wo.CombatMemory?.Clone(),
            LeaderOid = wo.LeaderOid,
            WhosInMeOid = wo.WhosInMeOid,
            WaitUntilMs = wo.WaitUntilMs,
            RespawnAtMs = wo.RespawnAtMs,
            RelockAtMs = wo.RelockAtMs,
            UnjamAtMs = wo.UnjamAtMs,
            RestockAtMs = wo.RestockAtMs,
            DecayAtMs = wo.DecayAtMs,
            InventorySource = wo.InventorySource,
            GeneratorData = wo.GeneratorData,
            FollowerOids = wo.FollowerOids != null ? new List<string>(wo.FollowerOids) : null,
            ArtId = wo.ArtId,
            ParentOid = wo.ParentOid,
            Tile = wo.Tile,
        };

        private static bool SameFollowerOrder(IReadOnlyList<string> first, IReadOnlyList<string> second)
        {
            if (first == null || second == null) return first == second;
            if (first.Count != second.Count) return false;
            for (int i = 0; i < first.Count; i++) if (first[i] != second[i]) return false;
            return true;
        }

        private static Dictionary<int, long> CaptureScriptSlots(WorldObject wo)
        {
            Dictionary<int, long> slots = null;
            if (wo.ScriptSlotsView != null)
                foreach (KeyValuePair<int, WorldObject.ScriptSlotState> slot in wo.ScriptSlotsView)
                    (slots ??= new Dictionary<int, long>())[slot.Key] = slot.Value.Flags | ((long)slot.Value.Counters << 32);
            return slots;
        }

        private static Dictionary<int, int> CaptureScriptNumbers(WorldObject wo)
        {
            if (!wo.HasAttachedScripts) return null;
            Dictionary<int, int> numbers = null;
            foreach (Sap sap in ScriptAttachmentPoints)
            {
                int number = wo.ScriptNumber(sap);
                if (number != 0) (numbers ??= new Dictionary<int, int>())[(int)sap] = number;
            }
            return numbers;
        }
    }
}
