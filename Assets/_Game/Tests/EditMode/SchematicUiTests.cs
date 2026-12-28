using System;
using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.UI;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class SchematicUiTests
    {
        private GameObject _root;
        private ArcanumSectorDemo _demo;
        private CraftingWindow _window;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("schematic test");
            _root.SetActive(false);
            _demo = _root.AddServed<ArcanumSectorDemo>();
            GameObject panel = Child("book");
            _window = panel.AddServed<CraftingWindow>();
            Set(_window, "_crafting", CraftingOfWorld);
            Get<GameTables>(_window, "_tables").PutSchematics(SchematicTable.Read(Mes(
                (4000, "0"), (4001, "1"), (4002, "1"), (4003, "100"),
                (4004, "200"), (4005, "300"), (4006, "1")), Mes((0, "Blueprint"), (1, "Description"))));
        }

        private Crafting CraftingOfWorld => Get<Crafting>(_demo, "_crafting");

        [TearDown]
        public void TearDown()
        {
            if (_window && _window.IsShown) _window.Close();
            if (_root) Object.DestroyImmediate(_root);
        }

        [Test]
        public void NpcAuthoredDegreesPopulateRecipesOnceWithoutAFrontTitlePage()
        {
            WorldObject npc = Body("crafter", ObjectType.Npc);
            npc.SpellTech = new int[25];
            npc.SpellTech[17] = 2;
            npc.SpellTech[18] = 20;
            npc.SpellTech[19] = -1;
            Critter actor = npc.EnsureCritter();
            Assert.That(actor.TechDegrees[1], Is.EqualTo(7));
            Assert.That(actor.TechDegrees[2], Is.Zero);
            _window.BindCrafter(actor);
            Assert.That(Pages(), Is.EqualTo(new[] { 2000, 2010 }));
            actor.TechDegrees[0] = 0;
            Assert.That(npc.EnsureCritter(), Is.SameAs(actor));
            _window.BindCrafter(actor);
            Assert.That(Pages(), Is.EqualTo(new[] { 6000 }));
        }

        [Test]
        public void FollowerBookResetsViewAndNeverInheritsPlayersFoundSchematics()
        {
            WorldObject pc = Body("player", ObjectType.Pc);
            var player = new PlayerCharacter(pc, CritterStats.Default());
            pc.Critter = player;
            player.SchematicsFound.Add(4000);
            Set(_window, "_localPlayer", new LocalPlayer { Character = player });
            _window.BindCrafter(player);
            Call(_window, "SetView", true);
            Assert.That(Pages(), Is.EqualTo(new[] { 4000 }));

            WorldObject npc = Body("crafter", ObjectType.Npc);
            Critter actor = npc.EnsureCritter();
            actor.TechDegrees[0] = 1;
            _window.BindCrafter(actor);
            Assert.That(_window.Crafter, Is.SameAs(actor));
            Assert.That(Pages(), Is.EqualTo(new[] { 2000 }));
            Call(_window, "SetView", true);
            Assert.That(Pages(), Is.EqualTo(new[] { 6000 }));
        }

        [Test]
        public void LearnedAndFoundViewsRememberIndependentDisciplineAndPage()
        {
            WorldObject pc = Body("player", ObjectType.Pc);
            var player = new PlayerCharacter(pc, CritterStats.Default());
            player.TechDegrees[2] = 3;
            _window.BindCrafter(player);
            Call(_window, "SetTech", 2);
            Call(_window, "Turn", 1);
            Call(_window, "SetView", true);
            Call(_window, "SetTech", 5);
            Call(_window, "SetView", false);
            Assert.That(Get<int>(_window, "_tech"), Is.EqualTo(2));
            Assert.That(Get<int>(_window, "_page"), Is.EqualTo(1));
            Call(_window, "SetView", true);
            Assert.That(Get<int>(_window, "_tech"), Is.EqualTo(5));
        }

        [Test]
        public void ComponentSearchUsesCraftersPackAndNativeEligibilityAndAlternativePriority()
        {
            WorldObject npc = Body("crafter", ObjectType.Npc);
            WorldObject worn = Item(100, 1000);
            WorldObject broken = Item(100, 2);
            broken.ArtId = 0x60000400;
            WorldObject renamed = Item(100, 3);
            renamed.DescriptionIndex = 17;
            WorldObject destroyed = Item(100, 6);
            destroyed.ObjectFlags |= 1u;
            WorldObject hotkey = Item(100, 2000);
            WorldObject ordinary = Item(100, 4);
            WorldObject alternate = Item(200, 5);
            npc.Inventory = new List<WorldObject> { worn, broken, renamed, destroyed, hotkey, alternate, ordinary };
            Assert.That(CraftingOfWorld.FindComponent(npc, new[] { 100, 200 }, out int alt), Is.SameAs(ordinary));
            Assert.That(alt, Is.Zero);
            npc.Inventory.Remove(ordinary);
            Assert.That(CraftingOfWorld.FindComponent(npc, new[] { 100, 200 }, out alt), Is.SameAs(hotkey));
            Assert.That(alt, Is.Zero);
            npc.Inventory.Remove(hotkey);
            Assert.That(CraftingOfWorld.FindComponent(npc, new[] { 100, 200 }, out alt), Is.SameAs(alternate));
            Assert.That(alt, Is.EqualTo(1));
            Assert.That(CraftingOfWorld.FindComponent(Body("other", ObjectType.Npc), new[] { 100, 200 }, out _), Is.Null);
        }

        [Test]
        public void ManualMoveChangesWhichCopyIsUsedAndLastHotkeyIsFallback()
        {
            WorldObject crafter = Workshop();
            WorldObject original = Ingredient(crafter, 100);
            WorldObject other = Ingredient(crafter, 100);
            int[] choices = { 100 };
            Assert.That(TestServices.PartOf<Packs>(_demo).SetLocation(original, crafter, 3), Is.True);
            Assert.That(CraftingOfWorld.FindComponent(crafter, choices, out _), Is.SameAs(other));
            original.InvLocation = 2002;
            other.InvLocation = 2005;
            Assert.That(CraftingOfWorld.FindComponent(crafter, choices, out _), Is.SameAs(original));
        }

        [TestCase(100, 200, 300)]
        [TestCase(100, 202, 302)]
        [TestCase(101, 202, 301)]
        [TestCase(102, 201, 302)]
        public void CraftSchematic_UsesMatchedVariantAndCraftersInventory(int first, int second, int product)
        {
            var prototype = new ObjectProtoInfo(product, ObjectType.Ammo, 0) { AmmoQuantity = 10 };
            WorldObject npc = Workshop(prototype);
            WorldObject a = Ingredient(npc, first);
            WorldObject b = Ingredient(npc, second);
            WorldObject playersCopy = Ingredient(_demo.Player, 100);
            var changed = new List<WorldObject>();
            TestServices.PartOf<Packs>(_demo).Changed += changed.Add;
            Assert.That(CraftingOfWorld.Craft(Recipe(), npc), Is.True);
            Assert.That(a.AmmoQuantity, Is.EqualTo(1));
            Assert.That(b.AmmoQuantity, Is.EqualTo(1));
            Assert.That(changed, Is.EqualTo(new[] { npc, npc, npc }));
            Assert.That(playersCopy.AmmoQuantity, Is.EqualTo(2));
            Assert.That(_demo.Player.Inventory, Has.Count.EqualTo(1));
            WorldObject result = npc.Inventory.Find(i => i.PrototypeNumber == product);
            Assert.That(result.ParentOid, Is.EqualTo(npc.Oid));
            Assert.That(result.AmmoQuantity, Is.EqualTo(10));
            Assert.That(TestServices.PartOf<ItemRules>(_demo).SizeOf(result), Is.EqualTo(Vector2Int.one));
            Assert.That(_demo.World.ByOid(result.Oid), Is.SameAs(result));
        }

        [Test]
        public void CraftSchematic_MissingComponentCostsNothingButFailedCreationConsumesBoth()
        {
            WorldObject npc = Workshop();
            WorldObject first = Ingredient(npc, 100);
            Assert.That(CraftingOfWorld.Craft(Recipe(), npc), Is.False);
            Assert.That(first.AmmoQuantity, Is.EqualTo(2));
            WorldObject second = Ingredient(npc, 200);
            Assert.That(CraftingOfWorld.Craft(Recipe(), npc), Is.False);
            Assert.That(first.AmmoQuantity, Is.EqualTo(1));
            Assert.That(second.AmmoQuantity, Is.EqualTo(1));
            Assert.That(npc.Inventory, Has.Count.EqualTo(2));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CraftSchematic_RefusedProductsRemainAtCraftersFeet(bool overweight)
        {
            WorldObject npc = Workshop(new ObjectProtoInfo(300, ObjectType.Generic, 0, weight: overweight ? 100000 : 0));
            WorldObject empty = Ingredient(npc, 100);
            empty.AmmoQuantity = 0;
            WorldObject second = Ingredient(npc, 200);
            int cells = overweight ? 2 : InventorySpace.Columns * InventorySpace.CritterRows;
            while (npc.Inventory.Count < cells) Ingredient(npc, 500);
            var schematic = Recipe();
            schematic.Qty = 2;
            Assert.That(CraftingOfWorld.Craft(schematic, npc), Is.True);
            Assert.That(empty.AmmoQuantity, Is.Zero);
            Assert.That(second.AmmoQuantity, Is.EqualTo(1));
            Assert.That(npc.Inventory, Has.Count.EqualTo(cells));
            List<WorldObject> ground = _demo.World.ObjectsAt(npc.Tile);
            Assert.That(ground, Has.Count.EqualTo(2));
            foreach (WorldObject product in ground)
            {
                Assert.That(product.PrototypeNumber, Is.EqualTo(300));
                Assert.That(product.ParentOid, Is.Null);
                Assert.That(TestServices.PartOf<ItemRules>(_demo).CheckInsert(product, npc, out _), Is.EqualTo(overweight ? ItemRefusal.TooHeavy : ItemRefusal.NoRoom));
            }
        }

        [Test]
        public void Book_InsufficientExpertiseAndIncompleteRecipesKeepBothComponents()
        {
            Workshop(new ObjectProtoInfo(120, ObjectType.Ammo, 0) { ItemComplexity = -10 });
            WorldObject actor = _demo.Player;
            WorldObject first = Ingredient(actor, 120);
            WorldObject second = Ingredient(actor, 220);
            var pc = (PlayerCharacter)actor.Critter;
            pc.SchematicsFound.Add(4000);
            Set(_window, "_demo", _demo);
            Set(_window, "_localPlayer", new LocalPlayer { Character = pc });
            _window.BindCrafter(pc);
            _window.ShowPage(0, true, 0);
            _window.CombineCurrent();
            Assert.That(_window.LastFeedback, Does.Contain("expertise"));
            Assert.That(first.AmmoQuantity, Is.EqualTo(2));
            Assert.That(second.AmmoQuantity, Is.EqualTo(2));

            pc.TechDegrees[0] = 1;
            Get<GameTables>(_window, "_tables").Schematics.Get(4000).Item2 = Array.Empty<int>();
            _window.ShowPage(0, true, 0);
            _window.CombineCurrent();
            Assert.That(_window.LastFeedback, Does.Contain("missing"));
            Assert.That(first.AmmoQuantity, Is.EqualTo(2));
            Assert.That(second.AmmoQuantity, Is.EqualTo(2));
        }

        [Test]
        public void CraftSchematic_TechnophobiaRefusesOnlyThePickup()
        {
            Workshop(new ObjectProtoInfo(300, ObjectType.Generic, 0) { ItemComplexity = -10 });
            HeroIdentity hero = Get<HeroIdentity>(_demo, "_hero");
            typeof(HeroIdentity).GetProperty(nameof(HeroIdentity.Background)).SetValue(hero, new BackgroundLibrary.Background { Index = 72 });
            WorldObject actor = _demo.Player;
            Ingredient(actor, 100);
            Ingredient(actor, 200);
            Assert.That(CraftingOfWorld.Craft(Recipe(), actor), Is.True);
            WorldObject made = _demo.World.ObjectsAt(actor.Tile).Find(i => i.PrototypeNumber == 300);
            Assert.That(made.ParentOid, Is.Null);
            Assert.That(TestServices.PartOf<ItemRules>(_demo).CheckInsert(made, actor, out _), Is.EqualTo(ItemRefusal.PickupTech));
        }

        [Test]
        public void CraftSchematic_DestroyAndGetVetoesPreserveComponentAndLeaveProductOnGround()
        {
            var product = new ObjectProtoInfo(300, ObjectType.Generic, 0)
            {
                ScriptAttachments = new List<ObjectScriptAttachment>
                {
                    new ObjectScriptAttachment { AttachmentPoint = (int)Sap.Get, Number = 901 },
                },
            };
            WorldObject npc = Workshop(product);
            var database = ScriptDatabase.Load(null);
            var veto = new ScriptFile();
            veto.Entries.Add(new ScriptCondition
            {
                Type = (int)Sct.True,
                Action = new ScriptAction { Type = (int)Sat.ReturnAndSkipDefault },
            });
            Get<Dictionary<int, ScriptFile>>(database, "_byNum")[901] = veto;
            Set(_demo, "_scriptDb", database);
            WorldObject first = Ingredient(npc, 100);
            first.Type = ObjectType.Generic;
            first.SetScriptNumber(Sap.Destroy, 901);
            WorldObject second = Ingredient(npc, 200);
            Assert.That(CraftingOfWorld.Craft(Recipe(), npc), Is.True);
            Assert.That(npc.Inventory, Does.Contain(first));
            Assert.That(_demo.World.ByOid(first.Oid), Is.SameAs(first));
            Assert.That(second.AmmoQuantity, Is.EqualTo(1));
            WorldObject made = _demo.World.ObjectsAt(npc.Tile)[0];
            Assert.That(made.PrototypeNumber, Is.EqualTo(300));
            Assert.That(made.ParentOid, Is.Null);
            Assert.That(TestServices.PartOf<ItemRules>(_demo).CheckInsert(made, npc, out _), Is.EqualTo(ItemRefusal.None));
        }

        private WorldObject Workshop(params ObjectProtoInfo[] products)
        {
            var entries = Get<Dictionary<int, ObjectProtoInfo>>(Get<ProtoLibrary>(_demo, "_protos"), "_cache");
            foreach (ObjectProtoInfo product in products) entries[product.ProtoNumber] = product;
            _demo.Map = new LoadedMap(null, new WorldState());
            _demo.World.MarkSectorLoaded(Vector2Int.zero);
            WorldObject player = Body("pc", ObjectType.Pc);
            player.Critter = new PlayerCharacter(player, CritterStats.Default());
            Set(_demo, "_playerObject", player);
            _demo.World.RegisterByOid(player);
            WorldObject npc = Body("crafter", ObjectType.Npc);
            npc.Tile = new Vector2Int(4, 7);
            npc.transform.position = IsoProjection.TileToWorld(npc.Tile.x, npc.Tile.y, _demo.RenderPixelsPerUnit);
            npc.EnsureCritter();
            _demo.World.RegisterByOid(npc);
            return npc;
        }

        private WorldObject Ingredient(WorldObject holder, int proto)
        {
            int cell = holder.EnsureInventory().Count;
            WorldObject item = Body(holder.Oid + "_" + cell, ObjectType.Ammo);
            item.PrototypeNumber = proto;
            item.InvLocation = cell;
            item.AmmoQuantity = 2;
            item.ParentOid = holder.Oid;
            holder.Inventory.Add(item);
            _demo.World.RegisterByOid(item);
            return item;
        }

        private static SchematicInfo Recipe() => new SchematicInfo
        {
            Id = 2000,
            Item1 = new[] { 100, 101, 102 },
            Item2 = new[] { 200, 201, 202 },
            Product = new[] { 300, 301, 302 },
        };

        [Test]
        public void ScriptActionResolvesLeaderChainAndTogglesBeforeDeadActorCheck()
        {
            WindowsManager windows = _root.AddComponent<WindowsManager>();
            Get<Dictionary<Type, BaseWindow>>(windows, "_windowRegistry").Add(typeof(CraftingWindow), _window);
            Set(_demo, "_windows", windows);
            Set(CraftingOfWorld, "_windows", windows);
            WorldObject pc = Body("player", ObjectType.Pc);
            pc.Critter = new PlayerCharacter(pc, CritterStats.Default());
            Set(_demo, "_playerObject", pc);
            WorldObject leader = Body("leader", ObjectType.Npc);
            leader.LeaderOid = pc.Oid;
            WorldObject crafter = Body("crafter", ObjectType.Npc);
            crafter.LeaderOid = leader.Oid;
            var world = new WorldState();
            world.RegisterByOid(leader);
            _demo.Map = new LoadedMap(null, world);

            _demo.StartSchematicUi(crafter);
            Assert.That(_window.IsShown, Is.True);
            Assert.That(_window.Crafter, Is.SameAs(crafter.Critter));
            crafter.IsDead = true;
            _demo.StartSchematicUi(crafter);
            Assert.That(_window.IsShown, Is.False);
            _demo.StartSchematicUi(crafter);
            Assert.That(_window.IsShown, Is.False);
            crafter.IsDead = false;
            leader.LeaderOid = crafter.Oid;
            world.RegisterByOid(crafter);
            _demo.StartSchematicUi(crafter);
            Assert.That(_window.IsShown, Is.False, "A cyclic NPC leader chain has no PC UI owner.");
        }

        [Test]
        public void SavedDescriptionOverrideSurvivesJsonWhileLegacyRetainsPrototypeDescription()
        {
            WorldObject item = Item(100, 0);
            item.DescriptionIndex = 17;
            ItemSaveMapper.Apply(JsonConvert.DeserializeObject<ItemRecord>("{\"Proto\":100}"), item);
            Assert.That(item.DescriptionIndex, Is.EqualTo(17));
            item.DescriptionIndex = 0;
            string json = JsonConvert.SerializeObject(ItemSaveMapper.Capture(item));
            item.DescriptionIndex = 17;
            ItemSaveMapper.Apply(JsonConvert.DeserializeObject<ItemRecord>(json), item);
            Assert.That(item.DescriptionIndex, Is.Zero);
        }

        [Test]
        public void AuthoredDescriptionUsesInstanceOverrideIncludingZeroOtherwisePrototype()
        {
            WorldObject item = Item(100, 0);
            var proto = new ObjectProtoInfo(100, ObjectType.Generic, 0, description: 17);
            ObjectBuilder.FillItem(item, null, proto);
            Assert.That(item.DescriptionIndex, Is.EqualTo(17));
            var instance = new ObjectInstance(ObjectType.Generic, 100, null, null, 0, 0, description: 0);
            ObjectBuilder.FillItem(item, instance, proto);
            Assert.That(item.DescriptionIndex, Is.Zero);
        }

        private GameObject Child(string name)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(_root.transform);
            return obj;
        }

        private WorldObject Body(string oid, ObjectType type)
        {
            WorldObject body = Child(oid).AddComponent<WorldObject>();
            body.Type = type;
            body.Oid = oid;
            return body;
        }

        private WorldObject Item(int proto, int location)
        {
            WorldObject item = Body("item", ObjectType.Generic);
            item.PrototypeNumber = proto;
            item.InvLocation = location;
            return item;
        }

        private List<int> Pages() => Get<List<int>>(_window, "_pages");
        private static T Get<T>(object target, string field) => (T)target.GetType()
            .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType()
            .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        private static void Call(object target, string method, params object[] args) => target.GetType()
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);
        private static MesFile Mes(params (int key, string text)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach ((int key, string text) in entries) list.Add(new KeyValuePair<int, string>(key, text));
            return new MesFile(list);
        }
    }
}
