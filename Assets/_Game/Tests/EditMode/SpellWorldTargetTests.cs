using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SpellWorldTargetTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldState _state;
        private WorldObject _pc, _caster;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("spell selectors");
            _root.SetActive(false);
            _world = _root.AddComponent<ArcanumSectorDemo>();
            _state = new WorldState();
            _state.MarkSectorLoaded(Vector2Int.zero);
            SetField("_worldState", _state);
            _pc = Body(ObjectType.Pc, 1, false); // The player's view is intentionally outside WorldState.Objects.
            _caster = Body(ObjectType.Npc, 0);
            SetField("_playerObject", _pc);
        }

        [TearDown]
        public void TearDown() { if (_root) Object.DestroyImmediate(_root); }

        private void SetField(string name, object value) => typeof(ArcanumSectorDemo).GetField(name, PrivateInstance).SetValue(_world, value);

        private WorldObject Body(ObjectType type, int x, bool registered = true)
        {
            var go = new GameObject(type.ToString());
            go.transform.SetParent(_root.transform, false);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = type;
            body.Tile = new Vector2Int(x, 0);
            go.transform.position = IsoProjection.TileToWorld(x, 0, 100f);
            body.EnsureCritter();
            if (registered) _state.Register(body);
            return body;
        }

        [TestCase(39, 40)]
        [TestCase(40, 40)]
        [TestCase(44, 44)]
        [TestCase(-1, 0)]
        public void RechargeOnlyIncrementsItemsBelowTheAuthoredCap(int initial, int expected)
        {
            var recharge = new SpellComponent { Type = SpellComponentType.Recharge, Value = 1, Max = 40 };
            MethodInfo execute = typeof(ArcanumSectorDemo).GetMethod("ExecuteSpellWorldComponent", PrivateInstance);
            WorldObject item = Body(ObjectType.Weapon, 2);
            item.SpellMana = initial;
            execute.Invoke(_world, new object[] { Run(0), recharge, item });
            Assert.AreEqual(expected, item.SpellMana);
            _caster.SpellMana = initial;
            execute.Invoke(_world, new object[] { Run(0), recharge, _caster });
            Assert.AreEqual(initial, _caster.SpellMana);
        }

        private MaintainedSpell Run(ulong flags, int radius = 0)
        {
            var spell = new Spell { Id = 20, Range = 20 };
            spell.StageTargets[0] = new SpellTargetParameters { Flags = flags, Radius = radius };
            return new MaintainedSpell { Caster = _caster.Critter, SourceObject = _caster, TargetObject = _caster, Spell = spell };
        }

        private List<SpellTargetRow> Rows(MaintainedSpell run) => new List<SpellTargetRow>((IEnumerable<SpellTargetRow>)
            typeof(ArcanumSectorDemo).GetMethod("ResolveSpellStageTargets", PrivateInstance).Invoke(_world, new object[] { run, SpellStage.Begin }));

        private List<WorldObject> Stage(MaintainedSpell run) => Rows(run).ConvertAll(row => row.Object);

        private List<WorldObject> Component(MaintainedSpell run, SpellComponent component) => new List<WorldObject>((IEnumerable<WorldObject>)
            typeof(ArcanumSectorDemo).GetMethod("ResolveSpellComponentTargets", PrivateInstance).Invoke(_world, new object[] { run, component }));

        [TestCase("Stack | Random_Start | Ice_Dmg", true)]
        [TestCase("Fire_Dmg", true)]
        [TestCase("Reverse | Fire_Dmg", false)]
        [TestCase("Ice_Dmg | Callback", false)]
        public void HazardGoal_UsesSharedBitAndExcludesReverseAndCallbacks(string play, bool expected)
            => Assert.AreEqual(expected, ArcanumSectorDemo.IsHazardGoal(play));

        [Test]
        public void SceneryFire_UsesNullParentAndIncludesPlayerOutsideTheIndex()
        {
            WorldObject fire = Body(ObjectType.Scenery, 1);
            typeof(ArcanumSectorDemo).GetMethod("ApplyHazardDamage", PrivateInstance)
                .Invoke(_world, new object[] { fire, null, false, -1L });
            Assert.AreEqual(3, _pc.Critter.Stats.HpDamage);
            Assert.Zero(_caster.Critter.Stats.HpDamage);
        }

        [TestCase(19, -10, true)]
        [TestCase(20, 19, false)]
        [TestCase(20, 20, true)]
        public void Unlock_UsesRetailThresholdAndParentSnapshot(int difficulty, int aptitude, bool expected)
        {
            WorldObject door = Body(ObjectType.Portal, 3);
            door.LockDifficulty = difficulty;
            MaintainedSpell run = Run(0);
            run.ParentAptitude = aptitude;
            Assert.AreEqual(expected, typeof(ArcanumSectorDemo).GetMethod("TrySpellUnlock", PrivateInstance)
                .Invoke(_world, new object[] { run, door }));
        }

        [Test]
        public void InvisibleNpc_ReactsToViewerDetectionAndEnd()
        {
            _caster.View = _caster.gameObject.AddComponent<SpriteRenderer>();
            var change = typeof(ArcanumSectorDemo).GetMethod("OnSpellFlagChanged", PrivateInstance);
            var run = Run(0);
            _caster.SpellFlags = 1;
            change.Invoke(_world, new object[] { run, _caster, "obj_f_spell_flags", 1u, true });
            Assert.IsFalse(_caster.View.enabled);
            Assert.AreEqual(0x240, _caster.ObjectFlags & 0x240);
            _pc.SpellFlags = 0x200;
            change.Invoke(_world, new object[] { run, _pc, "obj_f_spell_flags", 0x200u, true });
            Assert.IsTrue(_caster.View.enabled);
            Assert.AreEqual(0.5f, _caster.View.color.a);
            _caster.SpellFlags = 0;
            change.Invoke(_world, new object[] { run, _caster, "obj_f_spell_flags", 1u, false });
            Assert.Zero(_caster.ObjectFlags & 0x240);
            Assert.AreEqual(1, _caster.View.color.a);
        }

        [Test]
        public void Acid_DamagesOnlyWornItemsAndReducesLooseObjectDamage()
        {
            WorldObject ring = Body(ObjectType.Armor, 3), coat = Body(ObjectType.Armor, 4), loose = Body(ObjectType.Armor, 5);
            ring.InvLocation = 1001;
            coat.InvLocation = 1006;
            ring.HpPoints = coat.HpPoints = loose.HpPoints = 100;
            _pc.Inventory = new List<WorldObject> { ring, loose, coat };
            var run = Run(0);
            typeof(ArcanumSectorDemo).GetMethod("CorrodeSpellEquipment", PrivateInstance)
                .Invoke(_world, new object[] { run, _pc, 31 });
            Assert.AreEqual(31, ring.HpDamage);
            Assert.AreEqual(31, coat.HpDamage);
            Assert.Zero(loose.HpDamage);
            var acid = new SpellComponent { DamageType = 5, Min = 31, Max = 31 };
            typeof(ArcanumSectorDemo).GetMethod("DamageSpellObject", PrivateInstance)
                .Invoke(_world, new object[] { run, acid, loose });
            Assert.AreEqual(10, loose.HpDamage);
        }

        [Test]
        public void MagneticInversion_AffectsFirearmsOnly()
        {
            Weapon gun = new Weapon { Skill = WeaponSkill.Firearms };
            Weapon fists = Weapon.Unarmed();
            int Before(Weapon weapon) => CombatMath.ToHitEffectiveness(_caster.Critter, weapon, _pc.Critter);
            int firearm = Before(gun), melee = Before(fists);
            _pc.SpellFlags |= 0x400000;
            Assert.AreEqual(firearm - 20, Before(gun));
            Assert.AreEqual(melee, Before(fists));
        }

        [Test]
        public void HitEvents_UseBothParticipantsAndOnlyTheActualWeapon()
        {
            WorldObject gloves = Body(ObjectType.Armor, 3), weapon = Body(ObjectType.Weapon, 4), ring = Body(ObjectType.Armor, 5);
            gloves.InvLocation = 1007;
            weapon.InvLocation = 1004;
            ring.InvLocation = 1001;
            _pc.Inventory = new List<WorldObject> { ring, weapon };
            _caster.Inventory = new List<WorldObject> { gloves };
            gloves.ItemSpell = 82;
            ring.ItemSpell = weapon.ItemSpell = 83;
            var reactive = new Spell { Id = 82, ItemTriggers = 0x02002100, DurationPeriod = 2 };
            var strike = new Spell { Id = 83, ItemTriggers = 0x22000, DurationPeriod = 2 };
            SetField("_spellCatalog", new List<Spell> { reactive, strike });
            SpellMaintenance previous = Casting.Maintenance;
            try
            {
                Casting.Maintenance = new SpellMaintenance();
                typeof(ArcanumSectorDemo).GetMethod("NotifySpellHit", PrivateInstance)
                    .Invoke(_world, new object[] { _pc, _caster, new Weapon { SourceItem = weapon } });
                var active = Casting.Maintenance.Active;
                Assert.AreEqual(2, active.Count);
                Assert.AreSame(gloves, active[0].SourceObject);
                Assert.AreSame(_pc, active[0].TargetObject);
                Assert.AreEqual(0x02000100, active[0].ItemTrigger);
                Assert.AreSame(weapon, active[1].SourceObject);
                Assert.AreSame(_caster, active[1].TargetObject);
            }
            finally { Casting.Maintenance = previous; }
        }

        [Test]
        public void Dispel_RepairsPermanentStatesWithoutAnOwner()
        {
            void Dispel(WorldObject body) => typeof(ArcanumSectorDemo).GetMethod("DispelSpellState", PrivateInstance)
                .Invoke(_world, new object[] { body });
            WorldObject door = Body(ObjectType.Portal, 3);
            door.PortalFlags = 5;
            Dispel(door);
            Assert.IsTrue(door.Locked);
            Assert.AreEqual(1, door.PortalFlags);
            _caster.ObjectFlags = 0x80000;
            _caster.SpellFlags = 0x10000;
            _caster.CritterFlags2 = 0x400000;
            _caster.ArtId = 0x23450040;
            typeof(ArcanumSectorDemo).GetMethod("TransformSpellTarget", PrivateInstance)
                .Invoke(_world, new object[] { Run(0), _caster, 0, 0 });
            Dispel(_caster);
            Assert.Zero(_caster.SpellFlags | _caster.ObjectFlags | _caster.CritterFlags2);
            Assert.AreEqual(0x23450040, _caster.ArtId);
        }

        [Test]
        public void AreaTargets_IncludeUnregisteredPlayerAndFilterCasterAndCorpses()
        {
            WorldObject living = Body(ObjectType.Npc, 2);
            WorldObject corpse = Body(ObjectType.Npc, 3);
            corpse.IsDead = true;
            var run = Run(SpellTargetFlags.ObjRadius | SpellTargetFlags.Object
                | SpellTargetFlags.ObjTCritter | SpellTargetFlags.ObjNoSelf | SpellTargetFlags.ObjNoStCritterDead, 3);
            run.TargetObject = null;
            run.TargetTile = _caster.Tile;
            CollectionAssert.AreEquivalent(new[] { _pc, living }, Stage(run));
        }

        [Test]
        public void PartyExpansion_UsesActualSourceAndPcLeaderHierarchy()
        {
            WorldObject follower = Body(ObjectType.Npc, 2);
            follower.gameObject.AddComponent<FollowerController>().SetLeader(_pc);
            var run = Run(SpellTargetFlags.AllPartyCritters | SpellTargetFlags.ObjTCritter | SpellTargetFlags.Object);
            CollectionAssert.AreEquivalent(new[] { _caster }, Stage(run)); // native object_list_team(NPC)
            run.Caster = _pc.Critter;
            run.SourceObject = _pc;
            run.TargetObject = _pc;
            CollectionAssert.AreEquivalent(new[] { _pc, follower }, Stage(run));
        }

        [Test]
        public void ComponentFilter_UsesCurrentStageTargetAndApplySelfRedirectsToCaster()
        {
            var run = Run(SpellTargetFlags.Object);
            run.CurrentTargetObject = _pc;
            run.TargetObject = _caster;
            var component = new SpellComponent
            {
                Targets = new SpellTargetParameters { Flags = SpellTargetFlags.Object | SpellTargetFlags.ObjTCritter | SpellTargetFlags.ObjNoSelf },
            };
            CollectionAssert.AreEqual(new[] { _pc }, Component(run, component));
            component.ApplyTargets.Flags = SpellTargetFlags.Self;
            CollectionAssert.AreEqual(new[] { _caster }, Component(run, component));
        }

        [Test]
        public void ApplySummoned_UsesCurrentCreationBatchAndPersistsForLaterComponents()
        {
            var run = Run(SpellTargetFlags.Tile);
            WorldObject previous = Body(ObjectType.Npc, 2), first = Body(ObjectType.Npc, 3), second = Body(ObjectType.Npc, 4);
            run.SummonedObjects.AddRange(new[] { previous, first, second });
            run.CurrentSummons.AddRange(new[] { first, second });
            var redirect = new SpellComponent { ApplyTargets = new SpellTargetParameters { Flags = SpellTargetFlags.Summoned | SpellTargetFlags.Object } };
            CollectionAssert.AreEqual(new[] { first, second }, Component(run, redirect));
            CollectionAssert.AreEqual(new[] { first, second }, Component(run, new SpellComponent()));
        }

        [Test]
        public void MixedAreaAndTileStage_ExecutesTileOnlyComponentOnce()
        {
            var run = Run(SpellTargetFlags.ObjRadius | SpellTargetFlags.ObjTCritter | SpellTargetFlags.Tile, 2);
            Assert.IsFalse(Rows(run).Exists(row => row.Tile.HasValue), "An object alone does not provide orig_target_loc");
            run.TargetObject = null;
            run.TargetTile = _caster.Tile;
            Assert.AreEqual(run.TargetTile, Rows(run)[0].Tile);
            var component = new SpellComponent { Targets = new SpellTargetParameters { Flags = SpellTargetFlags.Tile } };
            int executions = 0;
            foreach (WorldObject current in Stage(run))
            {
                run.CurrentTargetObject = current;
                executions += Component(run, component).Count;
            }
            Assert.AreEqual(1, executions);
        }

        [Test]
        public void EmptyTilePredicate_UsesNoBlockFlagAndIncludesPlayerOccupancy()
        {
            var rule = new SpellTargetParameters { Flags = SpellTargetFlags.Tile | SpellTargetFlags.TileEmpty };
            MethodInfo matches = typeof(ArcanumSectorDemo).GetMethod("MatchesSpellTile", PrivateInstance);
            Assert.IsFalse((bool)matches.Invoke(_world, new object[] { rule, _pc.Tile, _caster }));
            _pc.ObjectFlags = 0x400;
            Assert.IsTrue((bool)matches.Invoke(_world, new object[] { rule, _pc.Tile, _caster }));
            _pc.ObjectFlags = 0x40;
            Assert.IsFalse((bool)matches.Invoke(_world, new object[] { rule, _pc.Tile, _caster }));
        }

        [Test]
        public void WallKeepsBothEndsWhenItsCenterIsBlocked()
        {
            var run = Run(SpellTargetFlags.Tile | SpellTargetFlags.TileRadiusWall, 2);
            run.TargetObject = null;
            run.TargetTile = new Vector2Int(4, 4);
            var component = new SpellComponent
            {
                Targets = new SpellTargetParameters { Flags = SpellTargetFlags.Tile | SpellTargetFlags.TileEmptyImmobiles },
            };
            _state.BlockTerrain(run.TargetTile.Value);
            List<SpellTargetRow> rows = Rows(run);
            Assert.AreEqual(3, rows.Count);
            Assert.AreEqual(run.TargetTile, rows[0].Tile);
            int count = 0;
            foreach (SpellTargetRow row in rows)
            {
                run.CurrentTile = row.Tile;
                count += Component(run, component).Count;
            }
            Assert.AreEqual(2, count);
        }

        [Test]
        public void PcExclusionIsScopedToCritterMasks()
        {
            var run = Run(SpellTargetFlags.Object | SpellTargetFlags.ObjNoTPc);
            Assert.IsTrue(_world.CanCastSpellWorld(_caster.Critter, run.Spell, _pc, null));
            run.Spell.StageTargets[0].Flags |= SpellTargetFlags.ObjTCritter;
            Assert.IsFalse(_world.CanCastSpellWorld(_caster.Critter, run.Spell, _pc, null));
        }

        [Test]
        public void NpcFindsTheOnlyFreeTileAndClearsTheObject()
        {
            var run = Run(SpellTargetFlags.Tile | SpellTargetFlags.TileEmpty);
            var selected = new SpellTargetRow(_pc);
            var only = new Vector2Int(2, 1);
            for (int x = 0; x <= 3; x++)
                for (int y = 0; y <= 2; y++)
                    if (new Vector2Int(x, y) != only) _state.BlockTerrain(new Vector2Int(x, y));
            Assert.AreEqual(CastResult.Ok, _world.CheckSpellInvocation(_caster.Critter, run.Spell,
                ref selected, new SpellOrigin(_caster, _caster)));
            Assert.IsNull(selected.Object);
            Assert.AreEqual(only, selected.Tile);
        }

        [Test]
        public void ThrownAreaOmitsTheAttackerAndCompanionsOnlyWithThePartyMask()
        {
            WorldObject companion = Body(ObjectType.Npc, 2);
            companion.gameObject.AddComponent<FollowerController>().SetLeader(_pc);
            var run = Run(SpellTargetFlags.Object | SpellTargetFlags.ObjRadius | SpellTargetFlags.ObjTCritter |
                SpellTargetFlags.NonPartyCritters | SpellTargetFlags.Tile, 3);
            run.TargetObject = null;
            run.TargetTile = _pc.Tile;
            run.ParentObject = run.SourceObject = Body(ObjectType.Generic, 2);
            run.Attacker = _pc;
            CollectionAssert.AreEqual(new WorldObject[] { null, _caster }, Stage(run));
            run.Spell.StageTargets[0].Flags &= ~SpellTargetFlags.NonPartyCritters;
            CollectionAssert.AreEquivalent(new WorldObject[] { null, _caster, _pc, companion }, Stage(run));
        }

        [Test]
        public void SavedListContainsTheSceneryOccupantWithoutOtherOwnedObjects()
        {
            WorldObject animal = Body(ObjectType.Npc, 2, false);
            animal.CritterFlags |= WorldObject.OcfAnimal;
            Body(ObjectType.Scenery, 2).WhosInMe = animal;
            var run = Run(SpellTargetFlags.ObjRadius | SpellTargetFlags.ObjTCritter | SpellTargetFlags.ObjStCritterAnimal |
                SpellTargetFlags.Self | SpellTargetFlags.ObjNoSelf | SpellTargetFlags.List, 4);
            run.TargetObject = null;
            run.TargetTile = _caster.Tile;
            CollectionAssert.AreEqual(new[] { animal }, Stage(run));
            run.Objects.Add(_pc);
            run.SummonedObjects.Add(_caster);
            run.Spell.StageTargets[0].Flags = SpellTargetFlags.List;
            CollectionAssert.AreEqual(new[] { animal }, Stage(run));
        }

        [Test]
        public void ThrowGoalHasFourAdditionalRealTimeSubslotsPerActor()
        {
            for (int i = 0; i < 5; i++) Assert.IsTrue(_world.PushSpellGoal(_caster.Critter));
            Assert.IsFalse(_world.PushSpellGoal(_caster.Critter));
            Assert.IsTrue(_world.PushSpellGoal(_pc.Critter));
            _world.PopSpellGoal(_caster.Critter);
            Assert.IsTrue(_world.PushSpellGoal(_caster.Critter));
        }

        [Test]
        public void ActivationKeepsSelfAndShiftSeparateFromAuthoredFilters()
        {
            Spell spell = Run(SpellTargetFlags.Object).Spell;
            Assert.IsTrue(ArcanumSectorDemo.ImmediateSpell(spell, true));
            Assert.IsFalse(ArcanumSectorDemo.ImmediateSpell(spell, false));
            spell.StageTargets[0].Flags |= SpellTargetFlags.ObjNoSelf;
            Assert.IsFalse(ArcanumSectorDemo.ImmediateSpell(spell, true));
            spell.StageTargets[0].Flags = SpellTargetFlags.ObjRadius;
            Assert.IsTrue(ArcanumSectorDemo.ImmediateSpell(spell, false));
            spell.Offensive = true;
            SetField("_pendingSpell", spell);
            Assert.IsFalse(_world.CanAimSpellAt(_pc, false));
            Assert.IsTrue(_world.CanAimSpellAt(_pc, true));
            Assert.IsFalse(_world.CanAimSpellAt(_pc, false));
            Assert.AreEqual(SpellTargetFlags.ObjRadius, spell.StageTargets[0].Flags);
        }

        [Test]
        public void AnonymousCast_AllowsAuthoredCorpseTargetWithoutInventingCaster()
        {
            _pc.IsDead = true;
            var run = Run(SpellTargetFlags.Object | SpellTargetFlags.ObjTCritter | SpellTargetFlags.ObjStCritterDead | SpellTargetFlags.ObjNoSelf);
            bool allowed = _world.CanCastSpellWorld(null, run.Spell, _pc, null);
            Assert.IsTrue(allowed);
        }
    }
}
