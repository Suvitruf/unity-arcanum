using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    /// <summary>The order in which a thing is asked when the player uses it, what that costs, and from how far
    /// (anim.c:6504-6650, sub_428750, sub_42AE10).</summary>
    public sealed class PlayerUseTests
    {
        private const uint BedArt = ((uint)ArtId.TypeScenery << 28) | (22u << 6);
        private const uint MagicallyHeld = ObjectLocks.MagicallyHeld;

        private readonly List<GameObject> _made = new List<GameObject>();
        private World _world;
        private PlayerUse _use;

        // Answers as it is told, and writes down what it was asked.
        private sealed class World : IUseWorld
        {
            public readonly List<string> Log = new List<string>();
            public readonly Queue<bool> Lock = new Queue<bool>(); // the answers of a door, then yes for good
            public bool HasPoints = true, IsTaken, IsWalled, IsHidden, Talks = true, ScriptLeavesIt = true;

            public WorldObject Player { get; set; }
            public bool CombatEngaged { get; set; }
            public Vector2Int PlayerTile => Player.Tile;

            private bool Say(string what, bool answer = true)
            {
                Log.Add(what);
                return answer;
            }

            public bool TrySpend(WorldObject actor, int points) => Say("spend " + points, HasPoints);
            public bool IsWalledOff(Vector2Int from, WorldObject target) => IsWalled;
            public bool SightBlocked(Vector2Int from, Vector2Int to, WorldObject target) => IsHidden;
            public bool RunUseScript(WorldObject obj, WorldObject triggerer) => Say("script", ScriptLeavesIt);
            public bool TalkGoalAllows(WorldObject npc) => Talks;
            public void StartDialog(WorldObject npc) => Say("talk");
            public void UseBed(WorldObject bed) => Say("sleep");
            public void OpenContainerAsPlayer(WorldObject container) => Say("open");
            public void LootBodyAsPlayer(WorldObject body) => Say("loot");
            public void PickUpItem(WorldObject item) => Say("take");
            public bool MayUnlockPortal(WorldObject actor, WorldObject door, int direction) => Say("lock", Lock.Count == 0 || Lock.Dequeue());
            public void SwingDoor(WorldObject door, bool opens) => door.IsOpen |= Say(opens ? "swing open" : "swing shut", opens);
            public bool IsDoorwayClear(WorldObject door) => Say("look", !IsTaken);
            public void RattleLock(WorldObject door) => Say("rattle");
        }

        [SetUp]
        public void SetUp()
        {
            _world = new World();
            _world.Player = Thing(ObjectType.Pc, Vector2Int.zero);
            _use = new PlayerUse(_world);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject made in _made)
                if (made) Object.DestroyImmediate(made);
            _made.Clear();
        }

        private WorldObject Thing(ObjectType type, Vector2Int tile, int script = 0, uint art = 0)
        {
            var host = new GameObject(type.ToString());
            _made.Add(host);
            WorldObject thing = host.AddComponent<WorldObject>();
            thing.Type = type;
            thing.Tile = tile;
            thing.ArtId = art;
            if (script > 0) thing.SetScriptNumber(Sap.Use, script);
            return thing;
        }

        private WorldObject Body(bool isDead, int distance = 1, int script = 0)
        {
            WorldObject body = Thing(ObjectType.Npc, new Vector2Int(distance, 0), script);
            body.IsDead = isDead;
            return body;
        }

        private WorldObject Door(int script = 0)
        {
            WorldObject door = Thing(ObjectType.Portal, Vector2Int.right, script);
            door.PortalOpenable = true;
            return door;
        }

        private void Uses(WorldObject thing, params string[] expected)
        {
            _world.Log.Clear();
            _use.Use(thing);
            CollectionAssert.AreEqual(expected, _world.Log);
        }

        [Test]
        public void EachThingIsAskedInItsOwnOrder()
        {
            Uses(Thing(ObjectType.Scenery, Vector2Int.right, 7, BedArt), "spend 2", "sleep"); // the sleep interface runs the script
            Uses(Thing(ObjectType.Container, Vector2Int.right, 7), "spend 2", "open");        // the lock comes before the script
            Uses(Body(isDead: false, script: 7), "talk");
            Uses(Body(isDead: true, script: 7), "spend 2", "script", "loot");
            Uses(Thing(ObjectType.Written, Vector2Int.right, 7), "spend 1", "take");           // its script is for who reads it
            Uses(Thing(ObjectType.Scenery, Vector2Int.right, 7), "spend 2", "script");
            Uses(Thing(ObjectType.Scenery, Vector2Int.right), "spend 2");
        }

        [Test]
        public void AScriptThatDealtWithTheUseEndsIt()
        {
            _world.ScriptLeavesIt = false;
            Uses(Body(isDead: true, script: 7), "spend 2", "script");
            Uses(Thing(ObjectType.Scenery, Vector2Int.right, 7), "spend 2", "script");
        }

        [Test]
        public void WithoutThePointsNothingIsAsked()
        {
            _world.HasPoints = false;
            Uses(Thing(ObjectType.Scenery, Vector2Int.right, 7, BedArt), "spend 2");
            Uses(Thing(ObjectType.Container, Vector2Int.right, 7), "spend 2");
            Uses(Thing(ObjectType.Weapon, Vector2Int.right, 7), "spend 1");
            Uses(Door(7), "lock", "lock", "lock", "spend 2");
        }

        [Test]
        public void ADoorAsksItsLockThenThePointsThenTheScriptAndTheLockAgain()
            => Uses(Door(7), "lock", "lock", "lock", "spend 2", "script", "lock", "swing open");

        [Test]
        public void ARefusedDoorCostsNothingAndMakesNoSound()
        {
            _world.Lock.Enqueue(false);
            Uses(Door(7), "lock", "lock");
        }

        // Its script may lead somewhere, as that of the gate of the bridge at Shrouded Hills does, so the lock comes first.
        [Test]
        public void ADoorWithoutPicturesToOpenAsksItsLockAllTheSame()
        {
            WorldObject gate = Door(7);
            gate.PortalOpenable = false;
            Assert.IsTrue(PlayerUse.Answers(gate));
            Uses(gate, "lock", "lock", "lock", "spend 2", "script", "lock");
            _world.Lock.Enqueue(false);
            Uses(gate, "lock", "lock");
        }

        [Test]
        public void ADoorThatRefusesAtLastRattles()
        {
            foreach (bool answer in new[] { true, true, true, false }) _world.Lock.Enqueue(answer);
            Uses(Door(), "lock", "lock", "lock", "spend 2", "lock", "rattle");
        }

        [Test]
        public void ADoorWhoseScriptLeadsElsewhereStaysShut()
        {
            _world.ScriptLeavesIt = false;
            Uses(Door(7), "lock", "lock", "lock", "spend 2", "script");
        }

        [Test]
        public void WhoeverWalksThroughADoorOpensItInTheSameWay()
        {
            WorldObject walker = Body(isDead: false);
            bool Opens(WorldObject door)
            {
                _world.Log.Clear();
                return DoorGoal.Open(_world, walker, walker.Tile, door);
            }

            Assert.IsTrue(Opens(Door(7)));
            CollectionAssert.AreEqual(new[] { "lock", "lock", "lock", "spend 2", "script", "lock", "swing open" }, _world.Log);
            _world.ScriptLeavesIt = false; // it leads elsewhere, or somebody guards it
            Assert.IsFalse(Opens(Door(7)));
            Assert.IsTrue(Opens(Door()));
            _world.HasPoints = false;
            Assert.IsFalse(Opens(Door()));
        }

        [Test]
        public void ClosingADoorAsksNothingButASpellHoldsIt()
        {
            WorldObject door = Door(7);
            door.IsOpen = true;
            Uses(door, "swing shut");
            door.PortalFlags |= MagicallyHeld;
            Uses(door);
        }

        [TestCase(ObjectType.Container, 1, true)]
        [TestCase(ObjectType.Container, 2, false)]
        [TestCase(ObjectType.Scenery, 2, true)]
        [TestCase(ObjectType.Scenery, 3, false)]
        [TestCase(ObjectType.Weapon, 1, true)]
        [TestCase(ObjectType.Npc, 4, true)]
        [TestCase(ObjectType.Npc, 5, false)]
        public void EachThingHasItsReach(ObjectType type, int distance, bool isReached)
            => Assert.AreEqual(isReached, _use.Reaches(Thing(type, new Vector2Int(distance, distance)), Vector2Int.zero));

        [Test]
        public void AnOpenedDoorShutsItselfOnceNobodyStandsInIt()
        {
            WorldObject door = Door();
            door.View = door.gameObject.AddComponent<SpriteRenderer>();
            door.IsOpen = true;
            _world.IsTaken = true;
            DoorCloser.Await(door, _world);
            Assert.IsTrue(door.ClosesItself);
            var closer = door.GetComponent<DoorCloser>();
            void Pass(float seconds, params string[] expected)
            {
                _world.Log.Clear();
                closer.Advance(seconds);
                CollectionAssert.AreEqual(expected, _world.Log);
            }

            door.PortalAnimating = true;
            Pass(5f); // the leaf is still on its way
            door.PortalAnimating = false;
            Pass(1f);
            Pass(0.6f, "look");
            _world.IsTaken = false;
            Pass(1.6f, "look");
            _world.IsTaken = true; // too late: it has made up its mind
            Pass(1.6f, "swing shut");
            Assert.IsFalse(closer.enabled);

            door.PortalFlags = ObjectLocks.Sticky;
            DoorCloser.Await(door, _world);
            Assert.IsFalse(closer.enabled);
        }

        [Test]
        public void AWallCutsOffAllButItemsAndSpeech()
        {
            _world.IsWalled = _world.IsHidden = true;
            Assert.IsFalse(_use.Reaches(Thing(ObjectType.Container, Vector2Int.right), Vector2Int.zero));
            Assert.IsFalse(_use.Reaches(Thing(ObjectType.Scenery, Vector2Int.right), Vector2Int.zero));
            Assert.IsFalse(_use.Reaches(Thing(ObjectType.Scenery, Vector2Int.right * 2), Vector2Int.zero));
            Assert.IsTrue(_use.Reaches(Thing(ObjectType.Weapon, Vector2Int.right), Vector2Int.zero));
            Assert.IsTrue(_use.Reaches(Body(isDead: false, distance: 4), Vector2Int.zero));
        }

        [Test]
        public void APolymorphedPlayerOpensAndLootsNothing()
        {
            WorldObject chest = Thing(ObjectType.Container, Vector2Int.right), lever = Thing(ObjectType.Scenery, Vector2Int.right);
            WorldObject body = Body(isDead: true), door = Door(), note = Thing(ObjectType.Written, Vector2Int.right);
            foreach (WorldObject thing in new[] { chest, body, lever, door, note }) Assert.IsTrue(_use.Begins(thing), thing.name);
            _world.Player.SpellFlags |= PlayerUse.PolymorphedFlag;
            foreach (WorldObject thing in new[] { chest, body, door, note }) Assert.IsFalse(_use.Begins(thing), thing.name);
            Assert.IsTrue(_use.Begins(lever));
            _world.CombatEngaged = true;
            Assert.IsFalse(_use.Begins(lever));
        }

        [Test]
        public void NobodyIsWalkedToWhoCannotBeSpokenTo()
        {
            WorldObject npc = Body(isDead: false);
            Assert.IsTrue(_use.Begins(npc));
            _world.Talks = false;
            Assert.IsFalse(_use.Begins(npc));
            Uses(npc);
        }
    }
}
