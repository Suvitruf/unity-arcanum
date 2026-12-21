using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class TrapInvocationTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private Dictionary<int, ScriptFile> _scripts;
        private WorldObject _trap, _actor;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Trap invocation fixture");
            _root.SetActive(false);
            _world = _root.AddComponent<ArcanumSectorDemo>();
            var database = ScriptDatabase.Load(null);
            _scripts = (Dictionary<int, ScriptFile>)typeof(ScriptDatabase).GetField("_byNum", Instance).GetValue(database);
            typeof(ArcanumSectorDemo).GetField("_scriptDb", Instance).SetValue(_world, database);
            typeof(ArcanumSectorDemo).GetField("_worldState", Instance).SetValue(_world, new WorldState());
            _trap = Place("locked chest", ObjectType.Container, 5, 5);
            _actor = Place("actor", ObjectType.Npc, 5, 5);
            _actor.EnsureCritter();
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private WorldObject Place(string name, ObjectType type, int x, int y)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(_root.transform, false);
            obj.transform.position = IsoProjection.TileToWorld(x, y, _world.RenderPixelsPerUnit);
            var body = obj.AddComponent<WorldObject>();
            body.Type = type;
            body.Tile = new Vector2Int(x, y);
            body.Oid = name;
            if (type != ObjectType.Pc) _world.World.Register(body);
            _world.World.RegisterByOid(body);
            return body;
        }

        private void Attach(int number, uint fileFlags, uint counters)
        {
            _scripts[number] = new ScriptFile { Flags = fileFlags };
            _trap.SetScriptNumber(Sap.Use, number);
            _trap.ScriptSlot((int)Sap.Use).Counters = counters;
        }

        private void Break(WorldObject triggerer)
            => typeof(ArcanumSectorDemo).GetMethod("InvokeAttachedTrap", Instance).Invoke(_world, new object[] { triggerer, _trap });

        [TestCase(30001, 0)]
        [TestCase(30003, 0)]
        [TestCase(30004, 1)]
        [TestCase(30005, 2)]
        public void OrdinaryUseResistsTypedDamageAndClearsOneShotScript(int number, int resistance)
        {
            Attach(number, 5, 0x0808);
            _actor.Resistances = new int[5];
            _actor.Resistances[resistance] = 50;
            var old = CombatScriptCallbacks.Execute;
            WorldObject source = null;
            CombatScriptCallbacks.Execute = (triggerer, target, sap, extra) =>
            { if (sap == Sap.TakingDamage) source = triggerer; return true; };
            try
            {
                Assert.IsFalse(_world.RunUseScript(_trap, _actor));
                Assert.AreEqual(4, _actor.Critter.Stats.HpDamage);
                Assert.AreSame(_trap, source);
                Assert.AreEqual(0, _trap.UseScriptNum);
                Assert.IsTrue(_world.RunUseScript(_trap, _actor));
                Assert.AreEqual(4, _actor.Critter.Stats.HpDamage);
            }
            finally { CombatScriptCallbacks.Execute = old; }
        }

        [Test]
        public void RangedBreakHasNoTriggererAndAreaIncludesOnlyNearbyCritters()
        {
            WorldObject far = Place("far", ObjectType.Npc, 7, 7);
            WorldObject near = Place("near", ObjectType.Npc, 6, 6);
            WorldObject pc = Place("player", ObjectType.Pc, 0, 0);
            typeof(ArcanumSectorDemo).GetField("_playerObject", Instance).SetValue(_world, pc);
            Attach(30001, 5, 0x0303);
            Break(null);
            Assert.AreEqual(0, _actor.Critter.Stats.HpDamage);
            Assert.AreEqual(30001, _trap.UseScriptNum);
            Attach(30001, 0x25, 0x0303);
            Break(null);
            Assert.AreEqual(3, _actor.Critter.Stats.HpDamage);
            Assert.AreEqual(3, near.EnsureCritter().Stats.HpDamage);
            Assert.AreEqual(0, far.EnsureCritter().Stats.HpDamage);
            Assert.AreEqual(0, pc.EnsureCritter().Stats.HpDamage);
            Assert.AreEqual(30001, _trap.UseScriptNum, "trap_invoke writes the local copy only");
        }

        [Test]
        public void FirstSuccessfulDetectionInterruptsUseAndMakesRouteTrapKnown()
        {
            WorldObject pc = Place("player", ObjectType.Pc, 0, 0);
            pc.SpellFlags = 0x100;
            typeof(ArcanumSectorDemo).GetField("_playerObject", Instance).SetValue(_world, pc);
            Attach(30004, 5, 0x0404);
            Assert.IsFalse(_world.RunUseScript(_trap, pc));
            Assert.AreNotEqual(0, _trap.ObjectFlags & 0x02000000);
            Assert.AreEqual(30004, _trap.UseScriptNum);
            Assert.AreEqual(0, pc.Critter.Stats.HpDamage);
            Assert.IsFalse(_world.RunUseScript(_trap, pc));
            Assert.AreEqual(4, pc.Critter.Stats.HpDamage);
            Assert.AreEqual(0, _trap.UseScriptNum);
        }

        [Test]
        public void ArrowUsesTheMatchingSourceInVicinity()
        {
            var cameraObject = new GameObject("viewport");
            cameraObject.transform.SetParent(_root.transform, false);
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 10;
            typeof(ArcanumSectorDemo).GetField("_scriptTargetCamera", Instance).SetValue(_world, camera);
            WorldObject muzzle = Place("source", ObjectType.Wall, 4, 5);
            muzzle.UseScriptNum = 30007;
            muzzle.ScriptSlot((int)Sap.Use).Counters = 3u << 16;
            Attach(30002, 5, 0x00020707);
            Break(_actor);
            Assert.AreEqual(0, _actor.Critter.Stats.HpDamage);
            Attach(30002, 5, 0x00030707);
            Break(_actor);
            Assert.AreEqual(7, _actor.Critter.Stats.HpDamage);
        }

        [TestCase(30000, 0)]
        [TestCase(30006, 42)]
        public void CastsTheAuthoredSpellFromTheHighByteEvenWhenMagicSpellIsZero(int trap, int spellId)
        {
            var spell = new Spell { Id = spellId, Target = SpellTarget.Other, NoResist = true };
            typeof(ArcanumSectorDemo).GetField("_spellCatalog", Instance).SetValue(_world, new List<Spell> { spell });
            Attach(trap, trap == 30000 ? 6u : 5u, (uint)spellId << 24 | 0x0606u);
            var oldRuns = Casting.Maintenance;
            var oldPresentation = Casting.BeginPresentation;
            var oldCanCast = Casting.CanCastWorld;
            try
            {
                Casting.Maintenance = new SpellMaintenance();
                Casting.CanCastWorld = null;
                MaintainedSpell observed = null;
                Casting.BeginPresentation = run => { observed = run; return true; };
                Assert.IsFalse(_world.RunUseScript(_trap, _actor));
                Assert.IsNotNull(observed);
                Assert.AreSame(spell, observed.Spell);
                Assert.AreSame(_actor, observed.TargetObject);
                Assert.IsNull(observed.Caster);
                Assert.AreEqual(0, _actor.Critter.Stats.HpDamage);
                Assert.AreEqual(trap == 30006, _actor.Critter.Stats.PoisonLevel > 0);
            }
            finally
            {
                Casting.CanCastWorld = oldCanCast;
                Casting.BeginPresentation = oldPresentation;
                Casting.Maintenance = oldRuns;
            }
        }

        [Test]
        public void CustomTrapUsesItsScriptAndDirectBreakDoesNotOverwriteTheSlot()
        {
            Attach(1234, 5, 0);
            var yes = new ScriptAction { Type = (int)Sat.ReturnAndRunDefault };
            _scripts[1234].Entries.Add(new ScriptCondition { Type = (int)Sct.True, Action = yes, Els = yes });
            Break(_actor);
            Assert.AreEqual(1234, _trap.UseScriptNum);
            Assert.IsTrue(_world.RunUseScript(_trap, _actor));
            Assert.AreEqual(0, _trap.UseScriptNum);
        }
    }
}
