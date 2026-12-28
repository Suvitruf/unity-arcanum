using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.UI;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The icon shown for what the player looks at (<c>intgame_examine_portrait</c>, retail 0x553D10).</summary>
    public sealed class PortraitGalleryTests
    {
        private readonly List<GameObject> _made = new List<GameObject>();
        private readonly PortraitGallery _gallery = new PortraitGallery(new GameTexts(null), null,
            new HeroIdentity(new LocalPlayer(), new GameTables(null, new GameTexts(null))), new LocalPlayer());

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject made in _made) Object.DestroyImmediate(made);
            _made.Clear();
        }

        [TestCase(1u << 10, 436)]
        [TestCase(0u, 786)]
        public void Portal_IsADoorOrAWindow(uint art, int icon)
        {
            WorldObject portal = Make(ObjectType.Portal);
            portal.ArtId = art;
            Assert.That(IconOf(portal), Is.EqualTo(icon));
        }

        [TestCase(3023, 832)]
        [TestCase(3034, 834)]
        [TestCase(3056, 833)]
        [TestCase(3060, 836)]
        [TestCase(3001, 435)]
        public void Container_GoesByItsBasicPrototype(int basicPrototype, int icon)
        {
            WorldObject chest = Make(ObjectType.Container);
            chest.PrototypeNumber = basicPrototype + ArcanumSectorDemo.BasicPrototypeOffset;
            Assert.That(IconOf(chest), Is.EqualTo(icon));
        }

        [TestCase(0x8000 | WorldObject.OcfUndead, 384)]
        [TestCase(0x8000 | WorldObject.OcfAnimal, 383)]
        [TestCase(WorldObject.OcfAnimal | WorldObject.OcfMechanical, 385)]
        [TestCase(WorldObject.OcfMechanical, 434)]
        public void Creature_GoesByItsKindInTheOrderOfTheEngine(int flags, int icon)
        {
            WorldObject creature = Make(ObjectType.Npc);
            creature.CritterFlags = flags;
            Assert.That(IconOf(creature), Is.EqualTo(icon));
        }

        private int IconOf(WorldObject target)
        {
            Assert.That(_gallery.Examine(target, false, out int icon) == null, Is.True);
            return icon;
        }

        private WorldObject Make(ObjectType type)
        {
            var host = new GameObject(type.ToString());
            _made.Add(host);
            WorldObject made = host.AddComponent<WorldObject>();
            made.Type = type;
            return made;
        }
    }
}
