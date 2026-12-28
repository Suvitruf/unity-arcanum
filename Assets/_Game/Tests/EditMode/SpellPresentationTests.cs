using System;
using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.UI;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class SpellPresentationTests
    {
        private readonly List<Object> _objects = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        private SpellVfx Visual()
        {
            SpellVfx visual = SpellVfx.Create();
            _objects.Add(visual.gameObject);
            return visual;
        }

        private Sprite[] Frames(int count)
        {
            var texture = new Texture2D(count, 1);
            _objects.Add(texture);
            var frames = new Sprite[count];
            for (int i = 0; i < count; i++)
            {
                frames[i] = Sprite.Create(texture, new Rect(i, 0, 1, 1), Vector2.zero, 1);
                _objects.Add(frames[i]);
            }
            return frames;
        }

        // sub_442520: the frozen are blue, the raised dead green, and being frozen comes first. Half of what is hardly seen, but
        // the frozen are added to the ground, all of them (0x4431C8).
        [TestCase(0u, 0u, 255, 255, 255, 1f)]
        [TestCase(0x10000000u, 0u, 0, 128, 255, 1f)]
        [TestCase(0x20000000u, 0u, 0, 255, 0, 1f)]
        [TestCase(0x30000000u, 0u, 0, 128, 255, 1f)]
        [TestCase(0x40u, 0u, 255, 255, 255, 0.5f)]
        [TestCase(0x200u, 0u, 255, 255, 255, 0.5f)]
        [TestCase(0x10000000u, 1u, 0, 128, 255, 1f)]
        public void AStateColoursAThing(uint flags, uint spells, int red, int green, int blue, float left)
        {
            var body = new GameObject("body");
            _objects.Add(body);
            var thing = body.AddComponent<WorldObject>();
            thing.ObjectFlags = flags;
            thing.SpellFlags = spells;
            Color32 seen = thing.StateTint;
            Assert.AreEqual(new Vector3(red, green, blue), new Vector3(seen.r, seen.g, seen.b));
            Assert.AreEqual(left, thing.StateTint.a);
        }

        // object_setup_blit (0x443170): what is laid over the ground in a way of its own takes neither light nor colour.
        [TestCase(0x10u, 0u, 1f, "World: added")]
        [TestCase(0x40u, 0u, 1f, "World: multiplied")]
        [TestCase(0x50u, 0x20000040u, 1f, "World: added")]
        [TestCase(0x100u, 0u, 95f / 255f, "World: own colours")]
        [TestCase(0u, 0x100000u, 1f, "World: own colours")]
        [TestCase(0x10u, 0x10000000u, 1f, "World: frozen")]
        [TestCase(0x20000u, 0u, 1f, "World: light at the feet")]
        [TestCase(0u, 0x80000u, 1f, "World: turned to stone")]
        public void ThePictureIsLaidDownAsTheDataSay(uint blit, uint flags, float left, string material)
        {
            var body = new GameObject("body");
            _objects.Add(body);
            var thing = body.AddComponent<WorldObject>();
            thing.Type = ObjectType.Scenery;
            thing.ObjectFlags = flags;
            thing.BlitFlags = blit;
            thing.BlitAlpha = 95;
            using var materials = new WorldMaterials();
            materials.Create();
            Assert.AreEqual(material, materials.Of(thing).name);
            Assert.AreEqual(left, thing.StateTint.a, 0.001f);
        }

        [Test]
        public void WhatHangsOnABodyIsAsLargeAsTheBody()
        {
            var rat = new GameObject("rat").AddComponent<WorldObject>();
            _objects.Add(rat.gameObject);
            rat.BlitScale = 50;
            SpellVfx worn = Visual(), below = Visual();
            worn.PlayLoop(rat.transform, Color.white, Frames(2), 10f, null);
            worn.Configure(new SpellFx { ScalePercent = 50 }, null, 0, rat.transform);
            below.PlayLoop(rat.transform, Color.white, Frames(2), 10f, null);
            below.Configure(new SpellFx { ScalePercent = 50, Layer = SpellFxLayer.Underlay }, null, 0, rat.transform);
            Assert.AreEqual(0.25f, worn.transform.localScale.x);
            Assert.AreEqual(0.5f, below.transform.localScale.x);
            rat.SpellFlags |= 0x80000; // shrunk meanwhile
            worn.Advance(0.1f);
            Assert.AreEqual(0.125f, worn.transform.localScale.x);
        }

        [Test]
        public void FireflashMovesAtFirstUpdateAndHoldsTheLastSampleUntilTheArtPauseExpires()
        {
            SpellVfx shot = Visual();
            int impacts = 0;
            float duration = SpellVfx.SpellFlightDuration(3, 12);
            Assert.AreEqual(0.153f, duration, 0.00001f);
            Vector3 put = default;
            shot.PlayProjectile(Vector3.zero, Vector3.right * 80, Color.white, Frames(10), 12,
                () => impacts++, duration, 9, put: (_, at) => put = at);
            shot.Configure(new SpellFx { ScalePercent = 50 }, null, 0, null);
            Assert.AreEqual(1f, shot.transform.localScale.x); // a missile is drawn as large as it is
            shot.Advance(0.001f);
            Assert.AreEqual(39, shot.transform.position.x, 0.001f);
            Assert.AreEqual(shot.transform.position, put);
            Assert.AreEqual(4, shot.AnimationFrame);
            shot.Advance(0.035f);
            Assert.AreEqual(79, shot.transform.position.x, 0.001f);
            shot.Advance(0.035f);
            Assert.AreEqual(80, shot.transform.position.x, 0.001f);
            Assert.Zero(impacts);
            shot.Advance(0.083f);
            shot.Advance(1);
            Assert.AreEqual(1, impacts);
        }

        [Test]
        public void AuthoredOverlayGoesOverEverythingAndRightBehindTheTargetAndRecyclesBothLayers()
        {
            var target = new GameObject("target");
            _objects.Add(target);
            SpriteRenderer anchor = target.AddComponent<SpriteRenderer>();
            target.transform.position = new Vector3(0f, 0f, 0.5f);
            anchor.sortingOrder = 40;
            SpellVfx vfx = Visual();
            Sprite[] front = Frames(3), back = Frames(2);
            vfx.PlayLoop(target.transform, Color.white, front, 10, null);
            vfx.Configure(new SpellFx { ScalePercent = 150, Layer = SpellFxLayer.ForegroundAndBackground },
                back, 10, target.transform);
            SpriteRenderer[] layers = vfx.GetComponentsInChildren<SpriteRenderer>();
            Assert.That(layers.Length, Is.EqualTo(2));
            Assert.That(layers[0].sortingOrder, Is.EqualTo(DrawOrder.EffectLayer));
            Assert.That(layers[1].sortingOrder, Is.EqualTo(40));
            Assert.That(layers[1].transform.position.z, Is.EqualTo(DrawOrder.DepthBehind(0.5f, null)).And.GreaterThan(0.5f));
            Assert.That(layers[1].sprite, Is.SameAs(back[0]));
            Assert.That(vfx.transform.localScale.x, Is.EqualTo(1.5f));
            anchor.sortingOrder = 20;
            vfx.Advance(0.1f);
            Assert.That(layers[0].sortingOrder, Is.EqualTo(DrawOrder.EffectLayer));
            Assert.That(layers[1].sortingOrder, Is.EqualTo(20));
            vfx.Recycle();
            Assert.That(layers[1].enabled, Is.False);
            Assert.That(vfx.gameObject.activeSelf, Is.False);
        }

        [Test]
        public void WhatIsBehindABodyThatLiesCoversItAndNothingThatStandsOnItsTile()
        {
            var world = new WorldState { PixelsPerUnit = 100 };
            var tile = new Vector2Int(3, 40);
            WorldObject wall = Body(ObjectType.Wall, 0), first = Body(ObjectType.Npc, WorldObject.Flat), corpse = Body(ObjectType.Npc, WorldObject.Flat);
            foreach (SpellFxLayer layer in new[] { SpellFxLayer.Background, SpellFxLayer.ForegroundAndBackground })
            {
                SpellVfx vfx = Visual();
                vfx.PlayLoop(corpse.transform, Color.white, Frames(3), 10, null);
                vfx.Configure(new SpellFx { Layer = layer }, Frames(2), 10, corpse.transform);
                SpriteRenderer behind = vfx.GetComponentsInChildren<SpriteRenderer>()[1];
                Assert.That(behind.sortingOrder, Is.EqualTo(wall.View.sortingOrder).And.GreaterThan(corpse.View.sortingOrder));
                Assert.That(behind.transform.position.z, Is.GreaterThan(wall.transform.position.z));
                Assert.That(behind.sortingOrder, Is.GreaterThan(first.View.sortingOrder));
                if (layer == SpellFxLayer.Background) Assert.That(vfx.GetComponent<SpriteRenderer>().sortingOrder, Is.EqualTo(behind.sortingOrder));
            }

            WorldObject Body(ObjectType type, uint flags)
            {
                var body = new GameObject().AddComponent<WorldObject>();
                _objects.Add(body.gameObject);
                body.Type = type;
                body.Tile = tile;
                body.ObjectFlags = flags;
                body.TileKey = DrawOrder.KeyOf(type, 0, 0, 0);
                body.View = body.gameObject.AddComponent<SpriteRenderer>();
                world.Register(body);
                return body;
            }
        }

        [Test]
        public void AuthoredFrameCallbacksCatchUpOncePerFrameAndResumeWithoutReplayingSavedFrames()
        {
            SpellVfx vfx = Visual();
            Sprite[] frames = Frames(6);
            var fired = new List<int>();
            vfx.PlayLoop(null, Color.white, frames, 10, null);
            vfx.Configure(new SpellFx { Loops = true }, null, 0, null, onFrame: fired.Add, elapsed: 0.4f);
            vfx.Advance(0.31f);
            Assert.That(fired, Is.EqualTo(new[] { 5, 0, 1 }));
            vfx.Advance(0);
            Assert.That(fired.Count, Is.EqualTo(3));
            vfx.Recycle();
            vfx.PlayFlash(Vector3.zero, Color.white, frames, 10, null);
            vfx.Configure(new SpellFx(), null, 0, null, reverse: true);
            Assert.That(vfx.GetComponent<SpriteRenderer>().sprite, Is.SameAs(frames[5]));
            vfx.Advance(0.1f);
            Assert.That(vfx.GetComponent<SpriteRenderer>().sprite, Is.SameAs(frames[4]));
        }

        [Test]
        public void SoundOnlyAuthoredVisualHasNoProceduralSpriteAndCompletesOnce()
        {
            SpellVfx vfx = Visual();
            int completed = 0;
            vfx.PlayFlash(Vector3.zero, Color.white, null, 0, () => completed++);
            vfx.Configure(new SpellFx { Sound = 1 }, null, 0, null);
            Assert.That(vfx.GetComponent<SpriteRenderer>().enabled, Is.False);
            vfx.Advance(1);
            vfx.Advance(1);
            Assert.That(completed, Is.EqualTo(1));
        }

        [Test]
        public void OldStopHandleCannotCancelAReusedPoolLease()
        {
            using var container = new Container();
            SpellVfx rented = null;
            container.RegisterPooled<SpellVfx>(_ => { rented = Visual(); return rented; }, onReturn: v => v.Recycle());
            var player = new SpellVfxPlayer(container.Resolve<IObjectPool<SpellVfx>>());
            var fx = new SpellFx();
            int finished = 0;
            Action oldStop = player.PlayFx(Vector3.zero, Color.white, fx, null, 0, playSound: false);
            rented.Advance(1);
            player.PlayFx(Vector3.zero, Color.white, fx, null, 0, playSound: false, onFinished: () => finished++);
            oldStop();
            Assert.That(rented.gameObject.activeSelf, Is.True);
            Assert.That(finished, Is.Zero);
            rented.Advance(1);
            Assert.That(finished, Is.EqualTo(1));
        }

        [TestCase(false, false, 2, true)]
        [TestCase(true, false, 2, false)]
        [TestCase(false, true, 2, false)]
        [TestCase(false, false, 0, false)]
        public void MaintainUiExcludesTechnologyInflightAndDurationInvocations(bool technology, bool pending, int upkeepPeriod, bool visible)
        {
            var actor = new PlayerCharacter(null, CritterStats.Default());
            var run = new MaintainedSpell
            {
                Caster = actor,
                PendingBegin = pending,
                Spell = new Spell { IsTech = technology, MaintainPeriod = upkeepPeriod, DurationPeriod = 10 }
            };
            Assert.That(MaintainedSpellBar.IsVisible(run, actor), Is.EqualTo(visible));
        }

        [Test]
        public void KnockoutFreesTheSlotImmediatelyWhileManualDismissalKeepsItsIcon()
        {
            var actor = new PlayerCharacter(null, CritterStats.Default());
            var maintenance = new SpellMaintenance();
            var spell = new Spell { Id = 15, MaintainPeriod = 10 };
            MaintainedSpell run = maintenance.Add(actor, actor, spell);
            run.HudSlot = 1;
            Assert.IsTrue(MaintainedSpellBar.IsVisible(run, actor));
            maintenance.EndAll(actor);
            Assert.AreEqual(-1, run.HudSlot);
            Assert.IsFalse(MaintainedSpellBar.IsVisible(run, actor));
            run.InterruptDelay = 0;
            run.Ending = true;
            Assert.IsFalse(MaintainedSpellBar.IsVisible(run, actor));
            var clicked = new MaintainedSpell { Caster = actor, Spell = spell, HudSlot = 1, Ending = true };
            Assert.IsTrue(MaintainedSpellBar.IsVisible(clicked, actor));
        }

        [Test]
        public void MaintainUiFollowsTheCasterEvenWhenAnotherCharacterIsTheTarget()
        {
            var caster = new PlayerCharacter(null, CritterStats.Default());
            var target = new PlayerCharacter(null, CritterStats.Default());
            var run = new MaintainedSpell
            {
                Caster = caster,
                Target = target,
                Spell = new Spell { Id = 15, MaintainPeriod = 10 }
            };
            Assert.That(MaintainedSpellBar.IsVisible(run, caster), Is.True);
            Assert.That(MaintainedSpellBar.IsVisible(run, target), Is.False);
        }

        [TestCase(0, 12)]
        [TestCase(4, 16)]
        [TestCase(5, 45)]
        [TestCase(79, 127)]
        [TestCase(80, -1)]
        public void MaintainedBarUsesTheRetailCollegeIconTable(int spell, int art)
            => Assert.That(MaintainedSpellBar.SpellIcon(spell), Is.EqualTo(art));
    }
}
