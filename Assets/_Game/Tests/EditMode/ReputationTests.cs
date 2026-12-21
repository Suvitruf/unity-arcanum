using System.Collections.Generic;
using NUnit.Framework;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the reputation port (reputation.c): the gamerep.mes parse
    /// (<c>reputation_parse</c> — 3 member factions + up to 5 {adj, origin, faction} effects), the
    /// reaction adjustment (<c>reputation_reaction_adj</c>) and faction membership
    /// (<c>reputation_check_faction</c>).</summary>
    public class ReputationTests
    {
        private static MesFile Mes(params (int key, string text)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach ((int key, string text) in entries) list.Add(new KeyValuePair<int, string>(key, text));
            return new MesFile(list);
        }

        [TearDown]
        public void TearDown() => ReputationRules.Table = null; // don't leak the static into other tests

        [Test]
        public void Parse_FactionsAndEffects()
        {
            // Real shipped shapes: 1002 = Clan Maug membership-less entry with a rival-gang penalty.
            var table = ReputationTable.Read(Mes(
                (1001, "11 0 0, +15 0 11"),
                (1002, "0 0 0, +10 0 12, -100 0 13")));

            ReputationInfo maug = table.Get(1002);
            Assert.AreEqual(2, maug.Effects.Count);
            Assert.AreEqual(10, maug.Effects[0].ReactionAdj);
            Assert.AreEqual(12, maug.Effects[0].Faction);
            Assert.AreEqual(-100, maug.Effects[1].ReactionAdj); // the '+'/'-' signs parse
            Assert.AreEqual(11, table.Get(1001).Factions[0]);   // member faction
            Assert.IsNull(table.Get(1999));                     // absent key
        }

        [Test]
        public void ReactionAdj_FiltersByOriginAndFaction()
        {
            ReputationRules.Table = ReputationTable.Read(Mes(
                (1002, "0 0 0, +10 0 12, -100 0 13"),   // faction-filtered effects
                (1005, "0 0 0, +5 0 0, +10 6 0")));     // any-faction +5, origin-6 +10

            var story = new CharacterStory();
            story.AddReputation(1002);
            story.AddReputation(1005);

            var root = new GameObject("npcs");
            WorldObject friend = Npc(root, faction: 12, origin: 0);
            WorldObject rival = Npc(root, faction: 13, origin: 0);
            WorldObject local = Npc(root, faction: 0, origin: 6);

            Assert.AreEqual(10 + 5, ReputationRules.ReactionAdj(story, friend));   // faction 12 + the any-effect
            Assert.AreEqual(-100 + 5, ReputationRules.ReactionAdj(story, rival));  // the rival-gang penalty
            Assert.AreEqual(5 + 10, ReputationRules.ReactionAdj(story, local));    // any + origin-6
            Object.DestroyImmediate(root);
        }

        [Test]
        public void InFaction_MembershipFromReputations()
        {
            ReputationRules.Table = ReputationTable.Read(Mes((1001, "11 0 0, +15 0 11")));
            var story = new CharacterStory();
            Assert.IsFalse(ReputationRules.InFaction(story, 11)); // not yet a member
            story.AddReputation(1001);
            Assert.IsTrue(ReputationRules.InFaction(story, 11));
            Assert.IsFalse(ReputationRules.InFaction(story, 0));  // faction 0 is "none", never matches
        }

        [Test]
        public void PickGreeting_NeedsAMatchingEffectThatAgreesWithTheMood()
        {
            var table = ReputationTable.Read(Mes(
                (1001, "0 0 0, +15 0 11"),              // liked by faction 11
                (1002, "0 0 0, +10 0 12, -100 0 13"),   // liked by 12, hated by 13
                (1003, "0 0 0, 0 0 0")));               // a zero effect never qualifies
            var reps = new[] { 1001, 1002, 1003 };
            var rng = new System.Random(1);

            // A friendly NPC of faction 11 brings up the reputation it likes — the NUMBER, as retail does.
            Assert.AreEqual(1001, ReputationRules.PickGreeting(table, reps, 0, 11, 80, rng));
            // The same NPC in a bad mood has only positive effects to go on: nothing.
            Assert.AreEqual(0, ReputationRules.PickGreeting(table, reps, 0, 11, 20, rng));
            // A hostile rival brings up the one it hates.
            Assert.AreEqual(1002, ReputationRules.PickGreeting(table, reps, 0, 13, 10, rng));
            // Neutral (41–60) never greets by reputation.
            Assert.AreEqual(0, ReputationRules.PickGreeting(table, reps, 0, 11, 50, rng));
            Assert.AreEqual(0, ReputationRules.PickGreeting(table, reps, 0, 13, 60, rng));
            // An unrelated faction matches nothing.
            Assert.AreEqual(0, ReputationRules.PickGreeting(table, reps, 0, 99, 90, rng));
        }

        [Test]
        public void GreetingTable_IsNpcGenderThenPcGender()
        {
            Assert.AreEqual("mes/game_rp_npc_m2f.mes", ReputationRules.GreetingTable(true, false));
            Assert.AreEqual("mes/game_rp_npc_f2m.mes", ReputationRules.GreetingTable(false, true));
        }

        [Test]
        public void EffectiveReaction_HasNoBounds_OverAHundredOrUnderZero()
        {
            ReputationRules.Table = ReputationTable.Read(Mes((1002, "0 0 0, -100 0 13"), (1010, "0 0 0, +90 0 0")));
            var story = new CharacterStory();
            story.AddReputation(1002);
            story.AddReputation(1010);

            var root = new GameObject("npcs");
            var rival = new NpcCharacter(Npc(root, faction: 13, origin: 0), CritterStats.Default(), 0) { Reaction = 50 };
            var fan = new NpcCharacter(Npc(root, faction: 2, origin: 0), CritterStats.Default(), 0) { Reaction = 50 };

            Assert.AreEqual(50 - 100 + 90, ReputationRules.StoredWithReputations(rival, story)); // 40 — both apply
            Assert.AreEqual(140, ReputationRules.StoredWithReputations(fan, story));             // "love": no cap (reaction.c:205)
            rival.Reaction = -30;
            Assert.AreEqual(-30 - 100 + 90, ReputationRules.StoredWithReputations(rival, story)); // nor a floor
            Object.DestroyImmediate(root);
        }

        [Test]
        public void EffectiveReaction_IsReactionGet_RaceLooksClothesAndGrudges()
        {
            // reaction_get = sub_4C0D00 (retail 0x4C0D00): stored + race table + the PC's Beauty modifier +
            // reputations, then the PC's `reaction` effects; 0 for a PC on the NPC's enemy list.
            ReputationRules.Table = null;
            var root = new GameObject("people");
            var townsman = new NpcCharacter(Npc(root, faction: 0, origin: 0), CritterStats.Default(), 0) { Reaction = 50 };
            townsman.Body.StatBase = new int[28]; // race 0: a human
            var elf = new NpcCharacter(Npc(root, faction: 0, origin: 0), CritterStats.Default(), 0) { Reaction = 50 };
            elf.Body.StatBase = new int[28];
            elf.Body.StatBase[27] = 2;

            var pcBody = new GameObject("pc").AddComponent<WorldObject>();
            pcBody.transform.SetParent(root.transform, false);
            pcBody.Type = Formats.Objects.ObjectType.Pc;
            pcBody.Oid = "PC";
            var pc = new PlayerCharacter(pcBody, CritterStats.Default());
            pc.Stats.SetBase(Stat.Beauty, 8);

            // A human of Beauty 8 with a human: 50 + 0 − 7.
            Assert.AreEqual(43, ReputationRules.EffectiveReaction(townsman, pc));
            // A dwarf of the same looks with an elf: 50 − 20 − 7.
            pc.Race = Race.Dwarf;
            Assert.AreEqual(23, ReputationRules.EffectiveReaction(elf, pc));
            // A half-orc of Beauty 6 with a human: 50 − 5 − 18.
            pc.Race = Race.HalfOrc;
            pc.Stats.SetBase(Stat.Beauty, 6);
            Assert.AreEqual(27, ReputationRules.EffectiveReaction(townsman, pc));

            // An aloof NPC takes no notice of race or looks.
            townsman.Body.NpcFlags |= 0x20000;
            Assert.AreEqual(50, ReputationRules.EffectiveReaction(townsman, pc));
            townsman.Body.NpcFlags &= ~0x20000;

            // The AI's reading: race and looks together count for no less than −49.
            pc.Race = Race.Elf;
            pc.Stats.SetBase(Stat.Beauty, 1);
            var orc = new NpcCharacter(Npc(root, faction: 0, origin: 0), CritterStats.Default(), 0) { Reaction = 50 };
            orc.Body.StatBase = new int[28];
            orc.Body.StatBase[27] = 10;
            Assert.AreEqual(50 - 40 - 65, ReputationRules.EffectiveReaction(orc, pc));
            Assert.AreEqual(1, ReputationRules.EffectiveReaction(orc, pc, forAi: true));

            // The PC's own `reaction` effects — Nice Clothes is +20 with everyone (retail passes the PC, 0x4C0D89).
            pc.Race = Race.Human;
            pc.Stats.SetBase(Stat.Beauty, 8);
            pc.Effects.Add(new Effect
            {
                Name = "Nice Clothes",
                Cause = EffectCause.Item,
                Modifiers = new[] { new EffectModifier { Attribute = "reaction", Operation = EffectOperation.Add, Value = 20 } },
            });
            Assert.AreEqual(63, ReputationRules.EffectiveReaction(townsman, pc));

            // On the NPC's enemy list the PC reads as hated, whatever is stored.
            townsman.Body.CombatMemory = new Arcanum.Runtime.Saves.NpcCombatMemory { Enemies = new List<string> { "PC" } };
            Assert.AreEqual(0, ReputationRules.EffectiveReaction(townsman, pc));
            Object.DestroyImmediate(root);
        }

        private static WorldObject Npc(GameObject parent, int faction, int origin)
        {
            var go = new GameObject($"npc_f{faction}_o{origin}");
            go.transform.SetParent(parent.transform, false);
            var wo = go.AddComponent<WorldObject>();
            wo.Type = Formats.Objects.ObjectType.Npc;
            wo.Faction = faction;
            wo.Origin = origin;
            return wo;
        }
    }
}
