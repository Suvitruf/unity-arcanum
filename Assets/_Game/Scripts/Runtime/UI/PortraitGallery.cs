using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Art;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>The portraits of the install and of the player's own folder, and the picture shown for what the player looks at.</summary>
    public sealed class PortraitGallery
    {
        // Icons of the interface, for what has no portrait (intgame_examine_portrait, intgame.c:6288).
        private const int LevelUpIcon = 432, DoorIcon = 436, WindowIcon = 786, SceneryIcon = 437, ContainerIcon = 435;
        private const int UndeadIcon = 384, MonsterIcon = 383, AnimalIcon = 385, MechanicalIcon = 434;
        private const int Monster = 0x8000; // OCF_MONSTER

        private static readonly int[] RaceIcons = { 375, 378, 376, 377, 379, 380, 381, 382, 376, 382, 381 };

        private readonly ArtCache _art;
        private readonly HeroIdentity _hero;
        private readonly LocalPlayer _player;
        private readonly System.Lazy<PortraitCatalog> _names;

        public PortraitGallery(GameTexts texts, ArtCache art, HeroIdentity hero, LocalPlayer player)
        {
            _art = art;
            _hero = hero;
            _player = player;
            _names = new System.Lazy<PortraitCatalog>(() => new PortraitCatalog(texts.Read("portrait/gameport.mes"), texts.Read("portrait/userport.mes")));
        }

        /// <summary>The portraits that a new character of this race and gender may choose from.</summary>
        public void Select(Race race, bool isFemale, List<int> result) => _names.Value.Select(race, isFemale, result);

        /// <summary>The number of a creature's portrait. The hero's own is the one that was chosen.</summary>
        public int NumberOf(Critter critter)
        {
            if (critter?.Body == null) return 0;
            return _hero.Portrait >= 0 && critter.Body == _player.Character?.Body ? _hero.Portrait : critter.Body.Portrait;
        }

        /// <summary>The picture of a portrait, null when there is none of this number.</summary>
        public Sprite Find(int number, bool isLarge = false)
        {
            string name = _names.Value.Name(number);
            if (name == null || _art == null) return null;
            return isLarge
                ? _art.Bmp($"portrait/{name}_b.bmp") ?? _art.Bmp($"portrait/{name}.bmp")
                : _art.Bmp($"portrait/{name}.bmp") ?? _art.Bmp($"portrait/{name}_b.bmp");
        }

        /// <summary>The picture for what the player looks at (<c>intgame_examine_portrait</c>, retail 0x553D10): the portrait
        /// of the player, or of a follower that has one, or else none and the number of an icon of the interface: by the kind
        /// of creature, by its race, by the kind of container.</summary>
        public Sprite Examine(WorldObject target, bool followsHero, out int icon)
        {
            icon = LevelUpIcon;
            if (!target) return null;
            switch (target.Type)
            {
                case ObjectType.Portal:
                    icon = Interaction.IsWindow(target) ? WindowIcon : DoorIcon;
                    return null;
                case ObjectType.Container:
                    icon = IconOfContainer(target.PrototypeNumber - ArcanumSectorDemo.BasicPrototypeOffset);
                    return null;
                case ObjectType.Scenery:
                    icon = SceneryIcon;
                    return null;
                case ObjectType.Pc:
                    return Find(NumberOf(target.EnsureCritter()));
                case ObjectType.Npc:
                {
                    Sprite own = followsHero ? Find(target.Portrait) : null;
                    if (!own) icon = IconOfCreature(target);
                    return own;
                }
                default:
                    return null;
            }
        }

        private static int IconOfContainer(int basicPrototype) => basicPrototype switch
        {
            3023 => 832,         // BP_JUNK_PILE: cont_junk
            3033 or 3034 => 834, // BP_SAFE_1 / _2: cont_safe
            3055 => 835,         // BP_RUBBISH_BIN: cont_trash
            3056 => 833,         // BP_BODY: cont_body
            3057 => 837,         // BP_ALTAR_GOOD
            3058 => 838,         // BP_ALTAR_NEUTRAL
            3059 => 839,         // BP_ALTAR_EVIL
            3060 => 836,         // BP_PLANT_CONTAINER
            _ => ContainerIcon,
        };

        private static int IconOfCreature(WorldObject creature)
        {
            int flags = creature.CritterFlags;
            if ((flags & WorldObject.OcfUndead) != 0) return UndeadIcon;
            if ((flags & Monster) != 0) return MonsterIcon;
            if ((flags & WorldObject.OcfAnimal) != 0) return AnimalIcon;
            if ((flags & WorldObject.OcfMechanical) != 0) return MechanicalIcon;
            Critter critter = creature.EnsureCritter();
            return RaceIcons[Mathf.Clamp(critter != null ? (int)critter.Race : 0, 0, RaceIcons.Length - 1)];
        }
    }
}
