using System;
using System.Collections.Generic;
using NUnit.Framework;
using Arcanum.Formats.Text;
using Arcanum.Magick;
using Arcanum.Runtime.World;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the spell eye-candy parse chain: SpellEyeCandy.mes <c>spell*10+fxType</c> →
    /// <c>"Art: N, Palette:, Flags:, Proj Speed:"</c>, eye_candy.mes num→name →
    /// <c>art/eye_candy/&lt;name&gt;_&lt;F|B|U&gt;.art</c> with the suffix from the overlay flags, and the
    /// play flags (anim_forever ⇒ loops, overlay_fb ⇒ both layers).</summary>
    public class SpellEyeCandyResolverTests
    {
        private static MesFile Mes(params (int k, string v)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach (var (k, v) in entries) list.Add(new KeyValuePair<int, string>(k, v));
            return new MesFile(list);
        }

        [Test]
        public void StackRunsInOrderAndCancellingOneQueuedGoalLeavesIndependentPlaybackAlone()
        {
            var goals = new SpellFxGoals();
            var log = new List<int>();
            Action release = null;
            Action Start(int id, Action done)
            {
                log.Add(id);
                release = done;
                return () => log.Add(-id);
            }
            goals.Submit(false, done => Start(1, done), null);
            Action firstDone = release;
            Action cancel = goals.Submit(true, done => Start(2, done), null);
            goals.Submit(true, done => Start(3, done), null);
            goals.Submit(false, done => Start(4, done), null);
            cancel();
            cancel();
            Assert.That(log, Is.EqualTo(new[] { 1, 4 }));
            firstDone();
            firstDone();
            Assert.That(log, Is.EqualTo(new[] { 1, 4, 3 }));
        }

        [Test]
        public void StackHasEightEntriesAndReturnsSpaceWhenTheHeadStops()
        {
            var goals = new SpellFxGoals();
            int starts = 0;
            Action Start(Action done) { starts++; return null; }
            Action stop = goals.Submit(false, Start, null);
            for (int i = 1; i < 8; i++) Assert.NotNull(goals.Submit(true, Start, null));
            Assert.IsNull(goals.Submit(true, Start, null));
            Assert.AreEqual(1, starts);
            stop();
            Assert.AreEqual(2, starts);
            Assert.NotNull(goals.Submit(true, Start, null));
        }

        [TestCase(236, 144, 240)]
        [TestCase(58, 38, 62)]
        [TestCase(643, 387, 643)]
        [TestCase(1825, 1097, 1825)]
        [TestCase(2095, 1259, 2095)]
        public void ScriptKeysAndNativeIndicesReachTheSameSixSlotTable(int external, int packed, int key)
        {
            var resolver = new SpellEyeCandyResolver(null, Mes((key, "Art: 35, Flags: underlay | animates, Light: 1")), Mes((35, "spark")));
            Assert.AreEqual(packed, SpellEyeCandyResolver.Pack(external));
            Assert.AreEqual(key, SpellEyeCandyResolver.ExternalKey(packed));
            Assert.AreEqual(35, resolver.ResolvePacked(packed).ArtNumber);
            Assert.AreEqual(1, resolver.ResolvePacked(packed).LightArtNumber);
            Assert.IsNull(resolver.ResolvePacked(-1));
            Assert.IsNull(resolver.ResolvePacked(int.MaxValue));
        }

        [Test]
        public void ReverseSoundChecksSlotEightBeforeFallingBack()
        {
            Assert.AreEqual(14038, SpellEyeCandyResolver.PlaybackSound(14035, true, id => id == 14038));
            Assert.AreEqual(14035, SpellEyeCandyResolver.PlaybackSound(14035, true, _ => false));
            Assert.AreEqual(14035, SpellEyeCandyResolver.PlaybackSound(14035, false, _ => true));
            Assert.AreEqual(-1, SpellEyeCandyResolver.PlaybackSound(-1, true, _ => true));
        }

        [Test]
        public void Resolves_ArtNum_To_Path_With_Palette_And_ProjSpeed()
        {
            var spellNames = Mes((3, "Harm"));
            var spellEc = Mes((3 * 10 + 1, "Art: 7, Palette: 1, Scale: 100%, Blend: Add, Flags: overlay_f | animates, Proj Speed: 4"),
                              (3 * 10 + 2, "Art: 9, Palette: 0, Flags: overlay_f | animates"));
            var names = Mes((7, "fireball"), (9, "explosion"));
            var r = new SpellEyeCandyResolver(spellNames, spellEc, names);

            SpellFx proj = r.Resolve(3, SpellFxType.Projectile);
            Assert.AreEqual("art/eye_candy/fireball_F.art", proj.ArtPath);
            Assert.AreEqual(1, proj.Palette);
            Assert.AreEqual(4, proj.ProjectileSpeed);
            Assert.IsTrue(proj.Translucent); // Blend: Add
            Assert.IsFalse(proj.Loops);

            SpellFx dest = r.Resolve(3, SpellFxType.Destination);
            Assert.AreEqual("art/eye_candy/explosion_F.art", dest.ArtPath);
            Assert.AreEqual(0, dest.Palette);

            // Legacy name-based API still resolves.
            Assert.AreEqual(3, r.SpellNum("Harm"));
            Assert.AreEqual("art/eye_candy/fireball_F.art", r.ResolvePath("Harm", SpellFxType.Projectile));
        }

        [Test]
        public void OverlayFlags_Choose_The_Art_Suffix()
        {
            // overlay_fb ships BOTH _F and _B files; underlay uses _U; overlay_b alone uses _B.
            var spellEc = Mes((0, "Art: 1, Flags: overlay_fb | animates"),
                              (1, "Art: 2, Flags: underlay | animates"),
                              (2, "Art: 3, Flags: overlay_b | anim_forever"));
            var names = Mes((1, "conjure"), (2, "circle"), (3, "aura"));
            var r = new SpellEyeCandyResolver(null, spellEc, names);

            SpellFx fb = r.Resolve(0, SpellFxType.Casting);
            Assert.AreEqual(SpellFxLayer.ForegroundAndBackground, fb.Layer);
            Assert.AreEqual("art/eye_candy/conjure_F.art", fb.ArtPath);
            Assert.AreEqual("art/eye_candy/conjure_B.art", fb.BackArtPath);

            SpellFx u = r.Resolve(0, SpellFxType.Projectile);
            Assert.AreEqual(SpellFxLayer.Underlay, u.Layer);
            Assert.AreEqual("art/eye_candy/circle_U.art", u.ArtPath);

            SpellFx b = r.Resolve(0, SpellFxType.Destination);
            Assert.AreEqual(SpellFxLayer.Background, b.Layer);
            Assert.AreEqual("art/eye_candy/aura_B.art", b.ArtPath);
            Assert.IsTrue(b.Loops); // anim_forever — a maintained buff's looping glow
        }

        [Test]
        public void ResolveInto_Fills_The_Six_Slots()
        {
            var spellEc = Mes((150, "Art: 1, Flags: overlay_fb | animates"),
                              (152, "Art: 2, Flags: overlay_f | animates | anim_forever"));
            var names = Mes((1, "conjure"), (2, "buff"));
            var r = new SpellEyeCandyResolver(null, spellEc, names);

            var s = new Spell { Id = 15, Name = "Strength of Earth" };
            r.ResolveInto(s);
            Assert.IsNotNull(s.CastingFx);
            Assert.IsNull(s.ProjectileFx);         // no entry ⇒ null slot
            Assert.IsNull(s.CastingFx.FlightArtPaths);
            Assert.IsTrue(s.DestinationFx.Loops);  // the maintained glow
        }

        [Test]
        public void AMissileHasFourArtsAndASpeedNeedsNone()
        {
            var resolver = new SpellEyeCandyResolver(null, Mes((221, "Art: 99, Flags: overlay_f | animates, Proj Speed: 3"), (13, "Proj Speed: 2")),
                Mes((99, "ball_0"), (100, "ball_1"), (101, "ball_2")));
            Assert.That(resolver.Resolve(22, SpellFxType.Projectile).FlightArtPaths, Is.EqualTo(new[]
                { "art/eye_candy/ball_0_F.art", "art/eye_candy/ball_1_F.art", "art/eye_candy/ball_2_F.art", null }));
            Assert.That(resolver.ProjectileSpeed(221), Is.EqualTo(3));
            Assert.That(resolver.ProjectileSpeed(13), Is.EqualTo(2));
            Assert.That(resolver.ProjectileSpeed(14), Is.EqualTo(0));
            Assert.That(resolver.ResolveKey(13), Is.Null);
        }

        [Test]
        public void SoundAndLightOnlyRowsDoNotRequireAnArtCatalogue()
        {
            var resolver = new SpellEyeCandyResolver(null,
                Mes((0, "Sound: 4000"), (1, "Light: 15, Light Color: (0 @ 8 @ 255)"), (2, "Light: 3")), null);
            Assert.That(resolver.Resolve(0, 0).Sound, Is.EqualTo(4000));
            Assert.That(resolver.Resolve(0, 0).ArtPath, Is.Null);
            Assert.That(resolver.Resolve(0, 1).LightArtNumber, Is.EqualTo(15));
            Assert.That(resolver.Resolve(0, 1).LightColor, Is.EqualTo(0x0008FF));
            Assert.That(resolver.Resolve(0, 2).LightColor, Is.EqualTo(0xFFFFFF));
        }

        [Test]
        public void SecondarySlotsInheritNativeCastingSoundOffsetsUnlessExplicitlyOverridden()
        {
            var resolver = new SpellEyeCandyResolver(null, Mes((0, "Art: 1, Sound: 4100"),
                (1, "Art: 1"), (2, "Art: 1"), (3, "Art: 1, Sound: -1"), (4, "Art: 1"), (5, "Art: 1, Sound: 99")), Mes((1, "glow")));
            Assert.That(resolver.Resolve(0, 1).Sound, Is.EqualTo(4104));
            Assert.That(resolver.Resolve(0, 2).Sound, Is.EqualTo(4105));
            Assert.That(resolver.Resolve(0, 3).Sound, Is.EqualTo(-1));
            Assert.That(resolver.Resolve(0, 4).Sound, Is.EqualTo(4103));
            Assert.That(resolver.Resolve(0, 5).Sound, Is.EqualTo(99));
        }

        [TestCase(50, 50)]
        [TestCase(87, 87)]
        [TestCase(125, 125)]
        [TestCase(200, 200)]
        [TestCase(99, 50)]
        public void ScaleUsesTheEngineSupportedValues(int input, int expected)
        {
            var resolver = new SpellEyeCandyResolver(null, Mes((0, "Art: 1, Scale: " + input + "%")), Mes((1, "glow")));
            Assert.That(resolver.Resolve(0, 0).ScalePercent, Is.EqualTo(expected));
        }

        [Test]
        public void MissingArtEntry_ReturnsNull()
        {
            var r = new SpellEyeCandyResolver(Mes((0, "Heal")), Mes((99, "Art: 5")), Mes((5, "glow")));
            Assert.AreEqual(0, r.SpellNum("Heal"));
            Assert.IsNull(r.Resolve(0, SpellFxType.Projectile));
            Assert.IsNull(r.ResolvePath("Nope", SpellFxType.Projectile)); // unknown name
        }
    }
}
