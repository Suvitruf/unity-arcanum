using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class WorldLifetimeTests
    {
        private GameObject _first;
        private GameObject _second;

        [SetUp]
        public void SetUp()
        {
            _first = new GameObject("old world");
            _first.SetActive(false);
            _second = new GameObject("new world");
            _second.SetActive(false);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_first);
            Object.DestroyImmediate(_second);
        }

        [Test]
        public void OnlyTheWorldThatAnswersTheRulesCanLeaveThem()
        {
            try
            {
                var oldWorld = _first.AddComponent<ArcanumSectorDemo>();
                var current = _second.AddComponent<ArcanumSectorDemo>();
                oldWorld.EnterRules();
                current.EnterRules();
                oldWorld.LeaveRules();
                Assert.AreSame(current, Casting.World);
                Assert.AreSame(current, CombatScriptCallbacks.World);

                current.LeaveRules();
                Assert.AreSame(NoCastingWorld.Instance, Casting.World);
                Assert.AreSame(NoCombatWorld.Instance, CombatScriptCallbacks.World);
            }
            finally
            {
                Casting.World = null;
                CombatScriptCallbacks.World = null;
            }
        }
    }
}
