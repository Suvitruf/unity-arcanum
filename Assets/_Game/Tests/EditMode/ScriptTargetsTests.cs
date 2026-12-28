using System;
using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.World;
using Arcanum.Script;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class ScriptTargetsTests
    {
        private GameObject _root;
        private ArcanumSectorDemo _host;
        private WorldState _state;
        private Camera _camera;
        private readonly Dictionary<WorldObject, List<WorldObject>> _direct = new Dictionary<WorldObject, List<WorldObject>>();

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("script-target-tests"); _root.SetActive(false);
            _host = _root.AddServed<ArcanumSectorDemo>();
            _state = new WorldState();
            _host.Map = new LoadedMap(null, _state);
            var cameraObject = new GameObject("script-target-camera"); cameraObject.transform.SetParent(_root.transform);
            _camera = cameraObject.AddComponent<Camera>(); _camera.orthographic = true;
            _camera.orthographicSize = 3; _camera.aspect = 4f / 3f;
            _camera.transform.position = new Vector3(0, -40, -10);
            SetField("_scriptTargetCamera", _camera);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root) Object.DestroyImmediate(_root);
            _direct.Clear();
        }

        private void SetField(string name, object value)
            => typeof(ArcanumSectorDemo).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_host, value);

        private WorldObject Body(string name, ObjectType type = ObjectType.Npc, int x = 200, int y = 300)
        {
            var go = new GameObject(name); go.transform.SetParent(_root.transform);
            WorldObject obj = go.AddComponent<WorldObject>(); obj.Oid = name; obj.Type = type;
            obj.Tile = new Vector2Int(x, y); obj.transform.position = IsoProjection.TileToWorld(x, y, _host.RenderPixelsPerUnit);
            _state.Register(obj); _state.RegisterByOid(obj);
            return obj;
        }

        private IEnumerable<WorldObject> Direct(WorldObject obj)
            => obj && _direct.TryGetValue(obj, out List<WorldObject> result) ? result : Array.Empty<WorldObject>();

        private IEnumerable<WorldObject> All(WorldObject obj)
        {
            foreach (WorldObject child in Direct(obj)) yield return child;
            foreach (WorldObject child in Direct(obj)) foreach (WorldObject nested in All(child)) yield return nested;
        }

        private object[] Resolve(Sfo focus, WorldObject triggerer)
            => ScriptTargets.Resolve(focus, 0, new ScriptContext { Triggerer = triggerer }, null, Direct, All, null);

        [Test]
        public void PartyIsTriggerer_FollowersAreDirect_GroupAppendsTriggerer_TeamIncludesDescendants()
        {
            WorldObject player = Body("player", ObjectType.Pc), first = Body("first"), second = Body("second"), nested = Body("nested");
            _direct[player] = new List<WorldObject> { first, second }; _direct[first] = new List<WorldObject> { nested };
            CollectionAssert.AreEqual(new[] { player }, Resolve(Sfo.EveryoneInParty, player));
            CollectionAssert.AreEqual(new[] { first, second }, Resolve(Sfo.EveryFollower, player));
            CollectionAssert.AreEqual(new[] { first, second, player }, Resolve(Sfo.EveryoneInGroup, player));
            CollectionAssert.AreEqual(new[] { player, first, second, nested }, Resolve(Sfo.EveryoneInTeam, player));
            CollectionAssert.AreEqual(new[] { first }, Resolve(Sfo.EveryoneInTeam, first));
            CollectionAssert.AreEqual(new[] { nested }, Resolve(Sfo.EveryFollower, first));
        }

        [TestCase(Sfo.EveryFollower, Sfo.AnyFollower)]
        [TestCase(Sfo.EveryoneInGroup, Sfo.AnyoneInGroup)]
        [TestCase(Sfo.EveryoneInParty, Sfo.AnyoneInParty)]
        [TestCase(Sfo.EveryoneInTeam, Sfo.AnyoneInTeam)]
        public void AnyAndEveryResolveIdenticalOrderedMembership(Sfo every, Sfo any)
        {
            WorldObject leader = Body("leader", ObjectType.Pc), follower = Body("follower");
            _direct[leader] = new List<WorldObject> { follower };
            CollectionAssert.AreEqual(Resolve(every, leader), Resolve(any, leader));
        }

        [Test]
        public void GenericObjectSlotsResolveWithoutLosingIdentity()
        {
            object triggerer = new object(), attachee = new object(), extra = new object(), local = new object(), current = new object();
            WorldObject player = Body("player", ObjectType.Pc);
            var context = new ScriptContext { Triggerer = triggerer, Attachee = attachee, Extra = extra, CurrentLoopedObject = current };
            context.LocalObjects[7] = local;
            foreach (var pair in new[] { (Sfo.Triggerer, triggerer), (Sfo.Attachee, attachee), (Sfo.ExtraObject, extra),
                (Sfo.LocalObject, local), (Sfo.CurrentLoopedObject, current), (Sfo.Player, (object)player) })
                CollectionAssert.AreEqual(new[] { pair.Item2 }, ScriptTargets.Resolve(pair.Item1, 7, context, player, null, null, null));
            Assert.IsEmpty(ScriptTargets.Resolve(Sfo.LocalObject, 10, context, player, null, null, null));
        }

        [Test]
        public void NativeSetLimitAndGroupAppendDoNotOverflowOrDropTriggerer()
        {
            WorldObject player = Body("leader", ObjectType.Pc); var followers = new List<WorldObject>();
            for (int i = 0; i < 105; i++) followers.Add(Body("follower-" + i));
            _direct[player] = followers;
            object[] direct = Resolve(Sfo.EveryFollower, player), team = Resolve(Sfo.EveryoneInTeam, player), group = Resolve(Sfo.EveryoneInGroup, player);
            Assert.AreEqual(100, direct.Length); Assert.AreSame(followers[99], direct[99]);
            Assert.AreEqual(100, team.Length); Assert.AreSame(followers[98], team[99]);
            Assert.AreEqual(101, group.Length); Assert.AreSame(player, group[100]);
        }

        [TestCase(Sfo.EveryoneInVicinity, Sfo.AnyoneInVicinity, ObjectType.Npc)]
        [TestCase(Sfo.EverySceneryInVicinity, Sfo.AnySceneryInVicinity, ObjectType.Scenery)]
        [TestCase(Sfo.EveryContainerInVicinity, Sfo.AnyContainerInVicinity, ObjectType.Container)]
        [TestCase(Sfo.EveryPortalInVicinity, Sfo.AnyPortalInVicinity, ObjectType.Portal)]
        [TestCase(Sfo.EveryItemInVicinity, Sfo.AnyItemInVicinity, ObjectType.Weapon)]
        public void RealHostVicinityUsesAttacheeAndMatchesTypedAnyEvery(Sfo every, Sfo any, ObjectType type)
        {
            WorldObject center = Body("center", ObjectType.Wall), nearby = Body("near", type, 201, 301);
            WorldObject distant = Body("distant", type, 400, 500), triggerer = Body("triggerer", ObjectType.Pc, 400, 500);
            var context = new ScriptContext { Attachee = center, Triggerer = triggerer };
            CollectionAssert.AreEqual(new[] { nearby }, _host.ResolveFocus((int)every, 999, context));
            CollectionAssert.AreEqual(new[] { nearby }, _host.ResolveFocus((int)any, 999, context));
            context.Attachee = null;
            Assert.IsEmpty(_host.ResolveFocus((int)every, 0, context), "Native vicinity has no triggerer fallback");
        }

        [Test]
        public void ItemVicinityIncludesEveryLooseItemTypeButExcludesAllInventoryScopes()
        {
            WorldObject center = Body("center", ObjectType.Container);
            var expected = new List<WorldObject>();
            for (int type = 5; type <= 14; type++) expected.Add(Body("loose-" + type, (ObjectType)type));
            WorldObject carried = Body("carried", ObjectType.Generic); carried.ParentOid = "player";
            WorldObject equipped = Body("equipped", ObjectType.Armor); equipped.ObjectFlags = 0x1000; equipped.InvLocation = 1001;
            WorldObject contained = Body("contained", ObjectType.Food); contained.ParentOid = center.Oid;
            WorldObject off = Body("off", ObjectType.Gold); off.Off = true;
            WorldObject rawOff = Body("raw-off", ObjectType.Gold); rawOff.ObjectFlags = 2;
            WorldObject destroyed = Body("destroyed", ObjectType.Gold); destroyed.ObjectFlags = 1;
            WorldObject invisible = Body("dontdraw", ObjectType.Gold); invisible.ObjectFlags = 0x100; expected.Add(invisible);
            Body("projectile", ObjectType.Projectile); Body("trap", ObjectType.Trap);
            CollectionAssert.AreEqual(expected, _host.ResolveFocus((int)Sfo.EveryItemInVicinity, 0, new ScriptContext { Attachee = center }));
        }

        [Test]
        public void CritterVicinityIncludesCorpseAndSinglePlayerAtLivePosition()
        {
            WorldObject center = Body("center", ObjectType.Wall), corpse = Body("corpse"), player = Body("player", ObjectType.Pc);
            corpse.IsDead = true; player.Tile = new Vector2Int(900, 900); SetField("_playerObject", player);
            CollectionAssert.AreEqual(new[] { corpse, player }, _host.ResolveFocus((int)Sfo.EveryoneInVicinity, 0, new ScriptContext { Attachee = center }));
        }

        [Test]
        public void VicinityIncludesUnindexedPlayerOnceAndReusesNoPriorMembers()
        {
            WorldObject center = Body("wall", ObjectType.Wall), npc = Body("npc"), player = Body("player", ObjectType.Pc);
            SetField("_playerObject", player);
            var context = new ScriptContext { Attachee = center };
            object[] Query() => _host.ResolveFocus((int)Sfo.EveryoneInVicinity, 0, context);
            _state.Deregister(player);
            object[] initial = Query();
            _state.Register(player);
            _state.Register(player);
            npc.Off = true;
            CollectionAssert.AreEqual(new[] { player }, Query());
            CollectionAssert.AreEqual(new[] { npc, player }, initial);
        }

        [Test]
        public void NativeViewportCornersProduceInclusiveTileRectangleAndExpandWithView()
        {
            var center = new Vector2Int(200, 300);
            RectInt normal = ScriptTargets.VicinityBounds(center, new RectInt(-400, 3700, 800, 600));
            Assert.AreEqual(new RectInt(187, 287, 26, 26), normal);
            Assert.IsTrue(normal.Contains(new Vector2Int(212, 312))); Assert.IsFalse(normal.Contains(new Vector2Int(213, 312)));
            RectInt wider = ScriptTargets.VicinityBounds(center, new RectInt(-800, 3400, 1600, 1200));
            Assert.AreEqual(new RectInt(175, 275, 51, 51), wider);
            // Moving the camera by an exact tile projection does not move the attachee-centred query.
            Assert.AreEqual(normal, ScriptTargets.VicinityBounds(center, new RectInt(0, 4300, 800, 600)));
        }

        [TestCase(Sfo.EveryItemInVicinity, false)]
        [TestCase(Sfo.AnyItemInVicinity, true)]
        [TestCase(Sfo.EveryContainerInVicinity, false)]
        [TestCase(Sfo.AnyContainerInVicinity, true)]
        public void RealVmAppliesAnyEveryToNewHostSetsAndEmptySetsAreFalse(Sfo focus, bool expected)
        {
            ObjectType type = focus == Sfo.EveryItemInVicinity || focus == Sfo.AnyItemInVicinity ? ObjectType.Food : ObjectType.Container;
            WorldObject center = Body("center", ObjectType.Wall), first = Body("first", type), second = Body("second", type);
            first.NameIndex = 7; second.NameIndex = 8;
            var condition = new ScriptCondition { Type = (int)Sct.ObjIsNamed, Action = Assign(1), Els = Assign(0) };
            condition.OpType[0] = (byte)focus; condition.OpType[1] = (byte)Svt.Number; condition.OpValue[1] = 7;
            var file = new ScriptFile(); file.Entries.Add(condition); var globals = new ScriptGlobals();
            var context = new ScriptContext { Attachee = center };
            new ScriptVm(TestServices.PartOf<ScriptHost>(_host), globals).Execute(file, context);
            Assert.AreEqual(expected ? 1 : 0, globals.GetVar(0));
            first.Off = second.Off = true;
            new ScriptVm(TestServices.PartOf<ScriptHost>(_host), globals).Execute(file, context);
            Assert.AreEqual(0, globals.GetVar(0));
        }

        private static ScriptAction Assign(int value)
        {
            var action = new ScriptAction { Type = (int)Sat.AssignNum };
            action.OpType[0] = (byte)Svt.GlVar; action.OpType[1] = (byte)Svt.Number; action.OpValue[1] = value;
            return action;
        }
    }
}
