using System;
using System.IO;
using System.Reflection;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class NpcEquipmentTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const uint ActorArt = 0x28000000, ItemArt = 0x60000000;
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldObject _actor, _target;
        private DatVirtualFileSystem _vfs;
        private CritterArtResolver _critters;
        private Sprite _icon;
        private string _temp;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("NPC equipment fixture");
            _root.SetActive(false);
            _world = _root.AddComponent<ArcanumSectorDemo>();
            _critters = CritterArtResolver.Create();
            _vfs = new DatVirtualFileSystem();
            _temp = Path.Combine(Path.GetTempPath(), "arc-npc-equipment-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_temp);
            _vfs.MountDirectory(_temp);
            typeof(ArcanumSectorDemo).GetField("_worldState", Instance).SetValue(_world, new WorldState());
            typeof(ArcanumSectorDemo).GetField("_vfs", Instance).SetValue(_world, _vfs);
            typeof(ArcanumSectorDemo).GetField("_critters", Instance).SetValue(_world, _critters);
            _icon = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), Vector2.zero);
            _actor = Spawn("fighter", ObjectType.Npc);
            _target = Spawn("target", ObjectType.Npc);
            _actor.EnsureCritter().Stats.SetBase(Stat.Strength, 10);
            _actor.Critter.Skills.SetBasic(BasicSkill.Melee, 3);
            ProvideArt(CritterArtResolver.WithAnimRotation(ActorArt | 2, 20, 0));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Object.DestroyImmediate(_icon);
            _vfs.Dispose();
            Directory.Delete(_temp, true);
        }

        private void ProvideArt(uint art)
        {
            string path = Path.Combine(_temp, DatFileEntry.Normalize(_critters.Resolve(art)));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, Array.Empty<byte>());
        }

        private WorldObject Spawn(string name, ObjectType type)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(_root.transform, false);
            obj.transform.position = IsoProjection.TileToWorld(0, 0, _world.RenderPixelsPerUnit);
            var body = obj.AddComponent<WorldObject>();
            body.Type = type;
            body.ArtId = type == ObjectType.Npc ? ActorArt : ItemArt;
            body.Oid = name;
            body.Worth = 1;
            body.Icon = _icon;
            _world.World.Register(body);
            _world.World.RegisterByOid(body);
            return body;
        }

        private WorldObject MakeWeapon(string name, int damage, int range, bool give = true)
        {
            WorldObject item = Spawn(name, ObjectType.Weapon);
            item.UseArtId = ItemArt | (2u << 6);
            item.WeaponData = new WeaponFields { Range = range };
            item.WeaponData.DamageMin[0] = item.WeaponData.DamageMax[0] = damage;
            if (give) Assert.IsTrue(_world.InsertCreatedItem(item, _actor));
            return item;
        }

        private void Choose(int flag = 0x80)
        {
            _actor.NpcFlags = flag;
            var method = typeof(ArcanumSectorDemo).GetMethod("CheckNpcWield", Instance);
            Assert.IsTrue((bool)method.Invoke(_world, new object[] { _actor, _target }));
            Assert.AreEqual(0, _actor.NpcFlags & flag);
        }

        [Test]
        public void InRangeWeaponBeatsStrongerShortWeaponAndWeakerLongWeapon()
        {
            _target.transform.position = IsoProjection.TileToWorld(5, 0, _world.RenderPixelsPerUnit);
            WorldObject shortWeapon = MakeWeapon("short", 80, 1);
            WorldObject bestReach = MakeWeapon("best reach", 25, 4);
            bestReach.WeaponData.MagicRangeAdjustment = 1;
            WorldObject fatigue = MakeWeapon("weaker reach", 2, 8);
            fatigue.WeaponData.DamageMin[4] = fatigue.WeaponData.DamageMax[4] = 5;
            Choose();
            Assert.AreSame(bestReach, WeaponResolver.For(_actor, null).SourceItem);
            _target.transform.position = _actor.transform.position;
            Choose();
            Assert.AreSame(shortWeapon, WeaponResolver.For(_actor, null).SourceItem);
            Assert.That(bestReach.InvLocation, Is.InRange(0, 119));
        }

        [Test]
        public void DryBowBrokenWeaponAndMissingAttackArtAreExcluded()
        {
            _actor.Critter.Skills.SetBasic(BasicSkill.Bow, 5);
            WorldObject bow = MakeWeapon("bow", 100, 8);
            bow.WeaponData.AmmoType = 0;
            MakeWeapon("broken", 100, 1).ArtId |= 0x400;
            MakeWeapon("missing attack art", 100, 1).UseArtId = ItemArt | (3u << 6);
            WorldObject fallback = MakeWeapon("usable", 4, 1);
            Choose();
            Assert.AreSame(fallback, WeaponResolver.For(_actor, null).SourceItem);
            WorldObject arrows = Spawn("arrows", ObjectType.Ammo);
            arrows.AmmoItemType = 0;
            arrows.AmmoQuantity = 4;
            Assert.IsTrue(_world.InsertCreatedItem(arrows, _actor));
            Choose();
            Assert.AreSame(bow, WeaponResolver.For(_actor, null).SourceItem);
        }

        [Test]
        public void GroundWeaponIsPickedWieldedAndUsedForTheFollowingAttack()
        {
            WorldObject weapon = MakeWeapon("ground weapon", 9, 1, false);
            _actor.NpcFlags = 0x02000000;
            Assert.IsTrue((bool)typeof(ArcanumSectorDemo).GetMethod("TryStartNpcPickup", Instance)
                .Invoke(_world, new object[] { _actor }));
            typeof(ScriptedSkillController).GetMethod("Update", Instance)
                .Invoke(_actor.GetComponent<ScriptedSkillController>(), null);
            Assert.AreEqual(_actor.Oid, weapon.ParentOid);
            Assert.AreNotEqual(0, _actor.NpcFlags & 0x40);
            Choose(0x40);
            Weapon equipped = WeaponResolver.For(_actor, Weapon.Unarmed());
            Assert.AreSame(weapon, equipped.SourceItem);
            var damage = new int[Weapon.DamageTypeCount];
            CombatMath.ComputeDamage(_actor.Critter, _target.EnsureCritter(), equipped, default, false,
                (min, max) => min, damage);
            Assert.AreEqual(9, damage[0]);
        }

        [Test]
        public void TorsoUsesInventoryCoverageUseArtSizeAndWorth()
        {
            WorldObject armor = Spawn("medium armor", ObjectType.Armor);
            armor.InventoryArtId = ItemArt;
            armor.ArtId = ItemArt | (2u << 14); // ground art says helmet
            armor.UseArtId = ItemArt | (2u << 6) | 0x20;
            armor.ArmorFlags = 2;
            armor.Worth = 150;
            Assert.IsTrue(_world.InsertCreatedItem(armor, _actor));
            WorldObject small = Spawn("small armor", ObjectType.Armor);
            small.ArmorFlags = 1;
            small.Worth = 1000;
            Assert.IsTrue(_world.InsertCreatedItem(small, _actor));
            ProvideArt(ActorArt | (2u << 20) | 0x20);
            Choose(0x40);
            Assert.AreEqual(EquipmentSlots.LocOf(EquipmentSlots.Armor), armor.InvLocation);
            Assert.AreEqual(2, CritterArtResolver.ArmorOf(_actor.ArtId));
            Assert.AreEqual(0x20u, _actor.ArtId & 0x30u);
            var saved = ItemSaveMapper.Capture(armor).Clone();
            WorldObject restored = Spawn("restored", ObjectType.Armor);
            ItemSaveMapper.Apply(saved, restored);
            Assert.AreEqual(armor.UseArtId, restored.UseArtId);
            Assert.AreEqual(armor.InventoryArtId, restored.InventoryArtId);
            Assert.AreEqual(armor.ArmorFlags, restored.ArmorFlags);
        }
    }
}
