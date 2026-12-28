using System;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Checks script queries against real character/world state without booting the game.
    /// Flag queries cover authored state; surrender AI, stealth and jilt-timer lifecycles remain separate gaps.</summary>
    public sealed class ScriptConditionHostTests
    {
        private GameObject _root;
        private ArcanumSectorDemo _world;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("script-condition-tests");
            _root.SetActive(false); // defer Awake and the game's injected boot dependencies
            _world = _root.AddServed<ArcanumSectorDemo>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_root) UnityEngine.Object.DestroyImmediate(_root);
        }

        private WorldObject Body(ObjectType type)
        {
            var go = new GameObject(type.ToString());
            go.transform.SetParent(_root.transform, false);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = type;
            return body;
        }

        private PlayerCharacter Player(bool isLocal = true)
        {
            WorldObject body = Body(ObjectType.Pc);
            var pc = new PlayerCharacter(body, CritterStats.Default(), isLocal);
            body.Critter = pc;
            return pc;
        }

        // Scripts 1997 (Virgil begins to fight) and 30252 (a blow of the Bangellian Scourge) adjust stat 19.
        [TestCase(true)]
        [TestCase(false)]
        public void AdjustingTheAlignmentWritesItsBaseWithinItsLimits(bool isPlayer)
        {
            PlayerCharacter hero = Player();
            WorldObject npc = Body(ObjectType.Npc);
            var authored = new int[28];
            authored[19] = 40;
            npc.StatBase = authored;
            hero.Story.Alignment = 40;
            WorldObject target = isPlayer ? hero.Body : npc;
            target.EnsureCritter().Effects.Add(new Effect
            {
                Modifiers = new[] { new EffectModifier { Attribute = "alignment", Value = 25 } },
            });
            ScriptHost scripts = TestServices.PartOf<ScriptHost>(_world);

            scripts.AdjustStat(target, 19, -200);
            Assert.That(SkillActions.BaseAlignment(target.Critter), Is.EqualTo(-160), "what an effect adds is not written down");
            Assert.That(scripts.GetStat(target, 19), Is.EqualTo(-135));
            scripts.AdjustStat(target, 19, -2000);
            Assert.That(SkillActions.BaseAlignment(target.Critter), Is.EqualTo(-1000));
            Assert.That(authored[19], Is.EqualTo(40), "the prototype's own values are not touched");
        }

        // Script 2034 (Virgil's killers) sends four NPCs against another NPC, with the player beside them.
        [Test]
        public void AnAttackGoesForTheOneTheScriptNames()
        {
            PlayerCharacter hero = Player();
            WorldObject killer = Body(ObjectType.Npc), victim = Body(ObjectType.Npc), onlooker = Body(ObjectType.Npc);

            TestServices.PartOf<ScriptHost>(_world).Attack(killer, victim);

            Assert.That(NpcCombatant.TryGet(killer, out NpcCombatant brain), Is.True);
            Assert.That(brain.CurrentTarget, Is.SameAs(victim));
            Assert.That(victim.CombatMemory, Is.Not.Null, "each has the other on its list of enemies");
            Assert.That(NpcCombatant.TryGet(victim, out _), Is.False, "no blow has fallen yet");
            Assert.That(NpcCombatant.TryGet(onlooker, out _), Is.False, "and nobody is called to help");
            Assert.That(NpcCombatant.TryGet(hero.Body, out _), Is.False);
        }

        [Test]
        public void AnAttackOrderedOnAPlayerOnlyEndsTheirHiding()
        {
            PlayerCharacter hero = Player();
            hero.Body.CritterFlags |= 0x1; // OCF_IS_CONCEALED
            WorldObject npc = Body(ObjectType.Npc);

            TestServices.PartOf<ScriptHost>(_world).Attack(hero.Body, npc);

            Assert.That(hero.Body.CritterFlags & 0x1, Is.Zero);
            Assert.That(npc.CombatMemory, Is.Null);
            Assert.That(NpcCombatant.TryGet(hero.Body, out _), Is.False);
        }

        [Test]
        public void LocationQueries_UseLiveCritterPositionAndGlobalOrigin()
        {
            _world.Map.Centre = new Vector2Int(2, 3);
            WorldObject npc = Body(ObjectType.Npc);
            npc.Tile = new Vector2Int(5, 6); // authored spawn remains after the critter moves
            npc.transform.position = Vector3.zero;

            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsAtTile(npc, 128, 192), Is.True);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsAtTile(npc, 133, 198), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsWithinRange(npc, 128, 192, 0), Is.True);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsWithinRange(npc, 128, 192, -1), Is.False);

            WorldObject scenery = Body(ObjectType.Scenery);
            scenery.Tile = new Vector2Int(5, 6);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsAtTile(scenery, 133, 198), Is.True, "static objects use their authored tile");
        }

        [Test]
        public void StoryQueries_ReadTheResolvedPlayersStory_AndObserveRemovals()
        {
            PlayerCharacter pc = Player(), other = Player(false);
            pc.Story.AddBlessing(51, 100);
            pc.Story.AddCurse(52, 200);
            pc.Story.AddReputation(53);
            other.Story.AddBlessing(61, 300);
            other.Story.AddCurse(62, 400);
            other.Story.AddReputation(63);

            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasBlessing(pc.Body, 51), Is.True);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasCurse(pc.Body, 52), Is.True);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasReputation(pc.Body, 53), Is.True);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasBlessing(other.Body, 51), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasCurse(other.Body, 52), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasReputation(other.Body, 53), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasBlessing(other.Body, 61), Is.True);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasCurse(other.Body, 62), Is.True);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasReputation(other.Body, 63), Is.True);

            pc.Story.RemoveBlessing(51);
            pc.Story.RemoveCurse(52);
            pc.Story.RemoveReputation(53);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasBlessing(pc.Body, 51), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasCurse(pc.Body, 52), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasReputation(pc.Body, 53), Is.False);
        }

        [Test]
        public void StoryQueries_RejectNonPlayerObjects_EvenWhenAPlayerModelIsAttached()
        {
            PlayerCharacter pc = Player();
            pc.Story.AddBlessing(51, 100);
            pc.Story.AddCurse(51, 100);
            pc.Story.AddReputation(51);
            pc.Body.Type = ObjectType.Npc;

            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasBlessing(pc.Body, 51), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasCurse(pc.Body, 51), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasReputation(pc.Body, 51), Is.False);
            WorldObject missingPlayerModel = Body(ObjectType.Pc);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasBlessing(missingPlayerModel, 51), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasCurse(missingPlayerModel, 51), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasReputation(missingPlayerModel, 51), Is.False);
        }

        [Test]
        public void RumorQuelled_ReadsGlobalState_WithoutAPlayer()
        {
            Assert.That(TestServices.PartOf<ScriptHost>(_world).RumorQuelled(73), Is.False);
            var state = new GameState();
            typeof(ScriptHost).GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(TestServices.PartOf<ScriptHost>(_world), state);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).RumorQuelled(73), Is.False);
            state.SetRumorQuelled(73);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).RumorQuelled(73), Is.True);
            Assert.That(TestServices.PartOf<ScriptHost>(_world).RumorQuelled(74), Is.False);
        }

        [TestCase(ObjectType.Npc, 0x08, true, false)]
        [TestCase(ObjectType.Npc, 0x20, false, true)]
        [TestCase(ObjectType.Npc, 0x28, true, true)]
        [TestCase(ObjectType.Npc, 0x10, false, false)]
        [TestCase(ObjectType.Pc, 0x28, false, false)]
        [TestCase(ObjectType.Scenery, 0x28, false, false)]
        public void FollowerStateQueries_UseNpcFlagsAndRequireAnNpc(ObjectType type, int flags, bool waiting, bool jilted)
        {
            WorldObject body = Body(type);
            body.NpcFlags = flags;
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsWaitingForLeader(body), Is.EqualTo(waiting));
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsJilted(body), Is.EqualTo(jilted));
        }

        [TestCase(ObjectType.Npc, 0x4000, true)]
        [TestCase(ObjectType.Npc, 0x4001, true)]
        [TestCase(ObjectType.Npc, 0x4010, false)]
        [TestCase(ObjectType.Npc, 0x10, false)]
        [TestCase(ObjectType.Npc, 0, false)]
        [TestCase(ObjectType.Pc, 0x4000, false)]
        [TestCase(ObjectType.Scenery, 0x4000, false)]
        public void SurrenderQuery_RequiresNpcSurrender_AndFleeingTakesPrecedence(ObjectType type, int flags, bool expected)
        {
            WorldObject body = Body(type);
            body.CritterFlags = flags;
            Assert.That(TestServices.PartOf<ScriptHost>(_world).HasSurrendered(body), Is.EqualTo(expected));
        }

        [TestCase(ObjectType.Pc, 0x1, true)]
        [TestCase(ObjectType.Npc, 0x1, true)]
        [TestCase(ObjectType.Npc, 0x11, true)]
        [TestCase(ObjectType.Npc, 0x10, false)]
        [TestCase(ObjectType.Pc, 0, false)]
        [TestCase(ObjectType.Scenery, 0x1, false)]
        public void ProwlingQuery_ReadsConcealmentOnlyForCritters(ObjectType type, int flags, bool expected)
        {
            WorldObject body = Body(type);
            body.CritterFlags = flags;
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsProwling(body), Is.EqualTo(expected));
        }

        [TestCase(ObjectType.Weapon)]
        [TestCase(ObjectType.Ammo)]
        [TestCase(ObjectType.Armor)]
        [TestCase(ObjectType.Gold)]
        [TestCase(ObjectType.Food)]
        [TestCase(ObjectType.Scroll)]
        [TestCase(ObjectType.Key)]
        [TestCase(ObjectType.KeyRing)]
        [TestCase(ObjectType.Written)]
        [TestCase(ObjectType.Generic)]
        public void IdentificationQuery_UsesComplexityAndTheIdentifiedFlag_ForEveryItemType(ObjectType type)
        {
            WorldObject item = Body(type);
            item.ItemComplexity = 25;
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsIdentified(item), Is.False, "positive magick complexity needs identification");
            item.ItemFlags = 0x2;
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsIdentified(item), Is.False, "an unrelated item flag cannot identify it");
            item.ItemFlags = 0x1;
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsIdentified(item), Is.True);
            item.ItemFlags = 0;
            item.ItemComplexity = 0;
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsIdentified(item), Is.True, "mundane items do not need identification");
            item.ItemComplexity = -25;
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsIdentified(item), Is.True, "technological items do not need identification");
        }

        [TestCase(ObjectType.Projectile)]
        [TestCase(ObjectType.Container)]
        [TestCase(ObjectType.Pc)]
        [TestCase(ObjectType.Npc)]
        public void IdentificationQuery_RejectsNonItems(ObjectType type)
        {
            WorldObject body = Body(type);
            body.ItemFlags = 0x1;
            body.ItemComplexity = 0;
            Assert.That(TestServices.PartOf<ScriptHost>(_world).IsIdentified(body), Is.False);
        }

        [TestCase(Sap.Examine, nameof(WorldObject.ExamineScriptNum))]
        [TestCase(Sap.Use, nameof(WorldObject.UseScriptNum))]
        [TestCase(Sap.Dialog, nameof(WorldObject.DialogNum))]
        [TestCase(Sap.FirstHeartbeat, nameof(WorldObject.FirstHeartbeatScriptNum))]
        [TestCase(Sap.Dying, nameof(WorldObject.DyingScriptNum))]
        [TestCase(Sap.EnterCombat, nameof(WorldObject.EnterCombatScriptNum))]
        [TestCase(Sap.BuyObject, nameof(WorldObject.BuyObjectScriptNum))]
        [TestCase(Sap.Heartbeat, nameof(WorldObject.HeartbeatScriptNum))]
        [TestCase(Sap.WillKos, nameof(WorldObject.WillKosScriptNum))]
        [TestCase(Sap.NewSector, nameof(WorldObject.NewSectorScriptNum))]
        [TestCase(Sap.DialogOverride, nameof(WorldObject.DialogOverrideNum))]
        public void ScriptReassignment_UsesTheCorrectStoredSlot_AndRetainsLocalState(Sap sap, string fieldName)
        {
            // This verifies assignment/lookup only, not event firing for any additional attachment points.
            WorldObject body = Body(ObjectType.Npc);
            FieldInfo field = typeof(WorldObject).GetField(fieldName);
            field.SetValue(body, 1324);
            Assert.That(body.ScriptNumber(sap), Is.EqualTo(1324), "lookup must read the authored field");
            WorldObject.ScriptSlotState state = body.ScriptSlot((int)sap);
            state.Flags = 0x80000001;
            state.Counters = 0xFF030201;
            Sap otherSap = sap == Sap.Use ? Sap.Examine : Sap.Use;
            body.SetScriptNumber(otherSap, 777);

            body.SetScriptNumber(sap, 2787);
            Assert.That(field.GetValue(body), Is.EqualTo(2787), "assignment must update the existing backing field");
            Assert.That(body.ScriptNumber(sap), Is.EqualTo(2787));
            Assert.That(body.ScriptNumber(otherSap), Is.EqualTo(777), "other attachments retain their scripts");
            Assert.That(body.ScriptSlot((int)sap), Is.SameAs(state));
            Assert.That(state.Flags, Is.EqualTo(0x80000001u));
            Assert.That(state.Counters, Is.EqualTo(0xFF030201u));

            body.SetScriptNumber(sap, 0);
            Assert.That(field.GetValue(body), Is.Zero);
            Assert.That(body.ScriptSlot((int)sap), Is.SameAs(state));
            Assert.That(state.Flags, Is.EqualTo(0x80000001u), "removing a script does not clear its saved flags");
            Assert.That(state.Counters, Is.EqualTo(0xFF030201u));
        }

        [Test]
        public void ObjectStateQueries_RejectNullForeignAndDestroyedObjects()
        {
            WorldObject destroyed = Body(ObjectType.Npc);
            destroyed.NpcFlags = 0x28;
            destroyed.CritterFlags = 0x4001;
            UnityEngine.Object.DestroyImmediate(destroyed.gameObject);
            Func<object, bool>[] queries =
            {
                o => TestServices.PartOf<ScriptHost>(_world).HasBlessing(o, 51), o => TestServices.PartOf<ScriptHost>(_world).HasCurse(o, 51), o => TestServices.PartOf<ScriptHost>(_world).HasReputation(o, 51),
                TestServices.PartOf<ScriptHost>(_world).IsWaitingForLeader, TestServices.PartOf<ScriptHost>(_world).IsJilted, TestServices.PartOf<ScriptHost>(_world).HasSurrendered, TestServices.PartOf<ScriptHost>(_world).IsProwling, TestServices.PartOf<ScriptHost>(_world).IsIdentified,
            };
            foreach (Func<object, bool> query in queries)
            {
                Assert.That(query(null), Is.False);
                Assert.That(query(new object()), Is.False);
                Assert.That(query(destroyed), Is.False);
            }
        }
    }
}
