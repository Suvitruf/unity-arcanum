using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the kill-on-sight port (ai.c <c>ai_check_kos</c> + <c>critter_faction_same</c>) and
    /// the <c>rules/ai_params.mes</c> row parsing (<c>AiParamsTable</c>).</summary>
    public class AiKosTests
    {
        private static MesFile Mes(params (int key, string text)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach ((int key, string text) in entries) list.Add(new KeyValuePair<int, string>(key, text));
            return new MesFile(list);
        }

        private static WorldObject Npc(GameObject parent, string name, int faction = 0, int npcFlags = 0,
            int alignment = 0, int aiPacket = 0)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            var wo = go.AddComponent<WorldObject>();
            wo.Type = Formats.Objects.ObjectType.Npc;
            wo.Faction = faction;
            wo.NpcFlags = npcFlags;
            wo.AiPacket = aiPacket;
            var stats = new int[20];
            stats[19] = alignment; // STAT_ALIGNMENT
            wo.StatBase = stats;
            return wo;
        }

        private static ArcanumSectorDemo World(GameObject root, AiParamsTable table = null)
        {
            var world = root.AddComponent<ArcanumSectorDemo>();
            if (table != null)
                typeof(ArcanumSectorDemo).GetField("_aiParams", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(world, table);
            return world;
        }

        [Test]
        public void AiParams_RowsParse_AndMissingPacketsDefault()
        {
            var table = AiParamsTable.Read(Mes((0, "0 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16"),
                                               (2, "30 3 2 20 15 40 400 400 2 5 25 2001 0 20 20 1 1")));
            Assert.AreEqual(10, table.For(0).KosReactionBelow);   // field_28 = index 10
            Assert.AreEqual(11, table.For(0).KosAlignmentDiff);   // field_2C = index 11
            Assert.AreEqual(25, table.For(2).KosReactionBelow);
            Assert.AreEqual(0, table.For(1).KosReactionBelow);    // gap row → zero default
            Assert.AreEqual(0, table.For(99).KosAlignmentDiff);   // out of range → zero default
        }

        [Test]
        public void OnfKos_AttacksOutsideFaction_ButNotItsOwn()
        {
            var root = new GameObject("world");
            ArcanumSectorDemo world = World(root);
            WorldObject wolf = Npc(root, "wolf", faction: 0, npcFlags: AiKos.OnfKos);
            WorldObject stranger = Npc(root, "stranger", faction: 3);
            WorldObject packmate = Npc(root, "packmate", faction: 5);
            wolf.Faction = 5;

            Assert.AreEqual(KosReason.Faction, AiKos.Check(wolf, stranger, world));
            Assert.AreEqual(KosReason.No, AiKos.Check(wolf, packmate, world)); // same faction → not prey
            wolf.NpcFlags |= AiKos.OnfKosOverride;                             // override suppresses the flag
            Assert.AreEqual(KosReason.No, AiKos.Check(wolf, stranger, world));
            Object.DestroyImmediate(root);
        }

        [Test]
        public void AlignmentGulf_TriggersOnlyWhenAuthored()
        {
            var table = AiParamsTable.Read(Mes((1, "0 0 0 0 0 0 0 0 0 0 0 500 0 0 0 0 0"))); // diff ≥ 500 attacks
            var root = new GameObject("world");
            ArcanumSectorDemo world = World(root, table);
            WorldObject paladin = Npc(root, "paladin", alignment: 800, aiPacket: 1);
            WorldObject butcher = Npc(root, "butcher", alignment: -800);
            WorldObject neighbour = Npc(root, "neighbour", alignment: 700);

            Assert.AreEqual(KosReason.Alignment, AiKos.Check(paladin, butcher, world));
            Assert.AreEqual(KosReason.No, AiKos.Check(paladin, neighbour, world));
            // Packet 0 (zero thresholds) must never fire by alignment — the default-row guard.
            WorldObject zealot = Npc(root, "zealot", alignment: 800, aiPacket: 0);
            Assert.AreEqual(KosReason.No, AiKos.Check(zealot, butcher, world));
            Object.DestroyImmediate(root);
        }

        [Test]
        public void FollowersAndCorpses_NeverAggro()
        {
            var root = new GameObject("world");
            ArcanumSectorDemo world = World(root);
            WorldObject wolf = Npc(root, "wolf", npcFlags: AiKos.OnfKos);
            WorldObject victim = Npc(root, "victim", faction: 3);

            wolf.IsFollower = true;
            Assert.AreEqual(KosReason.No, AiKos.Check(wolf, victim, world));
            wolf.IsFollower = false;
            victim.IsDead = true;
            Assert.AreEqual(KosReason.No, AiKos.Check(wolf, victim, world));
            Object.DestroyImmediate(root);
        }

        [Test]
        public void FactionSame_PartyAndFactionRules()
        {
            var root = new GameObject("world");
            ArcanumSectorDemo world = World(root);
            WorldObject a = Npc(root, "a", faction: 7);
            WorldObject b = Npc(root, "b", faction: 7);
            WorldObject c = Npc(root, "c", faction: 0);
            WorldObject d = Npc(root, "d", faction: 0);

            Assert.IsTrue(AiKos.FactionSame(a, b, world));   // same nonzero faction
            Assert.IsFalse(AiKos.FactionSame(c, d, world));  // faction 0 is "none", never matches
            c.IsFollower = true; d.IsFollower = true;
            Assert.IsTrue(AiKos.FactionSame(c, d, world));   // both in the party
            Object.DestroyImmediate(root);
        }
    }
}
