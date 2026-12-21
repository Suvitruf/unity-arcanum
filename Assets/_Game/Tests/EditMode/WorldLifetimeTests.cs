using Arcanum.Runtime.Character;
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
        public void OnlyTheOwnerCanReleaseTheWorldResolvers()
        {
            var previousEffect = WorldObject.AuthoredEffectFactory;
            var previousControl = ReputationRules.IsMindControlledBy;
            try
            {
                var oldWorld = _first.AddComponent<ArcanumSectorDemo>();
                var current = _second.AddComponent<ArcanumSectorDemo>();
                oldWorld.BindWorldResolvers();
                current.BindWorldResolvers();
                oldWorld.ClearWorldResolvers();
                Assert.AreSame(current, WorldObject.AuthoredEffectFactory.Target);
                Assert.AreSame(current, ReputationRules.IsMindControlledBy.Target);

                current.ClearWorldResolvers();
                Assert.IsNull(WorldObject.AuthoredEffectFactory);
                Assert.IsNull(ReputationRules.IsMindControlledBy);
            }
            finally
            {
                WorldObject.AuthoredEffectFactory = previousEffect;
                ReputationRules.IsMindControlledBy = previousControl;
            }
        }
    }
}
