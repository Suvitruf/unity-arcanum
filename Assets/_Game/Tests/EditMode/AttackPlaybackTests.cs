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
        public void ASwingBrokenOffAtItsActionFrameStandsAtOnce()
        {
            Sprite Picture() => Sprite.Create(Texture2D.whiteTexture, new Rect(0f, 0f, 1f, 1f), Vector2.zero);
            Sprite standing = Picture(), swinging = Picture();
            _animator.Init(new[] { standing, swinging }, 10);
            _animator.PlayOnce(new[] { swinging, swinging, swinging, swinging }, 10, () => { _hits++; _animator.InterruptAttack(); },
                () => _completions++, actionFrame: 2);
            Step(0.15f);
            Assert.AreSame(swinging, _body.GetComponent<SpriteRenderer>().sprite);
            Step(0.1f);
            Assert.AreEqual((1, 1), (_hits, _completions));
            Assert.AreSame(standing, _body.GetComponent<SpriteRenderer>().sprite);
            Object.DestroyImmediate(standing);
            Object.DestroyImmediate(swinging);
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

        private const uint WalkArt = 0x10000040, RunArt = 0x10000180, StandArt = 0x10000000;

        private void Tick(float seconds)
            => typeof(SpriteFrameAnimator).GetMethod("Advance", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(_animator, new object[] { seconds });

        // anim.c:11480: frames 3 and 8 of the walk and the run.
        [TestCase(WalkArt, 2)]
        [TestCase(RunArt, 2)]
        [TestCase(StandArt, 0)]
        public void TheFeetOfAStrideComeDownTwice(uint art, int expected)
        {
            int steps = 0;
            _animator.FootDown = _ => steps++;
            _animator.SetClip(new Sprite[10], 10, artId: art);
            for (int i = 0; i < 10; i++)
            {
                _body.transform.position += Vector3.right;
                Tick(0.1001f);
            }
            Assert.AreEqual(expected, steps);
        }

        // 0x43090E looks at the frame that was up before the step.
        [Test]
        public void TheFootIsHeardAsItsFrameGoes()
        {
            int steps = 0;
            _animator.FootDown = _ => steps++;
            _animator.SetClip(new Sprite[10], 10, artId: WalkArt);
            _body.transform.position = Vector3.right;
            Tick(0.3001f);
            Assert.AreEqual(0, steps, "the frame 3 has come up");
            Tick(0.1f);
            Assert.AreEqual(1, steps, "and has gone");
        }

        [Test]
        public void WhoWaitsInMidStrideMakesNoStep()
        {
            int steps = 0;
            _animator.FootDown = _ => steps++;
            _animator.SetClip(new Sprite[10], 10, artId: WalkArt);
            _body.transform.position = Vector3.right;
            for (int i = 0; i < 40; i++) Tick(0.1001f);
            Assert.AreEqual(1, steps, "only the step that brought it here");
        }

        // tig_art_id_rotation_set leaves the frame: a path with many turns does not start its stride again at each.
        [Test]
        public void ATurnGoesOnWithTheFrameThatIsUp()
        {
            int steps = 0;
            _animator.FootDown = _ => steps++;
            _animator.SetClip(new Sprite[10], 10, artId: WalkArt);
            for (int i = 0; i < 10; i++)
            {
                _body.transform.position += Vector3.right;
                Tick(0.1001f);
                if (i % 2 == 1) _animator.SetClip(new Sprite[10], 10, artId: WalkArt | ((uint)i % 8 << 11));
            }
            Assert.AreEqual(2, steps);

            Tick(0.1001f);
            Tick(0.1001f);
            _animator.SetClip(new Sprite[10], 10, artId: RunArt);
            Tick(0.2002f);
            Assert.AreEqual(2, steps, "another gait begins at its first frame");
        }
    }
}
