using System.Reflection;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class AttackPlaybackTests
    {
        private GameObject _body;
        private SpriteFrameAnimator _animator;
        private int _hits, _completions;

        [SetUp]
        public void SetUp()
        {
            _hits = _completions = 0;
            _body = new GameObject("attack");
            _animator = _body.AddComponent<SpriteFrameAnimator>();
            _animator.Init(new Sprite[1], 10);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_body);

        private void Step(float seconds)
            => typeof(SpriteFrameAnimator).GetMethod("UpdateOnce", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(_animator, new object[] { seconds });

        [Test]
        public void ActionFrameZeroFiresAtStartAndInterruptCompletesExactlyOnce()
        {
            _animator.PlayOnce(new Sprite[8], 10, () => _hits++, () => _completions++, actionFrame: 0);
            Assert.AreEqual(1, _hits);
            Assert.AreEqual(0, _completions);
            _animator.InterruptAttack();
            Assert.AreEqual(1, _completions);
            Assert.IsFalse(_animator.IsPlayingOnce);
            _animator.ShowStatic(null);
            Assert.AreEqual(1, _completions);
        }

        [Test]
        public void RangedLoopRepeatsImpactAndReleasesAfterTheLastFrame()
        {
            _animator.PlayOnce(new Sprite[9], 10, () => _hits++, () => _completions++,
                actionFrame: 3, repeatFrame: 5, canRepeat: () => _hits < 2);
            Step(0.2f);
            Assert.AreEqual(0, _hits);
            Step(0.1f);
            Assert.AreEqual(1, _hits);
            Step(0.4f);
            Assert.AreEqual(2, _hits);
            Assert.AreEqual(0, _completions);
            Step(0.6f);
            Assert.AreEqual(1, _completions);
            Assert.IsFalse(_animator.IsPlayingOnce);
        }
    }
}
