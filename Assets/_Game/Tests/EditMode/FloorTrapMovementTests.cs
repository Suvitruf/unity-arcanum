using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class FloorTrapMovementTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const uint NoBlock = 0x400, Hidden = 0x100, Spotted = 0x02000000;
        private static readonly Vector2Int Start = new Vector2Int(5, 5), Next = new Vector2Int(6, 5);
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private Dictionary<int, ScriptFile> _scripts;
        private WorldObject _player;

        private sealed class MovementGoal : IMovementGoal
        {
            public int Stops { get; private set; }
            public void InterruptMovement() => Stops++;
        }

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Floor trap movement fixture");
            _root.SetActive(false);
            _world = _root.AddServed<ArcanumSectorDemo>();
            _world.Map = new LoadedMap(null, new WorldState());
            _world.World.MarkSectorLoaded(Vector2Int.zero);
            var database = ScriptDatabase.Load(null);
            _scripts = (Dictionary<int, ScriptFile>)typeof(ScriptDatabase).GetField("_byNum", Instance).GetValue(database);
            Set(_world, "_scriptDb", database);
            _player = Place("player", ObjectType.Pc, Start);
            Set(_world, "_playerObject", _player);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private static void Set(object target, string field, object value)
            => target.GetType().GetField(field, Instance).SetValue(target, value);

        private WorldObject Place(string name, ObjectType type, Vector2Int tile)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(_root.transform, false);
            obj.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, _world.RenderPixelsPerUnit);
            var body = obj.AddComponent<WorldObject>();
            body.Type = type;
            body.Tile = tile;
            body.Oid = name;
            if (type != ObjectType.Pc) _world.World.Register(body);
            _world.World.RegisterByOid(body);
            return body;
        }

        private WorldObject Trap(string name, Vector2Int tile, int script, uint fileFlags, uint flags = NoBlock)
        {
            var trap = Place(name, ObjectType.Trap, tile);
            trap.ObjectFlags = flags;
            trap.SetScriptNumber(Sap.Use, script);
            _scripts[script] = new ScriptFile { Flags = fileFlags };
            return trap;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DiscoveryStopsBeforeEntryAndOnlyChargesNonLocalWalker(bool follower)
        {
            var actor = follower ? Place("follower", ObjectType.Npc, Start) : _player;
            actor.IsFollower = follower;
            _player.SpellFlags = 0x100;
            var movement = _world.MovementFor(actor);
            var goal = new MovementGoal();
            var ordinary = Trap("ordinary script", Next, 1000, 0, NoBlock | Hidden);
            var off = Trap("off trap", Next, 1001, 1, NoBlock | Hidden);
            off.Off = true;
            var trap = Trap("fire trap", Next, 30004, 1, NoBlock | Hidden);
            var manager = _world.Combat;
            Set(manager, "_modeLoaded", true);
            Set(manager, "_mode", CombatMode.TurnBased);
            manager.RestorePlayerMode(_player.EnsureCritter(), actor.EnsureCritter(), 5, 1);

            Assert.IsTrue(movement.TryStep(Start, Next, out _));
            Assert.AreEqual(0u, trap.ObjectFlags & Spotted);
            Assert.AreEqual(MovementStep.Interrupted, movement.PrepareStep(Start, Next, goal));
            Assert.AreEqual(follower ? 3 : 5, manager.ActionPoints);
            Assert.AreEqual(1, goal.Stops);
            Assert.AreEqual(Start, actor.Tile);
            Assert.AreEqual(0, actor.Critter.Stats.HpDamage);
            Assert.AreEqual(30004, trap.UseScriptNum);
            Assert.AreEqual(Spotted, trap.ObjectFlags & (Spotted | Hidden));
            Assert.AreEqual(Hidden, ordinary.ObjectFlags & (Spotted | Hidden));
            Assert.AreEqual(Hidden, off.ObjectFlags & (Spotted | Hidden));
            Assert.AreEqual(MovementStep.Ready, movement.PrepareStep(Start, Next, goal));
            Assert.AreEqual(1, goal.Stops);
        }

        [Test]
        public void ClosedSectorAndNonAdjacentStepCannotDiscoverTrap()
        {
            _player.SpellFlags = 0x100;
            var movement = _world.MovementFor(_player);
            var goal = new MovementGoal();
            var trap = Trap("outside loaded sector", new Vector2Int(64, 5), 30004, 1, NoBlock | Hidden);
            Assert.AreEqual(MovementStep.Blocked, movement.PrepareStep(new Vector2Int(63, 5), trap.Tile, goal));
            Assert.IsFalse(movement.FinishStep(trap.Tile, goal));
            var far = Trap("skipped tile", Next + Vector2Int.right, 30004, 1, NoBlock | Hidden);
            Assert.AreEqual(MovementStep.Blocked, movement.PrepareStep(Start, far.Tile, goal));
            Assert.AreEqual(0u, (trap.ObjectFlags | far.ObjectFlags) & Spotted);
            Assert.AreEqual(0, goal.Stops);
        }

        [TestCase(2u)]
        [TestCase(4u)]
        public void AirborneActorsCanSpotButDoNotTriggerFloorTraps(uint airborne)
        {
            _player.SpellFlags = 0x100u | airborne;
            Trap("trap", Next, 30004, 1, NoBlock | Hidden);
            var movement = _world.MovementFor(_player);
            var goal = new MovementGoal();
            Assert.AreEqual(MovementStep.Interrupted, movement.PrepareStep(Start, Next, goal));
            Assert.AreEqual(MovementStep.Ready, movement.PrepareStep(Start, Next, goal));
            Assert.IsFalse(movement.FinishStep(Next, goal));
            Assert.AreEqual(1, goal.Stops);
            Assert.AreEqual(0, _player.Critter.Stats.HpDamage);
        }

        // d20 against Dexterity + 6 on every tile of ice (anim.c:11528).
        [TestCase(8, 14, false)]
        [TestCase(8, 15, true)]
        [TestCase(13, 20, true)]
        [TestCase(14, 20, false)]
        public void IceIsARollAgainstDexterity(int dexterity, int roll, bool falls)
            => Assert.AreEqual(falls, ActorTraversal.LosesFooting(dexterity, roll));

        [TestCase(0u, 0u, true)]
        [TestCase(2u, 0u, false)]
        [TestCase(4u, 0u, false)]
        [TestCase(0u, 0x1000u, false)]
        public void WhoSlipsOnIceStops(uint airborne, uint flags2, bool stops)
        {
            var tiles = new uint[WorldState.SectorSize * WorldState.SectorSize];
            tiles[Next.y * WorldState.SectorSize + Next.x] = 1u << 8; // {100}: outdoors, not flippable
            _world.Map.Ground[Vector2Int.zero] = tiles;
            var names = Tiles.TileNameTable.FromMes(Text.MesReader.Read("{100}{ICE/i/n 3}{200}{flr5}"));
            var tables = new GameTables(null, new GameTexts(null));
            Set(tables, "_tileNames", new System.Lazy<Tiles.TileNameTable>(() => names));
            Set(_world, "_tables", tables);
            _world.FixSkillRolls(20);
            _player.EnsureCritter().Stats.SetBase(Runtime.Character.Stat.Dexterity, 8);
            _player.SpellFlags = airborne;
            _player.CritterFlags2 = flags2;
            var goal = new MovementGoal();
            ActorTraversal movement = _world.MovementFor(_player);

            Assert.IsFalse(movement.FinishStep(Start, goal), "the ground beside it");
            Assert.AreEqual(stops, movement.FinishStep(Next, goal));
            Assert.AreEqual(stops ? 1 : 0, goal.Stops);
            _world.FixSkillRolls(14);
            Assert.IsFalse(movement.FinishStep(Next, goal));
        }

        private static ScriptCondition ChangeAttachment(Sfo objectType, int newScript)
        {
            var action = new ScriptAction { Type = (int)Sat.ChangeScript };
            action.OpType[0] = (byte)objectType;
            action.OpType[1] = (byte)Svt.Number;
            action.OpType[2] = (byte)Svt.Number;
            action.OpValue[1] = (int)Sap.Dialog;
            action.OpValue[2] = newScript;
            return new ScriptCondition { Type = (int)Sct.True, Action = action };
        }

        [Test]
        public void ContactExecutesFirstPresentTrapWithWalkerAndExtraEvenWhenScriptVetoes()
        {
            Trap("destroyed", Next, 30004, 1, NoBlock | 1);
            var first = Trap("scripted trap", Next, 1001, 0, NoBlock | Hidden);
            var later = Trap("second trap", Next, 30004, 1);
            later.ScriptSlot((int)Sap.Use).Counters = 0x0303;
            var script = _scripts[1001];
            script.Entries.Add(ChangeAttachment(Sfo.Triggerer, 101));
            script.Entries.Add(ChangeAttachment(Sfo.ExtraObject, 102));
            var veto = new ScriptAction { Type = (int)Sat.ReturnAndSkipDefault };
            script.Entries.Add(new ScriptCondition { Type = (int)Sct.True, Action = veto });
            var goal = new MovementGoal();

            Assert.IsTrue(_world.MovementFor(_player).FinishStep(Next, goal));
            Assert.AreEqual(1, goal.Stops);
            Assert.AreEqual(101, _player.ScriptNumber(Sap.Dialog));
            Assert.AreEqual(102, first.ScriptNumber(Sap.Dialog));
            Assert.AreEqual(0, later.ScriptNumber(Sap.Dialog));
            Assert.AreEqual(0, _player.EnsureCritter().Stats.HpDamage);
        }

        [TestCase(typeof(PlayerController), false)]
        [TestCase(typeof(FollowerController), false)]
        [TestCase(typeof(NpcCombatant), false)]
        [TestCase(typeof(NpcCombatant), true)]
        public void EnteredTrapEndsRouteAndDamagesWalkingPursuingOrFleeingActor(System.Type controllerType, bool flee)
        {
            var trap = Trap("known fire trap", Next, 30004, 1, NoBlock | Spotted);
            trap.ScriptSlot((int)Sap.Use).Counters = 0x0303;
            var actor = controllerType == typeof(PlayerController) ? _player : Place("walker", ObjectType.Npc, Start);
            var controller = controllerType == typeof(PlayerController)
                ? actor.gameObject.AddServed<PlayerController>() : actor.gameObject.AddComponent(controllerType);
            if (controller is PlayerController player)
            {
                Set(_world, "_playerCtrl", player);
                player.Init(_world, _world.RenderPixelsPerUnit, 0, Start);
            }
            else if (controller is FollowerController follower)
            {
                actor.IsFollower = true;
                follower.Init(_world, actor, _world.RenderPixelsPerUnit, _player);
            }
            else ((NpcCombatant)controller).Init(_world, _world.RenderPixelsPerUnit, _player, flee, false);
            var path = (List<Vector2Int>)controllerType.GetField("_path", Instance).GetValue(controller);
            path.Add(Next);
            path.Add(Next + Vector2Int.right);
            Set(controller, "_stepStarted", true);
            Set(controller, "_pos", (Vector2)Next);
            if (controller is PlayerController)
                controllerType.GetMethod("CompleteStep", Instance).Invoke(controller, new object[] { Next });
            else
                controllerType.GetMethod("MoveStep", Instance).Invoke(controller, null);

            Assert.AreEqual(3, actor.EnsureCritter().Stats.HpDamage);
            Assert.AreEqual(0, path.Count);
            Assert.AreEqual(Next, controller is PlayerController avatar ? avatar.Tile : actor.Tile);
            if (controller is NpcCombatant brain) Assert.AreEqual(flee, brain.Panicked);
        }
    }
}
