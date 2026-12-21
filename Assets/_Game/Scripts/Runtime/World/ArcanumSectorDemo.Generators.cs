using System.Collections.Generic;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // Monster generators (monstergen.c 0x4BA500-0x4BAB30, ai.c 0x4AD200): an NPC flagged as a generator
    // is switched off and never acts — no script of it ever runs — and on its AI tick, while the player
    // is within thirty tiles, makes copies of itself: up to so many alive at once, so many in all, by
    // day or by night, perhaps only where nobody sees. The copy is the creature the player meets; two
    // shopkeepers of the shipped game are such copies.
    public sealed partial class ArcanumSectorDemo
    {
        private const int GeneratorRange = 30;          // sub_4AD420: the AI tick's own reach
        private const long GeneratorPollMs = 5000;      // … and its pace beyond it (ai.c:2936)
        private const uint OfOff = 0x2;

        private readonly MonsterGenerators _generators = new MonsterGenerators();

        /// <summary><see cref="Script.IScriptHost"/>: <c>SAT_TOGGLE_MONSTER_GENERATOR</c> (script.c:2548).</summary>
        public void ToggleMonsterGenerator(int id) => _generators.Toggle(id);

        /// <summary><see cref="Script.IScriptHost"/>: <c>SCT_MONSTERGEN_DISABLED</c> (script.c:1375).</summary>
        public bool MonsterGeneratorDisabled(int id) => _generators.IsDisabled(id);

        private static bool IsGenerator(WorldObject obj)
            => obj && obj.Type == ObjectType.Npc && MonsterGenerators.IsGenerator(obj.NpcFlags);

        // ai_timeevent_process for a generator (ai.c:2890-2905): nothing but monstergen_process, and only
        // within reach of the player and outside turn-based combat; the next look comes after the
        // generator's own interval, or — out of reach — five game seconds later.
        private void TickGenerator(WorldObject generator, Vector2Int playerTile)
        {
            if (!_timeOfDay) return;
            long now = _timeOfDay.Calendar.TotalMs;
            if (now < generator.NextGeneratorMs) return;
            if (Combat.TurnBasedActive || TileDistance(playerTile, LiveTileOf(generator)) > GeneratorRange)
            {
                generator.NextGeneratorMs = now + GeneratorPollMs;
                return;
            }

            RunGenerator(generator);
            generator.NextGeneratorMs = now + MonsterGenerators.IntervalMs(generator.NpcFlags);
        }

        // monstergen_process + monstergen_generate. Returns how many creatures were made.
        private int RunGenerator(WorldObject generator)
        {
            GeneratorInfo info = GeneratorInfo.Unpack(generator.GeneratorData);
            int wanted = _generators.HowMany(info, _timeOfDay.IsDay, IsTileOnScreen(LiveTileOf(generator)));
            int made = 0;
            for (int i = 0; i < wanted; i++)
            {
                if (!CloneGenerator(generator, GeneratorSpot(generator, info), null, withInventory: true)) break;
                made++;
            }

            if (made == 0) return 0;
            _generators.SetAlive(info.Id, _generators.Alive(info.Id) + made);
            if ((info.Flags & GeneratorInfo.IgnoreTotal) == 0)
            {
                info.Made += made;
                generator.GeneratorData = info.Pack();
            }

            return made;
        }

        // monstergen_generate (monstergen.c:406): a generator of one keeps its creature on its own tile;
        // another tries ten times a tile one to five tiles off in a random direction — free to stand on,
        // and out of sight when the generator works only unseen — and falls back on its own tile.
        private Vector2Int GeneratorSpot(WorldObject generator, GeneratorInfo info)
        {
            Vector2Int home = LiveTileOf(generator);
            if (info.MaxConcurrent == 1) return home;
            bool unseen = (info.Flags & GeneratorInfo.InactiveOnScreen) != 0;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                int distance = RandomBetween(1, 5), direction = RandomBetween(0, 8);
                if (direction >= 8) continue; // the engine rolls nine values; the ninth moves nowhere
                Vector2Int tile = home + IsoProjection.DirDelta[direction] * distance;
                if (!_worldState.IsWalkable(tile.x, tile.y) || CritterAt(tile)) continue;
                if (unseen && IsTileOnScreen(tile)) continue;
                return tile;
            }

            return home;
        }

        // The object's rectangle against the view, for something that is switched off and has no picture
        // to measure: its tile, with a tile's breadth around it.
        private bool IsTileOnScreen(Vector2Int tile)
        {
            Camera cam = _stockCamera ? _stockCamera : _stockCamera = Camera.main;
            if (!cam) return false;
            Vector3 at = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit), centre = cam.transform.position;
            float halfHeight = cam.orthographicSize + 1f, halfWidth = cam.orthographicSize * cam.aspect + 1f;
            return Mathf.Abs(at.x - centre.x) < halfWidth && Mathf.Abs(at.y - centre.y) < halfHeight;
        }

        /// <summary><c>object_duplicate</c> of a generator, then <c>monstergen_remove</c> and the mark
        /// (monstergen.c:470-490): a creature of the generator's prototype that takes over everything the
        /// generator was authored with — name, scripts, faction, dialog, shop — and a copy of each thing
        /// it holds; no longer a generator, switched on, vulnerable, marked as generated, and at home on
        /// the tile it appears on. Its inventory set, if it has one, is rolled as for anything made at
        /// run time. <paramref name="oid"/> names it when it is rebuilt from a save.</summary>
        private WorldObject CloneGenerator(WorldObject generator, Vector2Int tile, string oid, bool withInventory)
        {
            if (!generator) return null;
            WorldObject clone = SpawnSummon(generator.PrototypeNumber, tile, stock: false);
            if (!clone) return null;
            clone.CopyAuthoredStateFrom(generator);
            clone.Oid = oid ?? $"GEN_{System.Guid.NewGuid():N}";
            clone.ClonedFromOid = generator.Oid;
            clone.NpcFlags = (clone.NpcFlags & ~MonsterGenerators.Generator) | MonsterGenerators.Generated;
            clone.ObjectFlags &= ~(OfOff | OF_Invulnerable);
            clone.Off = false;
            clone.Invulnerable = false;
            clone.FirstHeartbeatDone = true; // its first tick is an ordinary one (sub_4AD6E0: param 0)
            Vector2Int global = tile + _worldDeltas.RenderOrigin;
            clone.StandpointDay = clone.StandpointNight = ((long)global.x & 0xFFFFFFFFL) | ((long)global.y << 32);
            clone.StandpointSnapDone = true;
            clone.SetArt(clone.ArtId);
            _worldState.RegisterByOid(clone);
            if (!_permanentSpellObjects.Contains(clone)) _permanentSpellObjects.Add(clone);

            if (withInventory && generator.Inventory != null)
            {
                foreach (WorldObject item in generator.Inventory)
                {
                    if (!item) continue;
                    WorldObject copy = CreateItemFromProto(item.PrototypeNumber, item.InvLocation, $"GENITEM_{System.Guid.NewGuid():N}");
                    if (!copy) continue;
                    string itemOid = copy.Oid;
                    Sprite icon = copy.Icon;
                    copy.CopyAuthoredStateFrom(item);
                    copy.Oid = itemOid;
                    copy.Icon = icon;
                    copy.InvLocation = item.InvLocation;
                    copy.ParentOid = clone.Oid;
                    copy.ObjectFlags |= 0x1000u; // OF_INVENTORY
                    clone.EnsureInventory().Add(copy);
                    copy.transform.SetParent(clone.transform, false);
                }

                RefreshEquipment(clone);
                ConsiderRestock(clone);
            }

            return clone;
        }

        /// <summary><c>monstergen_notify_killed</c> (monstergen.c:503, retail 0x4BAB30): the death of a
        /// creature a generator made frees its place. Only a death does — one removed any other way is
        /// counted alive for ever.</summary>
        private void NotifyGeneratedKilled(WorldObject victim)
        {
            if (!victim || victim.Type != ObjectType.Npc || (victim.NpcFlags & MonsterGenerators.Generated) == 0) return;
            int id = GeneratorInfo.Unpack(victim.GeneratorData).Id;
            _generators.SetAlive(id, _generators.Alive(id) - 1);
        }

        /// <summary>The generators in the loaded sectors, for the console and probes: id, what they make,
        /// alive against concurrent, made against total, flags, the interval, whether switched off.
        /// <paramref name="action"/>: "run" lets each within reach make an attempt now.</summary>
        public string DescribeGenerators(string action = "")
        {
            if (_worldState == null) return "no world";
            var text = new System.Text.StringBuilder();
            foreach (WorldObject obj in new List<WorldObject>(_worldState.Objects))
            {
                if (!IsGenerator(obj)) continue;
                if (action == "run") obj.NextGeneratorMs = 0;
                GeneratorInfo info = GeneratorInfo.Unpack(obj.GeneratorData);
                Vector2Int tile = LiveTileOf(obj);
                text.Append($"id={info.Id} name={obj.DisplayName?.Replace(' ', '_')} proto={obj.PrototypeNumber} tile={tile.x},{tile.y}")
                    .Append($" alive={_generators.Alive(info.Id)}/{info.MaxConcurrent} made={info.Made}/{info.MaxTotal} flags=0x{info.Flags:x}")
                    .Append($" every={MonsterGenerators.IntervalMs(obj.NpcFlags) / 1000}s off={_generators.IsDisabled(info.Id)}")
                    .Append($" distance={(_playerCtrl ? TileDistance(_playerCtrl.Tile, tile) : -1)} onscreen={IsTileOnScreen(tile)}\n");
            }

            return text.Length > 0 ? text.ToString().TrimEnd() : "none";
        }
    }
}
