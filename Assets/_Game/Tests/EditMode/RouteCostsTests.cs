using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class RouteCostsTests
    {
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private static readonly Vector2Int Origin = new Vector2Int(0, 0), Neighbor = new Vector2Int(0, 1);

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("route costs");
            _root.SetActive(false);
            _world = _root.AddServed<ArcanumSectorDemo>();
            _world.Map = new LoadedMap(null, new WorldState());
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private static FieldInfo Field(string name) =>
            typeof(ArcanumSectorDemo).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);

        private object LightField(string name)
            => typeof(WorldLight).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Field("_light").GetValue(_world));

        private WorldObject Body(ObjectType type)
        {
            var go = new GameObject(type.ToString());
            go.transform.SetParent(_root.transform, false);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = type;
            _world.World.Register(body);
            return body;
        }

        [TestCase(0, 0, 80)]
        [TestCase(0x02000000, 80, 80)]
        [TestCase(0x01000000, 80, 0)]
        public void SpottedTrapsDependOnWhoIsMoving(int flags, int pcCost, int npcCost)
        {
            WorldObject pc = Body(ObjectType.Pc), npc = Body(ObjectType.Npc), follower = Body(ObjectType.Npc);
            follower.IsFollower = true;
            WorldObject trap = Body(ObjectType.Trap);
            trap.ObjectFlags = (uint)flags;
            Assert.That(_world.RouteCostsFor(pc).HazardCost(Origin), Is.EqualTo(pcCost));
            Assert.That(_world.RouteCostsFor(follower).HazardCost(Origin), Is.EqualTo(pcCost));
            Assert.That(_world.RouteCostsFor(npc).HazardCost(Origin), Is.EqualTo(npcCost));
            trap.Off = true;
            Assert.That(_world.RouteCostsFor(pc).HazardCost(Origin), Is.Zero);
        }

        [Test]
        public void AnimatedFireAddsToTrapCostUntilResistanceReachesFortyFive()
        {
            WorldObject npc = Body(ObjectType.Npc);
            Body(ObjectType.Trap);
            WorldObject fire = Body(ObjectType.Scenery);
            fire.SceneryFlags = 0x10;
            fire.ArtId = 0x30000000;
            var frames = (Dictionary<uint, int>)typeof(Hazards).GetField("_framesOf", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(TestServices.PartOf<Hazards>(_world));
            frames[fire.ArtId] = 2;
            npc.Resistances = new[] { 0, 44 };
            Assert.That(_world.RouteCostsFor(npc).HazardCost(Origin), Is.EqualTo(160));
            npc.Resistances[1] = 45;
            Assert.That(_world.RouteCostsFor(npc).HazardCost(Origin), Is.EqualTo(80));
            npc.Resistances[1] = 44;
            frames[fire.ArtId] = 1;
            Assert.That(_world.RouteCostsFor(npc).HazardCost(Origin), Is.EqualTo(80));
            fire.SoundEffect = 1;
            Assert.That(_world.RouteCostsFor(npc).HazardCost(Origin), Is.EqualTo(160));
            fire.SceneryFlags |= 1;
            Assert.That(_world.RouteCostsFor(npc).HazardCost(Origin), Is.EqualTo(80));
        }

        [TestCase(60, 0, 0)]
        [TestCase(70, 40, -6)]
        public void UntrainedProwlerUsesTwoIlluminatedArtPixels(int secondMask, int brighterCost, int darkerCost)
        {
            // Sample two distinct non-transparent pixels of the same placed light, one tile apart.
            const uint Aid = 0x90100000;
            var colors = new ArtColor[256];
            colors[1] = new ArtColor(40, 40, 40);
            colors[2] = new ArtColor((byte)secondMask, (byte)secondMask, (byte)secondMask);
            var pixels = new byte[41 * 21];
            pixels[0] = 1;
            pixels[20 * 41 + 40] = 2;
            var frame = new ArtFrame(41, 21, 0, 0, 0, 0, pixels);
            var art = new ArtFile(1, 0, 0, 1, new[] { new ArtPalette(colors) }, new[] { new ArtRotation(new[] { frame }) });
            ((Dictionary<uint, ArtFile>)LightField("_lightArt")).Add(Aid, art);
            var handle = new SectorHandle { Sector = Origin };
            typeof(SectorHandle).GetField("Lights", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(handle, new List<SectorReader.SectorLight> { new SectorReader.SectorLight(0, 0, 0, 0, Aid, 255, 255, 255, 0, 0) });
            _world.Map.Sectors.Add(Origin, handle);
            ((Dictionary<int, Color32[,]>)LightField("_schemes")).Add(1, new Color32[24, 2]);

            var light = ((WorldLight)Field("_light").GetValue(_world)).Capture();
            Assert.That(light.Luminance(Origin), Is.EqualTo(39));
            Assert.That(light.Luminance(Neighbor), Is.EqualTo(secondMask - 1));
            Assert.That(light.Luminance(new Vector2Int(1, 0)), Is.Zero);
            WorldObject npc = Body(ObjectType.Npc);
            Assert.That(_world.RouteCostsFor(npc).PreferDarkness, Is.False);
            npc.CritterFlags |= 1;
            RouteCosts costs = _world.RouteCostsFor(npc);
            Assert.That(costs.PreferDarkness, Is.True);
            Assert.That(costs.LightCost(Origin, Neighbor), Is.EqualTo(brighterCost));
            Assert.That(costs.LightCost(Neighbor, Origin), Is.EqualTo(darkerCost));
            npc.Critter.Skills.SetBasicTraining(BasicSkill.Prowling, SkillTraining.Apprentice);
            Assert.That(_world.RouteCostsFor(npc).PreferDarkness, Is.False);
        }
    }
}
