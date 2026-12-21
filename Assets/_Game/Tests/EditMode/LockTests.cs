using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks (documentation_unity/locks.md): whether a lock holds (object_locked_get), what picking does to it
    /// (skill.c:1969), the hour after which it locks itself again and the day a jam lasts
    /// (object.c:4060-4117), and a container asked by the player (ai_attempt_open_container).</summary>
    public sealed class LockTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();

        private sealed class Rolls : System.Random
        {
            private readonly Queue<int> _values;
            public Rolls(params int[] values) { _values = new Queue<int>(values); }
            public override int Next(int minValue, int maxValue) => _values.Dequeue();
        }

        private WorldObject Body(ObjectType type)
        {
            var go = new GameObject(type.ToString());
            _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = type;
            body.Oid = Guid.NewGuid().ToString();
            if (type == ObjectType.Npc || type == ObjectType.Pc)
            {
                Critter actor = body.EnsureCritter();
                for (int i = 0; i < 8; i++) actor.Stats.SetBase((Stat)i, 18);
            }

            return body;
        }

        private ArcanumSectorDemo World()
        {
            var go = new GameObject("World");
            go.SetActive(false); // no Awake: only the rules are under test
            _objects.Add(go);
            return go.AddComponent<ArcanumSectorDemo>();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _objects)
                if (go) Object.DestroyImmediate(go);
            _objects.Clear();
        }

        [Test]
        public void ALockHoldsByItsFlagsAndTheHour()
        {
            WorldObject chest = Body(ObjectType.Container);
            Assert.IsFalse(ObjectLocks.IsLocked(chest, 12), "no LOCKED bit");
            chest.ContainerFlags = ObjectLocks.Locked;
            Assert.IsTrue(ObjectLocks.IsLocked(chest, 12));
            Assert.IsTrue(chest.Locked, "the raw flag is the LOCKED bit of the data");

            chest.ContainerFlags = ObjectLocks.Locked | ObjectLocks.NeverLocked;
            Assert.IsFalse(ObjectLocks.IsLocked(chest, 12));
            chest.ContainerFlags = ObjectLocks.Locked | ObjectLocks.Busted;
            Assert.IsFalse(ObjectLocks.IsLocked(chest, 12));

            // A day lock holds from 7 to 21 inclusive; a night lock the rest of the day.
            chest.ContainerFlags = ObjectLocks.Locked | ObjectLocks.LockedDay;
            Assert.IsTrue(ObjectLocks.IsLocked(chest, 7));
            Assert.IsTrue(ObjectLocks.IsLocked(chest, 21));
            Assert.IsFalse(ObjectLocks.IsLocked(chest, 6));
            Assert.IsFalse(ObjectLocks.IsLocked(chest, 22));
            chest.ContainerFlags = ObjectLocks.Locked | ObjectLocks.LockedNight;
            Assert.IsFalse(ObjectLocks.IsLocked(chest, 7));
            Assert.IsFalse(ObjectLocks.IsLocked(chest, 21));
            Assert.IsTrue(ObjectLocks.IsLocked(chest, 6));
            Assert.IsTrue(ObjectLocks.IsLocked(chest, 22));

            Assert.IsFalse(ObjectLocks.IsLocked(Body(ObjectType.Scenery), 12), "only doors and containers have locks");
        }

        [Test]
        public void PickingOpensALockThatHoldsAndTellsWhoeverWatches()
        {
            Critter thief = Body(ObjectType.Npc).Critter;
            WorldObject door = Body(ObjectType.Portal);
            door.PortalFlags = ObjectLocks.Locked;
            thief.Skills.SetTech(TechSkill.PickLocks, 3); // level 12, effectiveness 72
            bool? failed = null;
            int made = 0;
            var environment = new SkillActionEnvironment
            {
                Luminance = obj => null,
                IsLocked = obj => ObjectLocks.IsLocked(obj, 12),
                SetLocked = (obj, value) => obj.Locked = value,
                Jam = obj => ObjectLocks.SetFlag(obj, ObjectLocks.Jammed, true),
                LockAttempt = (who, what, didFail) => failed = didFail,
                LockMade = (who, what) => made++,
            };

            Assert.IsTrue(SkillActions.Invoke(thief, door, null, 14, 0, environment, new Rolls(72, 100)).Success);
            Assert.IsFalse(door.Locked);
            Assert.AreEqual(false, failed);

            // The lock is open now: a success locks it again, quietly; a failure does nothing at all.
            failed = null;
            Assert.IsFalse(SkillActions.Invoke(thief, door, null, 14, 0, environment, new Rolls(100, 1)).Success);
            Assert.IsFalse(door.Locked);
            Assert.AreEqual(0u, door.PortalFlags & ObjectLocks.Jammed, "an open lock is not jammed by a critical failure");
            Assert.IsNull(failed);
            Assert.IsTrue(SkillActions.Invoke(thief, door, null, 14, 0, environment, new Rolls(1, 100)).Success);
            Assert.IsTrue(door.Locked);
            Assert.AreEqual(1, made);
            Assert.IsNull(failed, "nobody is told of a lock being made");

            // A critical failure on a lock that holds jams it.
            Assert.IsFalse(SkillActions.Invoke(thief, door, null, 14, 0, environment, new Rolls(100, 1)).Success);
            Assert.AreNotEqual(0u, door.PortalFlags & ObjectLocks.Jammed);
            Assert.IsTrue(door.Locked);
            Assert.AreEqual(true, failed);
        }

        [Test]
        public void ANightLockIsNoLockToPickByDay()
        {
            // object_locked_get decides, not the raw bit: by day the pick of a night-locked door would LOCK it.
            Critter thief = Body(ObjectType.Npc).Critter;
            WorldObject door = Body(ObjectType.Portal);
            door.PortalFlags = ObjectLocks.Locked | ObjectLocks.LockedNight;
            thief.Skills.SetTech(TechSkill.PickLocks, 3);
            int attempts = 0, made = 0;
            var environment = new SkillActionEnvironment
            {
                Luminance = obj => null,
                IsLocked = obj => ObjectLocks.IsLocked(obj, 12),
                SetLocked = (obj, value) => obj.Locked = value,
                LockAttempt = (who, what, didFail) => attempts++,
                LockMade = (who, what) => made++,
            };
            SkillActions.Invoke(thief, door, null, 14, 0, environment, new Rolls(1, 100));
            Assert.AreEqual(0, attempts);
            Assert.AreEqual(1, made);
        }

        [Test]
        public void AnOpenedLockLocksItselfAgainAfterAnHour()
        {
            ArcanumSectorDemo world = World();
            WorldObject chest = Body(ObjectType.Container);
            chest.ContainerFlags = ObjectLocks.Locked;

            world.SetLocked(chest, false); // the clock is absent in the test: the event is counted from 0
            Assert.IsFalse(chest.Locked);
            Assert.AreEqual(ObjectLocks.RelockDelayMs, chest.RelockAtMs);

            world.ProcessLockTimers(ObjectLocks.RelockDelayMs - 1);
            Assert.IsFalse(chest.Locked);
            world.ProcessLockTimers(ObjectLocks.RelockDelayMs);
            Assert.IsTrue(chest.Locked);
            Assert.AreEqual(0, chest.RelockAtMs);

            // Locking what is locked, or unlocking what is open, starts nothing.
            world.SetLocked(chest, true);
            Assert.AreEqual(0, chest.RelockAtMs);
            chest.ContainerFlags = 0;
            world.SetLocked(chest, false);
            Assert.AreEqual(0, chest.RelockAtMs);
        }

        [TestCase(0, 3, true)]
        [TestCase(1, 2, false)]
        [TestCase(2, 2, false)]
        [TestCase(3, 4, false)]
        public void DoorUnlockChecksBeforeSpendingAp(int refuseAt, int calls, bool allowed)
        {
            int attempts = 0;
            Assert.AreEqual(allowed, PlayerController.DoorPreflight(() => ++attempts != refuseAt));
            Assert.AreEqual(calls, attempts);
        }

        [Test]
        public void JunkPilesCannotBeLockedOrJammed()
        {
            ArcanumSectorDemo world = World();
            WorldObject pile = Body(ObjectType.Container);
            pile.PrototypeNumber = ArcanumSectorDemo.JunkPilePrototype;
            world.SetLocked(pile, true);
            world.SetJammed(pile, true);
            Assert.IsFalse(ObjectLocks.IsLockable(pile));
            Assert.AreEqual(0u, pile.ContainerFlags);
            Assert.AreEqual(0L, pile.UnjamAtMs);
        }

        [Test]
        public void EveryJamTransitionSchedulesItsOwnRecovery()
        {
            ArcanumSectorDemo world = World();
            WorldObject door = Body(ObjectType.Portal);
            door.UnjamAtMs = 100;
            world.SetJammed(door, true);
            world.SetJammed(door, true);
            CollectionAssert.AreEqual(new[] { ObjectLocks.UnjamDelayMs }, door.AdditionalLockEvents);
            world.ProcessLockTimers(100);
            Assert.IsTrue(door.Locked);
            door.Locked = false;
            world.ProcessLockTimers(ObjectLocks.UnjamDelayMs - 1);
            Assert.IsFalse(door.Locked);
            world.ProcessLockTimers(ObjectLocks.UnjamDelayMs);
            Assert.IsTrue(door.Locked);
            Assert.IsNull(door.AdditionalLockEvents);
        }

        [Test]
        public void EitherLockEventLocksAndUnjams()
        {
            // object_lock_timeevent_process: one event type for both delays, and each does everything.
            ArcanumSectorDemo world = World();
            WorldObject chest = Body(ObjectType.Container);
            chest.ContainerFlags = ObjectLocks.Locked;
            world.SetJammed(chest, true);
            Assert.AreEqual(ObjectLocks.UnjamDelayMs, chest.UnjamAtMs);
            world.SetJammed(chest, true);
            Assert.AreEqual(ObjectLocks.UnjamDelayMs, chest.UnjamAtMs, "jamming what is jammed starts nothing new");

            world.SetLocked(chest, false);
            world.ProcessLockTimers(ObjectLocks.RelockDelayMs);
            Assert.IsTrue(chest.Locked);
            Assert.AreEqual(0u, chest.ContainerFlags & ObjectLocks.Jammed, "the re-lock after an hour also un-jams");

            // The day's event is still to come, and locks again whatever was opened for good meanwhile.
            chest.ContainerFlags &= ~ObjectLocks.Locked;
            world.ProcessLockTimers(ObjectLocks.UnjamDelayMs);
            Assert.IsTrue(chest.Locked);
            Assert.AreEqual(0, chest.UnjamAtMs);
        }

        [Test]
        public void AContainerAnswersTheOneWhoOpensIt()
        {
            ArcanumSectorDemo world = World();
            WorldObject thief = Body(ObjectType.Npc);
            WorldObject chest = Body(ObjectType.Container);
            Assert.AreEqual(ArcanumSectorDemo.OpenOk, world.AttemptOpenContainer(thief, chest));

            chest.ContainerFlags = ObjectLocks.Locked;
            chest.KeyId = 77;
            Assert.AreEqual(ArcanumSectorDemo.OpenLocked, world.AttemptOpenContainer(thief, chest));

            // A key lets its holder through and leaves the lock locked.
            WorldObject key = Body(ObjectType.Key);
            key.KeyId = 77;
            key.ParentOid = thief.Oid;
            thief.EnsureInventory().Add(key);
            Assert.AreEqual(ArcanumSectorDemo.OpenOk, world.AttemptOpenContainer(thief, chest));
            Assert.IsTrue(chest.Locked);
            Assert.AreEqual(0, chest.RelockAtMs);

            // Jammed and magically held come before the lock, and no key helps.
            chest.ContainerFlags = ObjectLocks.Locked | ObjectLocks.MagicallyHeld;
            Assert.AreEqual(ArcanumSectorDemo.OpenMagicallyHeld, world.AttemptOpenContainer(thief, chest));
            chest.ContainerFlags |= ObjectLocks.Jammed;
            Assert.AreEqual(ArcanumSectorDemo.OpenJammed, world.AttemptOpenContainer(thief, chest));
            chest.ContainerFlags |= ObjectLocks.Busted;
            Assert.AreEqual(ArcanumSectorDemo.OpenOk, world.AttemptOpenContainer(thief, chest), "a busted lock stops nobody");
        }
    }
}
