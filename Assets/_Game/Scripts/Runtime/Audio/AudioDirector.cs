using System;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Sound;
using Arcanum.Magick;
using Arcanum.Runtime.World;
using UnityEngine;
using Material = Arcanum.Formats.Sound.Material;

namespace Arcanum.Runtime.Audio
{
    /// <summary>
    /// The ONLY audio subscriber: wires <see cref="GameEvents"/> to the <see cref="SfxSelect"/> selection
    /// key math and the services. Holds no filenames and no tuning — sound ids come from the engine's
    /// id-space layout + the mes data; positions come from the event payloads.
    ///
    /// Disposable: <see cref="GameEvents"/> can outlive the DI container that built this director, and a
    /// live handler on a long-lived event pins the director — and through it the audio services — forever.
    /// The container disposes its singletons, which detaches every subscription here.
    /// </summary>
    public sealed class AudioDirector : IDisposable
    {
        // UiSound → the engine's SND_INTERFACE_* id block (snd.h:4-32) — the id VALUES are the engine's
        // interface id space; the files they map to live in snd_interface.mes.
        private static readonly int[] UiIds =
        {
            /* ButtonClick  */ 3000,
            /* WindowOpen   */ 3012,
            /* WindowClose  */ 3013,
            /* BookOpen     */ 3008,
            /* BookClose    */ 3009,
            /* BookPageTurn */ 3010,
            /* BookSwitch   */ 3011,
            /* LevelUp      */ 3005,
            /* QuestComplete*/ 3028,
            /* Exclamation  */ 3004,
            /* ButtonRelease*/ 3001,
            /* Bless        */ 3002,
            /* Cursed       */ 3003,
            /* Poisoned     */ 3006,
        };

        private readonly AudioService _sfx;
        private readonly MusicService _music;
        private readonly VoiceService _voice;
        private readonly GameEvents _events; // kept so Dispose can detach exactly what the ctor attached
        // Qualified: `using System` (for IDisposable) makes a bare `Random` ambiguous.
        private static int Rand(int lo, int hi) => UnityEngine.Random.Range(lo, hi + 1);

        public AudioDirector(GameEvents events, AudioService sfx, MusicService music, VoiceService voice)
        {
            _sfx = sfx;
            _music = music;
            _voice = voice;
            _events = events;

            events.Ui.Played += OnUi;
            events.World.PortalToggled += OnPortalToggled;
            events.World.ContainerToggled += OnContainerToggled;
            events.World.Footstep += OnFootstep;
            events.World.SchemeChanged += OnSchemeChanged;
            events.World.MapLeft += OnMapLeft;
            events.World.TravelChanged += OnTravelChanged;
            events.World.SlidesChanged += OnSlidesChanged;
            events.World.MovieChanged += OnMovieChanged;
            events.Items.Moved += OnItemMoved;
            events.Combat.AttackResolved += OnAttackResolved;
            events.Combat.WeaponReleased += OnWeaponReleased;
            events.Combat.CritterDied += OnCritterDied;
            events.Combat.CombatChanged += OnCombatChanged;
            events.Magick.SpellCast += OnSpellCast;
            events.Speech.Spoken += _voice.Say;
            events.Speech.Silenced += OnSilenced;
        }

        public void Dispose()
        {
            if (_events == null) return;

            _events.Ui.Played -= OnUi;
            _events.World.PortalToggled -= OnPortalToggled;
            _events.World.ContainerToggled -= OnContainerToggled;
            _events.World.Footstep -= OnFootstep;
            _events.World.SchemeChanged -= OnSchemeChanged;
            _events.World.MapLeft -= OnMapLeft;
            _events.World.TravelChanged -= OnTravelChanged;
            _events.World.SlidesChanged -= OnSlidesChanged;
            _events.World.MovieChanged -= OnMovieChanged;
            _events.Items.Moved -= OnItemMoved;
            _events.Combat.AttackResolved -= OnAttackResolved;
            _events.Combat.WeaponReleased -= OnWeaponReleased;
            _events.Combat.CritterDied -= OnCritterDied;
            _events.Combat.CombatChanged -= OnCombatChanged;
            _events.Magick.SpellCast -= OnSpellCast;
            _events.Speech.Spoken -= _voice.Say;
            _events.Speech.Silenced -= OnSilenced;
        }

        private void OnUi(UiSound sound)
        {
            int i = (int)sound;
            if (i >= 0 && i < UiIds.Length) _sfx.PlayUi(UiIds[i]);
        }

        private void OnPortalToggled(WorldObject portal, bool open)
        {
            int id = SfxSelect.ObjectSound(portal.SoundEffect, (int)(open ? PortalSound.Open : PortalSound.Close));
            if (id > 0) _sfx.PlayAt(id, portal.transform.position);
        }

        private void OnContainerToggled(WorldObject container, bool open)
        {
            // A body has no lid: looking into it plays the item sound of the interface, once
            // (SND_INTERFACE_ITEM_DROP 3007, inven_ui.c:705), and leaving it nothing.
            if (container.Type == ObjectType.Npc || container.Type == ObjectType.Pc)
            {
                if (open) _sfx.PlayAt(3007, container.transform.position);
                return;
            }

            int id = SfxSelect.ObjectSound(container.SoundEffect, (int)(open ? PortalSound.Open : PortalSound.Close));
            if (id > 0) _sfx.PlayAt(id, container.transform.position);
        }

