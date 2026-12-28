using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Dev;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class PropertyGuardTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldObject _pc, _property;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Property guards");
            _root.SetActive(false);
            _world = _root.AddServed<ArcanumSectorDemo>();
            _world.Map = new LoadedMap(null, new WorldState());
            _pc = Place("player", ObjectType.Pc);
            typeof(ArcanumSectorDemo).GetField("_playerObject", Instance).SetValue(_world, _pc);
            _property = Place("door", ObjectType.Portal);
            _property.ArtId = 0x30000000; // a window: it is broken and stays
            _property.HpPoints = 10;
            _property.Material = 0;
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private WorldObject Place(string name, ObjectType type, int x = 0)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(_root.transform, false);
            var body = obj.AddComponent<WorldObject>();
            body.Type = type;
            body.Oid = body.DisplayName = name;
            body.Tile = new Vector2Int(x, 0);
            if (type != ObjectType.Pc) _world.World.Register(body);
            _world.World.RegisterByOid(body);
            return body;
        }

        private void Hit(WorldObject attacker, int amount)
            => typeof(ArcanumSectorDemo).GetMethod("DamageObstacle", Instance).Invoke(_world,
                new object[] { attacker, _property, new[] { amount, 0, 0, 0, 0 }, false, false, false });

        private int Reaction(WorldObject obj) => _world.GetReaction(obj, _pc);

        private static int Stored(WorldObject obj) => ((NpcCharacter)obj.EnsureCritter()).Reaction;

        [Test]
        public void GuardWarnsOnFailedPickAndAttacksOnSuccess()
        {
            var guard = Place("guard", ObjectType.Npc);
            guard.SocialClass = AiKos.SocialClassGuard;
            _property.NotifyNpc = -1;
            var attempt = typeof(ArcanumSectorDemo).GetMethod("LockPickAttempted", Instance);
            attempt.Invoke(_world, new object[] { _pc.EnsureCritter(), _property, true });
            Assert.AreEqual(30, Stored(guard));
            Assert.IsNull(guard.CombatMemory);
            attempt.Invoke(_world, new object[] { _pc.EnsureCritter(), _property, false });
            Assert.AreEqual(_pc.Oid, guard.CombatMemory.LastAttacker);
        }

        [TestCase(ObjectType.Portal)]
        [TestCase(ObjectType.Container)]
        public void NotifyFieldEnablesBothNamedOwnerAndGuardsEvenWhenMaterialAbsorbsTheHit(ObjectType propertyType)
        {
            _property.Type = propertyType;
            var owner = Place("owner", ObjectType.Npc);
            owner.NameIndex = 42;
            var guard = Place("guard", ObjectType.Npc);
            guard.SocialClass = AiKos.SocialClassGuard;
            var stranger = Place("stranger", ObjectType.Npc);
            var controlled = Place("controlled", ObjectType.Npc);
            controlled.NameIndex = 42;
            controlled.SpellFlags = FollowerRules.MindControlled;
            var deaf = Place("stunned", ObjectType.Npc);
            deaf.NameIndex = 42;
            deaf.CritterFlags |= 0x20;
            var far = Place("distant", ObjectType.Npc, 11);
            far.SocialClass = AiKos.SocialClassGuard;
            Hit(_pc, 1);
            Assert.AreEqual(50, Reaction(owner));
            Assert.AreEqual(50, Reaction(guard));

            _property.NotifyNpc = 42;
            Hit(_pc, 1);
            Assert.AreEqual(0, _property.HpDamage);
            Assert.AreEqual(30, Reaction(owner));
            Assert.AreEqual(30, Reaction(guard));
            foreach (var other in new[] { stranger, controlled, deaf, far }) Assert.AreEqual(50, Reaction(other));
        }

        [Test]
        public void AttributedPartyMemberTriggersTheThresholdAndBecomesTheTarget()
        {
            _property.NotifyNpc = -1;
            var guard = Place("guard", ObjectType.Npc);
            guard.SocialClass = AiKos.SocialClassGuard;
            var offender = Place("follower", ObjectType.Npc);
            Hit(offender, 1);
            Assert.AreEqual(50, Reaction(guard));
            Assert.IsNull(guard.CombatMemory);

            var row = AiParamsTable.Read(MesReader.Read("{0}{0 0 0 0 0 0 0 0 0 0 30 2001 0 0 0 0 0}"));
            TestServices.TablesOf(_world).AiPackets = row;
            offender.LeaderOid = _pc.Oid;
            var item = Place("projectile trap", ObjectType.Scenery);
            WorldObject source = null;
            CombatScriptCallbacks.World = new CombatWorldProbe
            {
                RunScript = (triggerer, target, sap, extra) =>
                {
                    if (sap == Sap.TakingDamage) source = triggerer;
                    return true;
                },
            };
            try
            {
                typeof(ArcanumSectorDemo).GetMethod("ApplyObstacleDamage", Instance).Invoke(_world,
                    new object[] { item, offender, _property, new[] { 1, 0, 0, 0, 0 }, true, false, false, null });
                Assert.AreSame(item, source);
                // Twenty points lost, which is the packet's figure for an attack; attacking, the guard takes
                // the offender's whole party for enemies, and what it thinks of the leader reads 0 from then on.
                Assert.AreEqual(30, Stored(guard));
                Assert.AreEqual(0, Reaction(guard));
                Assert.AreEqual(offender.Oid, guard.CombatMemory.LastAttacker);
            }
            finally { CombatScriptCallbacks.World = null; }
        }

        [Test]
        public void HookSeesThePropertyBeforeAndAfterBustAndCanVetoEachResponse()
        {
            _property.NotifyNpc = -1;
            var guard = Place("guard", ObjectType.Npc);
            guard.SocialClass = AiKos.SocialClassGuard;
            var file = new ScriptFile();
            var condition = new ScriptCondition
            {
                Type = (int)Sct.ObjIsBusted,
                Action = new ScriptAction { Type = (int)Sat.ReturnAndRunDefault },
                Els = new ScriptAction { Type = (int)Sat.ReturnAndSkipDefault }
            };
            condition.OpType[0] = (byte)Sfo.ExtraObject;
            file.Entries.Add(condition);
            var database = ScriptDatabase.Load(null);
            var scripts = (Dictionary<int, ScriptFile>)typeof(ScriptDatabase).GetField("_byNum", Instance).GetValue(database);
            scripts[1234] = file;
            typeof(ArcanumSectorDemo).GetField("_scriptDb", Instance).SetValue(_world, database);
            guard.SetScriptNumber(Sap.CatchingThiefPc, 1234);

            Hit(_pc, 11);
            Assert.AreEqual(50, Reaction(guard));
            Assert.IsNull(guard.CombatMemory);
            Hit(_pc, 20);
            Assert.IsTrue(ObjectBreakage.IsBusted(_property));
            // Attacked, the guard holds the offender on its enemy list: nothing is stored against it
            // (ai.c:1031 with the packet's figure of 0), and what it thinks reads as 0 for as long as
            // the list holds (reaction_get, retail 0x4C0D18).
            Assert.AreEqual(50, Stored(guard));
            Assert.AreEqual(0, Reaction(guard));
            Assert.AreEqual(_pc.Oid, guard.CombatMemory.LastAttacker);
        }

        [Test]
        public void SleepingGuardCanHearDamageToSceneryAndAttacksImmediately()
        {
            _property.Type = ObjectType.Scenery;
            var guard = Place("sleeping guard", ObjectType.Npc);
            guard.SocialClass = AiKos.SocialClassGuard;
            guard.CritterFlags |= 0x1000;
            Hit(_pc, 1);
            Assert.AreEqual(1, _property.HpDamage);
            Assert.AreEqual(50, Stored(guard));
            Assert.AreEqual(0, Reaction(guard));
            Assert.AreEqual(_pc.Oid, guard.CombatMemory.LastAttacker);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FitsAnonymousSpellAndThrownItemAttributionToTheNativeCombatContext(bool anonymous)
        {
            _property.NotifyNpc = -1;
            var guard = Place("guard", ObjectType.Npc);
            guard.SocialClass = AiKos.SocialClassGuard;
            var grenade = Place("grenade", ObjectType.Generic);
            var run = new MaintainedSpell
            {
                Caster = _pc.EnsureCritter(),
                SourceObject = anonymous ? null : grenade,
                AnonymousSource = anonymous,
                ItemTrigger = anonymous ? 0u : 0x00800000u,
                Spell = new Spell()
            };
            WorldObject source = _pc;
            CombatScriptCallbacks.World = new CombatWorldProbe
            {
                RunScript = (triggerer, target, sap, extra) =>
                {
                    if (sap == Sap.TakingDamage) source = triggerer;
                    return true;
                },
            };
            try
            {
                TestServices.PartOf<SpellEffects>(_world).DamageThing(run, new SpellComponent { Min = 11, Max = 11 }, _property);
                Assert.AreEqual(1, _property.HpDamage);
                Assert.AreSame(anonymous ? null : grenade, source);
                Assert.AreEqual(anonymous ? 50 : 30, Reaction(guard));
            }
            finally { CombatScriptCallbacks.World = null; }
        }

        [Test]
        public void WarningLooksUpTheActualListenerGenderAndNames()
        {
            var guard = Place("Guard", ObjectType.Npc);
            var follower = Place("Virgil", ObjectType.Npc);
            guard.StatBase = new int[27];
            follower.StatBase = new int[27];
            follower.StatBase[26] = 1;
            string table = null;
            var generated = new GeneratedDialog(name =>
            { table = name; return MesReader.Read("{4000}{@pcname@! This is @npcname@.}"); });
            ((GameTexts)typeof(ArcanumSectorDemo).GetField("_texts", Instance).GetValue(_world)).Generated = generated;
            var warning = (SpokenLine)typeof(ArcanumSectorDemo).GetMethod("PropertyWarning", Instance).Invoke(_world, new object[] { guard, follower });
            Assert.AreEqual("gd_npc_f2m", table);
            Assert.AreEqual("Virgil! This is Guard.", warning.Text);
            Assert.IsTrue(warning.Speech.IsNone, "a line of the common tables has no recording");
        }
    }
}
