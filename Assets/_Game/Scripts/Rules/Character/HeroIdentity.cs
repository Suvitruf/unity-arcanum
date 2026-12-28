using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>Who the hero is: race, gender, background, portrait and name. The first three lie on the character as effects
    /// that last for good, race and gender are also the body it is drawn with.</summary>
    public sealed class HeroIdentity
    {
        private const int FemaleEffect = 330; // mes/effect.mes
        private const int BodyShift = 24, GenderShift = 27; // in the number of a creature's picture; gender 1 is male

        // By these the effect laid last is found when another takes its place.
        private readonly object _raceSource = new object();
        private readonly object _genderSource = new object();
        private readonly object _backgroundSource = new object();

        private readonly LocalPlayer _player;
        private readonly GameTables _tables;

        public HeroIdentity(LocalPlayer player, GameTables tables)
        {
            _player = player;
            _tables = tables;
        }

        public Race Race { get; private set; } = Race.Human;

        public bool IsFemale { get; private set; }

        /// <summary>Null when there is none.</summary>
        public BackgroundLibrary.Background Background { get; private set; }

        /// <summary>The number of the background, 0 when there is none.</summary>
        public int BackgroundNumber => Background?.Index ?? 0;

        /// <summary>An idiot savant and the two creatures of Frankenstein count as dumb, whatever their intelligence
        /// (<c>critter_is_dumb</c>, 0x45FC00).</summary>
        public bool IsDumb => BackgroundNumber is 55 or 74 or 75;

        /// <summary>A number of <c>portrait/gameport.mes</c> or <c>userport.mes</c> (<c>OBJ_F_CRITTER_PORTRAIT</c>), -1 until
        /// one is chosen.</summary>
        public int Portrait { get; set; } = -1;

        /// <summary>The name lies on the body, where dialogues read it.</summary>
        public string Name => _player.Character != null && _player.Character.Body ? _player.Character.Body.DisplayName : null;

        public void SetName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || _player.Character == null || !_player.Character.Body) return;
            _player.Character.Body.DisplayName = name.Trim();
        }

        /// <summary>A human man without background and portrait, as every new character begins.</summary>
        public void Forget()
        {
            Race = Race.Human;
            IsFemale = false;
            Background = null;
            Portrait = -1;
        }

        /// <summary>What a save tells before there is a character. The background follows with <see cref="SetBackground"/>.</summary>
        public void Restore(PlayerSaveData saved)
        {
            Portrait = saved.Portrait;
            if (saved.Race < 0) return; // a save older than the choice
            Race = (Race)saved.Race;
            IsFemale = saved.Female;
        }

        /// <summary>The body of this race and gender in the number of a creature's picture. Many races share a body.</summary>
        public uint BodyOf(uint artId)
        {
            artId = (artId & ~(7u << BodyShift)) | ((uint)RaceArt.BodyType(Race) << BodyShift);
            return (artId & ~(1u << GenderShift)) | ((IsFemale ? 0u : 1u) << GenderShift);
        }

        /// <summary>Race and gender of the character that is being made.</summary>
        public void SetRaceAndGender(Race race, bool isFemale)
        {
            Race = race;
            IsFemale = isFemale;
            if (_player.Character == null) return;
            LayRaceOn(_player.Character);
            if (_player.Character.Body) _player.Character.Body.ArtId = BodyOf(_player.Character.Body.ArtId);
        }

        /// <summary>Race and gender change the attributes for good, in place of those laid on before. This is who the character
        /// is, at its making and at every load, not something gained in play.</summary>
        public void LayRaceOn(Critter hero)
        {
            hero.Race = Race;
            if (_tables.Races == null) return;
            RaceStatsResolver races = _tables.Races;
            using CritterEffects.RebuildScope making = hero.Effects.Rebuilding();
            hero.Effects.RemoveBySource(_genderSource);
            if (IsFemale)
            {
                Effect gender = _tables.BuildEffect(FemaleEffect, "Female", EffectCause.Gender);
                if (gender != null)
                {
                    gender.Source = _genderSource;
                    hero.Effects.Add(gender);
                }
            }

            hero.Effects.RemoveBySource(_raceSource);
            hero.Effects.Add(new Effect
            {
                Name = $"Race: {Race}",
                Cause = EffectCause.Race,
                Duration = 0f,
                Source = _raceSource,
                StatDeltas = races.Deltas(Race),
                MagickPointsDelta = races.MagickPoints(Race),
                TechPointsDelta = races.TechPoints(Race),
                AptitudeDelta = races.Aptitude(Race),
                ResistDeltas = races.ResistDeltas(Race),
                BasicSkillDeltas = races.BasicSkillDeltas(Race),
                TechSkillDeltas = races.TechSkillDeltas(Race),
                Modifiers = races.For(Race).Modifiers.ToArray(),
            });
        }

        /// <summary>The background with its effect, in place of the one before. The purse and the things that go with it are
        /// given when the shop of a new character opens.</summary>
        public void SetBackground(BackgroundLibrary.Background background)
        {
            Critter hero = _player.Character;
            if (hero == null) return;
            using CritterEffects.RebuildScope making = hero.Effects.Rebuilding(); // as the race: at the making and at a load
            hero.Effects.RemoveBySource(_backgroundSource);
            Background = background;
            if (background != null && background.EffectNum > 0)
            {
                Effect effect = _tables.BuildEffect(background.EffectNum, $"Background: {background.Name}", EffectCause.Background);
                if (effect != null)
                {
                    effect.Source = _backgroundSource;
                    hero.Effects.Add(effect);
                }
            }

            hero.RecomputeDerived();
        }
    }
}