        private void OnFootstep(WorldObject walker, int tileSound)
        {
            int armor = Formats.Art.CritterArtResolver.ArmorOf(walker.ArtId);
            _sfx.PlayAt(SfxSelect.Footstep(armor, tileSound, Rand), walker.transform.position);
        }

        private void OnItemMoved(WorldObject item, WorldObject holder, ItemMove kind)
        {
            bool gold = item.Type == ObjectType.Gold;
            var material = (Material)item.Material;
            int id = kind == ItemMove.Drop
                ? SfxSelect.ItemDrop(material, item.Weight, gold)
                : SfxSelect.ItemPickup(material, item.Weight, gold);
            _sfx.PlayUi(id); // inventory moves are UI-close, engine plays them flat
        }

        // The shot or the swing itself, or the click of an empty gun (combat.c:812-830). No fallback for either.
        private void OnWeaponReleased(WorldObject attacker, Combat.Weapon weapon, bool fired)
        {
            int id = SfxSelect.ObjectSound(weapon?.SoundEffect ?? 0, (int)(fired ? WeaponSound.Use : WeaponSound.OutOfAmmo));
            if (id > 0) _sfx.PlayAt(id, attacker.transform.position);
        }

        private void OnAttackResolved(AttackEvent e)
        {
            if (e.Target == null) return;
            Vector3 at = e.Target.transform.position;
            if (!e.Hit)
            {
                int miss = SfxSelect.ObjectSound(e.Weapon?.SoundEffect ?? 0, (int)WeaponSound.Miss);
                _sfx.PlayAt(miss > 0 ? miss : SfxSelect.FallbackMissSoundId, at);
                return;
            }

            // Authored weapon hit (HIT_1/HIT_2 at random), else the material-matrix fallback.
            int id = e.Weapon != null && e.Weapon.SoundEffect > 0
                ? e.Weapon.SoundEffect + (Rand(0, 1) == 0 ? (int)WeaponSound.Hit1 : (int)WeaponSound.Hit2)
                : SfxSelect.MeleeHit((Material)(e.Weapon?.MaterialId ?? 0), e.Weapon?.Weight ?? 0,
                    (Material)TargetMaterial(e.Target), Rand);
            _sfx.PlayAt(id, at);
            // The victim's pain bark (sfx_critter_sound CRITICALLY_HIT on real hits).
            if (e.Critical)
            {
                int hurt = SfxSelect.ObjectSound(e.Target.SoundEffect, (int)CritterSound.CriticallyHit);
                if (hurt > 0) _sfx.PlayAt(hurt, at);
            }
        }

        // The cry belongs to the dying clip, which a body on the ground skips (AG_DYING, 0x5A93D0).
        private void OnCritterDied(WorldObject critter, DeathCry cry)
        {
            if (cry == DeathCry.None) return;
            CritterSound sound = cry == DeathCry.Gruesome ? CritterSound.DyingGruesome : CritterSound.Dying;
            int id = SfxSelect.ObjectSound(critter.SoundEffect, (int)sound);
            if (id > 0) _sfx.PlayAt(id, critter.transform.position);
        }

        private void OnCombatChanged(bool active) => _music.SetCombat(active);

        private void OnSchemeChanged(int music, int ambient) => _music.PlayScheme(music, ambient);

        // gsound_stop_all(0), map.c:826
        private void OnMapLeft()
        {
            _sfx.StopAll(0f);
            _voice.Stop();
            _music.Cut();
        }

        private void OnTravelChanged(bool travelling)
        {
            if (travelling) FadeSounds(); // wmap_ui.c:1696
            _music.SetTravel(travelling);
        }

        private void OnSlidesChanged(bool showing)
        {
            if (showing) FadeSounds(); // slide_ui.c:128
            _music.SetSlides(showing);
        }

        // gsound_lock and gsound_unlock (retail 0x40DEFC, 0x40DF3F): nothing begins under a film. What is heard
        // already, such as the sound of the script that shows it, goes on.
        private void OnMovieChanged(bool showing)
        {
            _music.SetMovie(showing);
            _sfx.IsLocked = showing;
            _voice.IsLocked = showing;
        }

        // gsound_stop_all(25). The music service lets its own sounds die away.
        private void FadeSounds()
        {
            _sfx.StopAll(SoundChannel.LongFade);
            _voice.Stop(SoundChannel.LongFade);
        }

        private void OnSilenced() => _voice.Stop();

        private void OnSpellCast(Spell spell, WorldObject caster, WorldObject target)
        {
            // The casting fx's authored sound number (SpellEyeCandy.mes "Sound:"), positional at the caster.
            int id = spell.CastingFx?.Sound ?? -1;
            if (id > 0 && caster != null) _sfx.PlayAt(id, caster.transform.position);
        }

        // The engine keys the hit sound off the victim's ARMOR material when it wears one (sfx.c:252-256).
        private static int TargetMaterial(WorldObject target)
        {
            if (target.Inventory != null)
                foreach (WorldObject item in target.Inventory)
                    if (item.InvLocation == 1005 && item.Type == ObjectType.Armor) // ITEM_INV_LOC_ARMOR
                        return item.Material;
            return target.Material;
        }
    }
}
