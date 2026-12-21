using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // Inventories rolled from rules/InvenSource.mes (item.c 0x463B30-0x4641A0): a shop's stock, a chest's
    // loot, what a creature made at run time carries. A container or an NPC names a set; the set is a
    // range of coins and a list of (chance, item). Nothing is rolled when a map loads — placed stock is
    // in the map's files — and a shop is restocked only half a game day after the player looked into it,
    // and only while nobody watches.
    public sealed partial class ArcanumSectorDemo
    {
        private const uint SpawnOnce = 0x200, SpawnIndependent = 0x400; // OCOF_INVEN_SPAWN_ONCE / _INDEPENDENT
        private const int ItemPersistent = 0x2000;                      // OIF_PERSISTENT: a restock leaves it
        private const int RestockDelayMinMs = 43200000, RestockDelayMaxMs = 86400000; // item.c:2181

        // The engine has one generator for everything; only what is rolled here depends on its sequence.
        private readonly EngineRandom _stockRandom = new EngineRandom(System.Environment.TickCount);
        private readonly List<WorldObject> _restockTimers = new List<WorldObject>();
        // Stock that came back into the world with its restock already overdue.
        private readonly HashSet<WorldObject> _restockDueOnReturn = new HashSet<WorldObject>();

        private InvenSourceTable InvenSources
        {
            get
            {
                if (_invenSources == null && _vfs != null && _vfs.Exists("rules/invensource.mes"))
                {
                    _invenSources = InvenSourceTable.Read(MesReader.Read(_vfs.ReadAllBytes("rules/invensource.mes")));
                    // The buy lists are optional in the engine (invensource.c:107).
                    if (_vfs.Exists("rules/invensourcebuy.mes"))
                        _invenSources.ReadBuyLists(MesReader.Read(_vfs.ReadAllBytes("rules/invensourcebuy.mes")));
                }

                return _invenSources;
            }
        }

        /// <summary><c>item_inventory_source</c> (item.c:2204): a container's or an NPC's set — the
        /// player and everything else have none.</summary>
        private static int InventorySourceOf(WorldObject obj)
            => obj && (obj.Type == ObjectType.Container || obj.Type == ObjectType.Npc) ? obj.InventorySource : 0;

        /// <summary><c>sub_4640C0</c> (item.c:2166, retail 0x4640C0): the inventory window was opened on
        /// something that has a set — its restock is put half a game day ahead, replacing one already
        /// waiting. (The range is written as 12 to 24 hours; the generator's 15 bits make it 12 hours
        /// and up to 33 seconds.)</summary>
        public void ArmRestock(WorldObject obj)
        {
            if (InCreationMenu || InventorySourceOf(obj) == 0 || !_timeOfDay) return;
            obj.RestockAtMs = EventNowMs + _stockRandom.Between(RestockDelayMinMs, RestockDelayMaxMs);
            _restockDueOnReturn.Remove(obj);
            TrackRestock(obj);
        }

        private void TrackRestock(WorldObject obj)
        {
            if (!obj || obj.RestockAtMs <= 0 || _restockTimers.Contains(obj)) return;
            _restockTimers.Add(obj);
            if (_timeOfDay && obj.RestockAtMs <= _timeOfDay.Calendar.TotalMs) _restockDueOnReturn.Add(obj);
        }

        private void ProcessRestocks()
        {
            if (_timeOfDay) ProcessRestocks(_timeOfDay.Calendar.TotalMs);
        }

        /// <summary>Fires the restocks that are due. One that came due while its sector was away is
        /// tracked again when the object is materialized and is looked at then, as the engine looked
        /// at it at its hour: nobody was watching (<see cref="FiredAt"/>). It waits until the sectors
        /// its keeper may stand in are there.</summary>
        public void ProcessRestocks(long gameMs)
        {
            for (int i = _restockTimers.Count - 1; i >= 0; i--)
            {
                WorldObject obj = _restockTimers[i];
                if (obj && obj.RestockAtMs > gameMs) continue;
                bool onReturn = obj && _restockDueOnReturn.Contains(obj);
                if (onReturn && (IsArriving(obj) || !IsVicinityLoaded(obj))) continue;
                _restockTimers.RemoveAt(i);
                _restockDueOnReturn.Remove(obj);
                if (!obj || obj.RestockAtMs <= 0 || (obj.ObjectFlags & 1u) != 0) continue;
                long before = _firingAtMs;
                _firingAtMs = FiredAt(obj.RestockAtMs, gameMs);
                bool unwatched = onReturn && CameDueOnThisMap(obj.RestockAtMs, gameMs);
                obj.RestockAtMs = 0;
                try
                {
                    ConsiderRestock(obj, unwatched);
                }
                finally { _firingAtMs = before; }
            }

            _restockDueOnReturn.RemoveWhere(obj => !obj);
        }

        // The area a container's keeper is looked for in (VendorTradingOutOf) lies in sectors that are
        // loaded — or that the map does not have.
        private bool IsVicinityLoaded(WorldObject obj)
        {
            if (_worldState == null) return false;
            Vector2Int at = LiveTileOf(obj);
            for (int dy = -VicinityTiles; dy <= VicinityTiles; dy += 2 * VicinityTiles)
                for (int dx = -VicinityTiles; dx <= VicinityTiles; dx += 2 * VicinityTiles)
                {
                    Vector2Int sector = WorldState.SectorOf(at.x + dx, at.y + dy);
                    if (!_worldState.IsSectorLoaded(sector) && SectorExists(sector.x, sector.y)) return false;
                }

            return true;
        }

        /// <summary>The stock of an NPC — of the container it trades out of, when it has one — for the
        /// console and probes: the set, the container's flags, what is in it, when it is looked at
        /// again, whether it is on screen. <paramref name="action"/>: "arm" as a look into it does,
        /// "due" makes the pending restock fall due now, "roll" rolls the set at once.</summary>
        public string DescribeStock(WorldObject npc, string action = "")
        {
            if (!npc) return "no such NPC";
            WorldObject stock = SubstituteInventoryOf(npc);
            if (!stock) stock = npc;
            long now = _timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L;
            switch (action)
            {
                case "arm": ArmRestock(stock); break;
                case "roll": GenerateInventory(stock); break;
                case "due":
                    if (stock.RestockAtMs > 0) stock.RestockAtMs = now;
                    ProcessRestocks(now);
                    break;
            }

            int items = 0, coins = 0, rolled = 0;
            if (stock.Inventory != null)
            {
                foreach (WorldObject item in stock.Inventory)
                {
                    if (!item) continue;
                    if (item.Type == ObjectType.Gold) coins += item.GoldQuantity;
                    else items++;
                    if (item.Oid != null && item.Oid.StartsWith("STOCK_")) rolled++;
                }
            }

            if (stock == npc && npc.EnsureCritter() is Critter keeper) coins = keeper.Gold;
            string wait = stock.RestockAtMs <= 0 ? "none"
                : ((stock.RestockAtMs - now) / (double)GameCalendar.MsPerHour).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "h";
            return $"stock={(stock == npc ? "own" : "store")} set={stock.InventorySource} flags=0x{stock.ContainerFlags:x} items={items}"
                + $" rolled={rolled} coins={coins} restock={wait} onscreen={IsOnScreen(stock)}"
                + $" vendor={(stock == npc ? "-" : VendorTradingOutOf(stock) ? "near" : "none")}";
        }

        /// <summary><c>sub_463C60</c> (item.c:2003, retail 0x463C60) — the restock event, and what every
        /// object made at run time goes through:
        /// <list type="bullet">
        /// <item>an NPC: rolled now, unless it is dead or follows the player;</item>
        /// <item>a container that restocks on its own (<c>SPAWN_INDEPENDENT</c>): rolled now;</item>
        /// <item>any other container: put off by another half day while it is on screen; off screen,
        /// rolled only when a living NPC without a leader nearby trades out of it — that NPC first.</item>
        /// </list>
        /// After a roll, or an attempt nobody qualified for, nothing is waiting any more: the next one is
        /// armed by the next look into the inventory. <paramref name="unwatched"/>: the event came due
        /// while the container's sector was not loaded, so it was not on screen at its hour.</summary>
        public void ConsiderRestock(WorldObject obj, bool unwatched = false)
        {
            if (InventorySourceOf(obj) == 0) return;
            if (obj.Type == ObjectType.Npc)
            {
                if (obj.IsDead || FollowerRules.PcLeader(obj, FindNpcLeader)) return;
                GenerateInventory(obj);
                return;
            }

            if ((obj.ContainerFlags & SpawnIndependent) != 0)
            {
                GenerateInventory(obj);
                return;
            }

            if (!unwatched && IsOnScreen(obj))
            {
                ArmRestock(obj);
                return;
            }

            WorldObject vendor = VendorTradingOutOf(obj);
            if (!vendor || vendor.IsDead || FollowerRules.PcLeader(vendor, FindNpcLeader)) return;
            ConsiderRestock(vendor);
            GenerateInventory(obj);
        }

        // object_list_vicinity + critter_substitute_inventory_get (object.c:3518, critter.c:2055): the first
        // NPC that is switched on, stands within the window-sized area around the container, has no leader
        // of any kind and names the container as the inventory it trades out of (within 20 tiles).
        private WorldObject VendorTradingOutOf(WorldObject container)
        {
            if (_worldState == null || container.Oid == null) return null;
            Vector2Int at = LiveTileOf(container);
            foreach (WorldObject npc in _worldState.Objects)
            {
                if (!npc || npc.Type != ObjectType.Npc || npc.Off || (npc.ObjectFlags & 1u) != 0) continue;
                if (npc.SubstituteInventoryOid != container.Oid) continue;
                Vector2Int tile = LiveTileOf(npc);
                if (Mathf.Abs(tile.x - at.x) > VicinityTiles || Mathf.Abs(tile.y - at.y) > VicinityTiles) continue;
                if (SubstituteInventoryOf(npc) == container) return npc;
            }

            return null;
        }

        // The tile rectangle that bounds the 800×600 view centred on a tile: 300/40 + 400/80 tiles each way.
        private const int VicinityTiles = 12;

        // object_get_rect against the view (item.c:2040): the object's picture overlaps what the camera shows.
        private bool IsOnScreen(WorldObject obj)
        {
            Camera cam = _stockCamera ? _stockCamera : _stockCamera = Camera.main;
            if (!cam || !obj) return false;
            Bounds bounds = obj.View ? obj.View.bounds : new Bounds(obj.transform.position, Vector3.zero);
            float halfHeight = cam.orthographicSize, halfWidth = halfHeight * cam.aspect;
            Vector3 centre = cam.transform.position;
            return bounds.min.x < centre.x + halfWidth && bounds.max.x > centre.x - halfWidth
                && bounds.min.y < centre.y + halfHeight && bounds.max.y > centre.y - halfHeight;
        }

        private Camera _stockCamera;

        /// <summary><c>sub_463E20</c> (item.c:2072, retail 0x463E20): everything the object holds that is
        /// not marked persistent is destroyed — what the player sold, the coins, an NPC's worn things —
        /// and only then is the set looked at: coins from its range (given only if more than none), one
        /// roll of a hundred per entry in the file's order, and an NPC puts on the best of what it got.
        /// A container that spawns once (<c>SPAWN_ONCE</c>) first seeds the generator from where it
        /// stands and who the player is — the same character finds the same things in it — and
        /// afterwards has neither the flag nor the set.</summary>
        public void GenerateInventory(WorldObject obj)
        {
            if (!obj || (obj.Type != ObjectType.Container && obj.Type != ObjectType.Npc)) return;
            GenerateInventoryFromSource(obj);
        }

        private void GenerateInventoryFromSource(WorldObject obj)
        {
            bool once = obj.Type == ObjectType.Container && (obj.ContainerFlags & SpawnOnce) != 0;
            int source = obj.InventorySource;

            if (obj.Inventory != null)
            {
                foreach (WorldObject item in new List<WorldObject>(obj.Inventory))
                    if (item && (item.ItemFlags & ItemPersistent) == 0) NotifyObjectConsumed(item);
            }

            Critter keeper = obj.Type == ObjectType.Container ? null : obj.EnsureCritter();
            if (keeper != null && !(obj.GoldPurse && (obj.GoldPurse.ObjectFlags & 1u) == 0)) keeper.Gold = 0;
            if (source == 0) return;
            InvenSourceSet set = InvenSources?.Get(source);

            if (once) _stockRandom.Seed(SpawnOnceSeed(obj));
            if (set != null)
            {
                int coins = _stockRandom.Between(set.MinCoins, set.MaxCoins);
                if (coins > 0) GiveStockCoins(obj, keeper, coins);
                int made = 0;
                foreach ((int rate, int basicPrototype) in set.Items)
                {
                    if (_stockRandom.Between(1, 100) > rate) continue; // the roll is made for every entry
                    if (StockItem(obj, keeper, basicPrototype)) made++;
                }

                if (LogHeartbeats)
                    Debug.Log($"[Stock] '{obj.DisplayName}' rolled set {source} ('{set.Name}'): {coins} coin(s), {made} item(s).", obj);
            }

            if (obj.Type == ObjectType.Npc) obj.NpcFlags |= CheckWield; // item_wield_best_all, on its next look
            if (once)
            {
                obj.InventorySource = 0;
                obj.ContainerFlags &= ~SpawnOnce;
            }
        }

        /// <summary><c>item_identify_all</c> (item.c:2297): every item a container or a creature holds
        /// becomes identified — what barter does to a keeper's goods and its store's when it opens
        /// (inven_ui.c:686), unless the NPC follows the player.</summary>
        public void IdentifyAllOf(WorldObject holder)
        {
            if (!holder || holder.Inventory == null) return;
            foreach (WorldObject item in holder.Inventory)
                if (item) item.ItemFlags |= 0x1; // OIF_IDENTIFIED
        }

        // The low half of the packed location is the tile's X; then race times background, gender, and the
        // characters of the player's name multiplied in pairs (item.c:2118-2140).
        private int SpawnOnceSeed(WorldObject obj)
        {
            int seed = GlobalTileOf(obj).x;
            Saves.PlayerSaveData profile = _saves?.Data?.Player;
            Critter pc = LocalCritter;
            if (pc == null) return seed;
            seed += (int)pc.Race * (profile != null ? profile.Background : 0);
            seed += profile != null && profile.Female ? 0 : 1; // GENDER_FEMALE = 0, GENDER_MALE = 1
            string name = _playerObject ? _playerObject.DisplayName ?? "" : "";
            for (int i = 0; i < name.Length; i += 2)
                seed = unchecked(seed + (sbyte)(i + 1 < name.Length ? name[i + 1] : '\0') * (sbyte)name[i]);
            return seed;
        }

        private void GiveStockCoins(WorldObject obj, Critter keeper, int coins)
        {
            if (keeper != null)
            {
                keeper.Gold += coins;
                return;
            }

            WorldObject pile = CreateItemFromBasicPrototype(GoldPurses.GoldPrototype, $"GOLD_{System.Guid.NewGuid():N}");
            if (!pile) return;
            pile.GoldQuantity = coins;
            InsertCreatedItem(pile, obj);
        }

        // mp_object_create + item_transfer: an item the holder cannot take is destroyed and the list goes on.
        private bool StockItem(WorldObject obj, Critter keeper, int basicPrototype)
        {
            WorldObject item = CreateItemFromBasicPrototype(basicPrototype, $"STOCK_{System.Guid.NewGuid():N}");
            if (!item) return false;
            if (keeper != null && IsTooHeavyFor(item, obj))
            {
                NotifyObjectConsumed(item);
                return false;
            }

            // item_insert joins rounds of a kind already held into one stack (item.c:3715).
            if (item.Type == ObjectType.Ammo && obj.Inventory != null)
            {
                WorldObject stack = obj.Inventory.Find(held => held && held.Type == ObjectType.Ammo && held.AmmoItemType == item.AmmoItemType);
                if (stack)
                {
                    stack.AmmoQuantity += item.AmmoQuantity;
                    NotifyObjectConsumed(item);
                    return true;
                }
            }

            if (InsertCreatedItem(item, obj)) return true;
            NotifyObjectConsumed(item);
            return false;
        }
    }
}
