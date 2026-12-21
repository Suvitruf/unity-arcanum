using NUnit.Framework;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the turn-based scheduler: only the current actor may spend, spending drains the
    /// pool, and a NON-current combatant leaving mid-fight must NOT refill the acting combatant's points
    /// (the "infinite AP" bug — panicked witnesses calming down handed enemies fresh pools).</summary>
    public class CombatManagerTests
    {
        private const string ModePrefKey = "combat.turnbased";
        private bool _hadModePreference;
        private int _modePreference;

        [SetUp]
        public void SetUp()
        {
            _hadModePreference = PlayerPrefs.HasKey(ModePrefKey);
            _modePreference = PlayerPrefs.GetInt(ModePrefKey);
            PlayerPrefs.SetInt(ModePrefKey, 0); // exercise the real-time → turn-based setup path deterministically
        }

        private static Critter Actor(string name, bool player = false)
        {
            var go = new GameObject(name);
            var wo = go.AddComponent<WorldObject>();
            wo.Type = player ? Formats.Objects.ObjectType.Pc : Formats.Objects.ObjectType.Npc;
            return player ? (Critter)new PlayerCharacter(wo, CritterStats.Default()) : new NpcCharacter(wo, CritterStats.Default(), 0);
        }

        // The manager restores the last-used mode from PlayerPrefs — force turn-based explicitly so the
        // tests don't depend on ambient editor state.
        private static void EnsureTurnBased(CombatManager cm)
        {
            if (cm.Mode != CombatMode.TurnBased) cm.ToggleMode();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
                if (go.name.StartsWith("cm_test_")) Object.DestroyImmediate(go);
            if (_hadModePreference) PlayerPrefs.SetInt(ModePrefKey, _modePreference);
            else PlayerPrefs.DeleteKey(ModePrefKey);
        }

        [Test]
        public void FightStartingInTurnBased_InitializesTheRound()
        {
            // The mode persists as a preference, so a fight can BEGIN turn-based without a Tab press —
            // the first joiners must get an initialized round (player first, full pool), not stale AP.
            PlayerPrefs.SetInt(ModePrefKey, 1);
            var cm = new CombatManager();
            EnsureTurnBased(cm); // persisted turn-based mode, empty order → nothing refilled yet
            Critter p = Actor("cm_test_p", player: true), a = Actor("cm_test_a");
            cm.Join(p);
            cm.Join(a);
            Assert.IsFalse(cm.TurnBasedActive);
            cm.EnterPlayerMode(p);

            Assert.IsTrue(cm.CombatActive);
            Assert.AreSame(p, cm.Current, "the player opens the fight");
            Assert.IsTrue(cm.ActionPoints >= 5, $"the opening turn starts with a fresh pool (was {cm.ActionPoints})");
        }

        [Test]
        public void SurpriseAttackOpensOutsideTheRosterAndCannotResetAnActiveTurn()
        {
            var combat = new CombatManager();
            Critter pc = Actor("cm_test_p", player: true), npc = Actor("cm_test_npc");
            EnsureTurnBased(combat);
            combat.EnterPlayerMode(pc, npc);
            Assert.AreSame(npc, combat.Current);
            Assert.IsTrue(combat.TrySpend(npc, 1));
            combat.EnterPlayerMode(pc);
            Assert.AreSame(npc, combat.Current);
            Assert.AreEqual(CombatManager.TurnAp(npc) - 1, combat.ActionPoints);
            combat.EndTurn();
            Assert.AreSame(pc, combat.Current);
        }

        [Test]
        public void SleepingAndProneActorsRemainActiveButCannotAttack()
        {
            Critter actor = Actor("cm_test_actor");
            actor.Body.CritterFlags |= 0x1000;
            Assert.IsTrue(CombatStats.IsActive(actor));
            Assert.IsFalse(CombatStats.CanAttack(actor));
            actor.Body.CritterFlags &= ~0x1000;
            actor.Status.ProneTime = 2;
            Assert.IsTrue(CombatStats.IsActive(actor));
            Assert.IsFalse(CombatStats.CanAttack(actor));
            actor.Body.CritterFlags |= 0x20;
            Assert.IsFalse(CombatStats.IsActive(actor));
        }

        [Test]
        public void ConsecutiveNpcGoalsWithoutAnApDebitYieldTheTurn()
        {
            var combat = new CombatManager();
            Critter pc = Actor("cm_test_p", player: true), npc = Actor("cm_test_npc");
            combat.Join(pc);
            combat.Join(npc);
            EnsureTurnBased(combat);
            combat.EnterPlayerMode(pc);
            combat.EndTurn();
            Assert.AreSame(npc, combat.Current);
            Assert.IsFalse(combat.CompleteNpcGoal(npc));
            Assert.IsTrue(combat.TrySpend(npc, 1));
            Assert.IsFalse(combat.CompleteNpcGoal(npc));
            int remainder = combat.Ap(npc);
            int spent = 0;
            combat.PointsSpent += (_, cost) => spent += cost;
            Assert.IsTrue(combat.CompleteNpcGoal(npc));
            Assert.AreEqual(remainder, spent);
            Assert.AreSame(pc, combat.Current);
        }

        [Test]
        public void OnlyTheCurrentActorMaySpend()
        {
            var cm = new CombatManager();
            Critter p = Actor("cm_test_p", player: true), a = Actor("cm_test_a");
            cm.Join(p);
            cm.Join(a);
            EnsureTurnBased(cm);
            cm.EnterPlayerMode(p);

            Assert.AreSame(p, cm.Current);
            Assert.IsTrue(cm.TrySpend(p, 2), "the current actor spends");
            Assert.IsFalse(cm.TrySpend(a, 1), "a non-current actor may NOT spend");
            Assert.AreEqual(0, cm.Ap(a), "a non-current actor has no points");
        }

        [Test]
        public void Spending_DrainsThePool_AndEndTurnRefills()
        {
            var cm = new CombatManager();
            Critter p = Actor("cm_test_p", player: true), a = Actor("cm_test_a");
            cm.Join(p);
            cm.Join(a);
            EnsureTurnBased(cm);
            cm.EnterPlayerMode(p);

            int start = cm.ActionPoints;
            cm.TrySpend(p, 3);
            Assert.AreEqual(start - 3, cm.ActionPoints);
            cm.EndTurn();
            Assert.AreSame(a, cm.Current);
            Assert.IsTrue(cm.ActionPoints >= 5, "the new actor starts with a fresh pool");
        }

        [Test]
        public void AskingSetsTheRequiredPoints_SpendingKeepsThem_ANewSubturnClearsThem()
        {
            var cm = new CombatManager();
            Critter p = Actor("cm_test_p", player: true), a = Actor("cm_test_a");
            cm.Join(p);
            cm.Join(a);
            EnsureTurnBased(cm);
            cm.EnterPlayerMode(p);

            int start = cm.ActionPoints;
            Assert.AreEqual(0, cm.RequiredActionPoints, "a subturn begins by asking about nothing");
            Assert.IsTrue(cm.CanSpend(p, 3));
            Assert.AreEqual(3, cm.RequiredActionPoints, "combat_check_action_points keeps what was asked");
            Assert.AreEqual(start, cm.ActionPoints, "asking spends nothing");
            cm.CanSpend(a, 1);
            Assert.AreEqual(3, cm.RequiredActionPoints, "one whose turn it is not does not change the question");
            Assert.IsTrue(cm.TrySpend(p, 2));
            Assert.AreEqual(3, cm.RequiredActionPoints, "combat_consume_action_points does not change the question");
            cm.CanSpend(p, start + 40);
            Assert.AreEqual(start + 40, cm.RequiredActionPoints, "a cost the pool does not cover is kept too: the bar shows it in red");
            cm.EndTurn();
            Assert.AreSame(a, cm.Current);
            Assert.AreEqual(0, cm.RequiredActionPoints);
        }

        [Test]
        public void BystanderLeaving_DoesNotRefillTheActingCombatant()
        {
            var cm = new CombatManager();
            Critter p = Actor("cm_test_p", player: true), enemy = Actor("cm_test_a"), civ = Actor("cm_test_c");
            cm.Join(p);
            cm.Join(enemy);
            cm.Join(civ);
            EnsureTurnBased(cm);
            cm.EnterPlayerMode(p);
            cm.EndTurn(); // now the enemy acts

            Assert.AreSame(enemy, cm.Current);
            cm.TrySpend(enemy, 4);
            int remaining = cm.ActionPoints;

            cm.Leave(civ); // a panicked witness calms down mid-turn
            Assert.AreSame(enemy, cm.Current, "the acting combatant keeps the turn");
            Assert.AreEqual(remaining, cm.ActionPoints, "…and keeps its SPENT pool (the infinite-AP bug)");
        }

        [Test]
        public void CurrentActorLeaving_HandsAFreshPoolToTheNext()
        {
            var cm = new CombatManager();
            Critter p = Actor("cm_test_p", player: true), a = Actor("cm_test_a"), b = Actor("cm_test_b");
            cm.Join(p);
            cm.Join(a);
            cm.Join(b);
            EnsureTurnBased(cm);
            cm.EnterPlayerMode(p);
            cm.EndTurn(); // a's turn
            cm.TrySpend(a, 5);

            cm.Leave(a); // the current actor dies
            Assert.AreSame(b, cm.Current, "the cursor lands on the next combatant");
            Assert.IsTrue(cm.ActionPoints >= 5, "…who starts with a fresh pool");
        }

        [Test]
        public void SpellStun_ConsumesThreeCyclesOnlyOnAffectedActorsTurnAndSkipsRecoveryTurn()
        {
            var cm = new CombatManager();
            Critter player = Actor("cm_test_p", player: true), target = Actor("cm_test_a");
            cm.Join(player);
            cm.Join(target);
            EnsureTurnBased(cm);
            cm.EnterPlayerMode(player);
            target.Status.ApplyStunCycles(6, 0.5f);
            target.Body.CritterFlags |= 0x20;
            target.Status.Tick(100f); // ordinary controller ticks must not run the spell's cycle clock
            Assert.AreEqual(6, target.Status.StunCycles);
            cm.EndTurn();
            Assert.AreSame(player, cm.Current);
            Assert.AreEqual(3, target.Status.StunCycles);
            cm.EndTurn();
            Assert.AreEqual(0, target.Status.StunCycles);
            Assert.AreEqual(0, target.Body.CritterFlags & 0x20);
            Assert.AreSame(player, cm.Current); // final recovery still consumes the skipped turn
            cm.EndTurn();
            Assert.AreSame(target, cm.Current);
            Assert.Greater(cm.ActionPoints, 0);
        }

        [Test]
        public void ToggleWhileArmedStartsWithNonPartyThenPcAndFollowersInStableOrder()
        {
            var cm = new CombatManager();
            Critter pc = Actor("cm_test_pc", true), follower = Actor("cm_test_f"), slow = Actor("cm_test_a"), fast = Actor("cm_test_b");
            follower.Body.IsFollower = true;
            slow.Stats.SetBase(Stat.Dexterity, 3);
            fast.Stats.SetBase(Stat.Dexterity, 17);
            cm.EnterPlayerMode(pc);
            cm.Join(pc); cm.Join(slow); cm.Join(follower); cm.Join(fast);
            cm.ToggleMode();
            CollectionAssert.AreEqual(new[] { slow, fast, pc, follower }, cm.Combatants);
            Assert.AreSame(slow, cm.Current);
            Assert.AreEqual(5, cm.ActionPoints);
            cm.EndTurn();
            Assert.AreSame(fast, cm.Current);
            Assert.AreEqual(17, cm.ActionPoints);
            cm.EndTurn();
            Assert.AreSame(pc, cm.Current);
            cm.TrySpend(pc, 3);
            int remaining = cm.ActionPoints;
            Critter newcomer = Actor("cm_test_late");
            cm.Join(newcomer);
            CollectionAssert.AreEqual(new[] { slow, fast, newcomer, pc, follower }, cm.Combatants);
            Assert.AreSame(pc, cm.Current);
            Assert.AreEqual(remaining, cm.ActionPoints);
            cm.EndTurn();
            Assert.AreSame(follower, cm.Current);
        }

        [Test]
        public void SoloStanceRunsTurnsAndPointEventsOnlyReportCompletedSpends()
        {
            var cm = new CombatManager();
            Critter pc = Actor("cm_test_pc", true), bystander = Actor("cm_test_npc");
            var opened = new System.Collections.Generic.List<Critter>();
            var paid = new System.Collections.Generic.List<int>();
            cm.TurnStarted += opened.Add;
            cm.PointsSpent += (_, amount) => paid.Add(amount);
            EnsureTurnBased(cm);
            Assert.IsTrue(cm.TrySpend(pc, 4)); // a preference alone does not start turns
            cm.EnterPlayerMode(pc);
            Assert.IsFalse(cm.CombatActive);
            Assert.IsTrue(cm.TurnBasedActive);
            int first = cm.ActionPoints;
            Assert.IsFalse(cm.TrySpend(bystander, 1));
            Assert.AreEqual(first, cm.ActionPoints);
            Assert.IsTrue(cm.TrySpend(pc, first - 1));
            Assert.IsTrue(cm.CanSpend(pc, 4));
            Assert.IsTrue(cm.TrySpend(pc, 4));
            Assert.AreEqual(0, cm.ActionPoints);
            Assert.AreEqual(2, pc.Stats.FatigueDamage);
            CollectionAssert.AreEqual(new[] { first - 1, 4 }, paid);
            cm.EndTurn();
            CollectionAssert.AreEqual(new[] { pc, pc }, opened);
            cm.LeavePlayerMode();
            Assert.IsFalse(cm.TurnBasedActive);
            Assert.IsNull(cm.Current);
            Assert.AreEqual(0, cm.ActionPoints);
            Assert.AreEqual(CombatMode.TurnBased, cm.Mode);
        }

        [Test]
        public void RestoreKeepsTheSavedActorsRemainingPointsAndDoesNotAdvanceTheSkippedStun()
        {
            var cm = new CombatManager();
            Critter pc = Actor("cm_test_pc", true), npc = Actor("cm_test_npc");
            cm.Join(pc); cm.Join(npc);
            npc.Status.ApplyStunCycles(6, 0.5f);
            EnsureTurnBased(cm);
            var opened = new System.Collections.Generic.List<Critter>();
            cm.TurnStarted += opened.Add;
            cm.RestorePlayerMode(pc, pc, 2, 42);
            Assert.AreSame(pc, cm.Current);
            Assert.AreEqual(2, cm.ActionPoints);
            Assert.AreEqual(42, cm.TurnSequence);
            Assert.AreEqual(6, npc.Status.StunCycles);
            CollectionAssert.AreEqual(new[] { pc }, opened);
        }

        [Test]
        public void SpellStun_RealTimeUsesCompleteAuthoredClipCycles()
        {
            var status = new CritterStatus();
            status.ApplyStunCycles(2, 0.5f);
            Assert.IsFalse(status.TickSpellStun(0.4f));
            Assert.AreEqual(2, status.StunCycles);
            Assert.IsFalse(status.TickSpellStun(0.2f));
            Assert.AreEqual(1, status.StunCycles);
            Assert.AreEqual(0.4f, status.StunCycleRemaining, 0.0001f);
            Assert.IsTrue(status.TickSpellStun(0.4f));
            Assert.IsFalse(status.IsStunned);
            status.ApplyStunCycles(0, 0.5f); // CON20 still completes the initial clip
            Assert.IsFalse(status.TickSpellStun(0.4f));
            Assert.IsTrue(status.TickSpellStun(0.2f));
        }
    }
}
