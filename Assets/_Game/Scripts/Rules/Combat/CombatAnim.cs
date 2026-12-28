using System;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// Plays the engine's one-shot critter combat animations (the weapon is already composited into the
    /// critter's paper-doll art id, so no per-weapon system is needed). The hit/event resolves at the
    /// clip's impact frame; if the art lacks that anim, the event fires instantly (the engine's
    /// missing-aid fallback).
    /// </summary>
    public static class CombatAnim
    {
        private const int AnimAttack = 20;    // TIG_ART_ANIM_ATTACK
        private const int AnimFallDown = 7;    // TIG_ART_ANIM_FALL_DOWN — the collapse/corpse anim (filename letter 'a'+7='h')
        private const int AnimDecapitation = 17, AnimSeveredLeg = 19;
        private const int AnimBlownOutChunk = 18; // TIG_ART_ANIM_BLOWN_OUT_CHUNK — the engine's missing-death-art default
        private const int WeaponUnarmed = 1;  // TIG_ART_WEAPON_TYPE_UNARMED (0 = NO_WEAPON, the sheathed pose)

        /// <summary>Whether no new clip can start on the critter (<c>sub_42CB10</c>, retail 0x42CB10): it is
        /// turned to stone, paralysed or stunned.</summary>
        public static bool IsHeldStill(WorldObject critter)
            => critter && ((critter.SpellFlags & 0x10000) != 0 || (critter.CritterFlags & 0x60) != 0
                || critter.Critter?.Status.IsStunned == true);

        /// <summary>
        /// The art a critter wears for its combat state — ports item.c <c>sub_465020</c> (0x465020) +
        /// combat.c's enter/exit-combat art swap (combat.c:1303/1321): IN combat the wielded weapon's
        /// item-art subtype (bare fists when none) plus the shield bit; OUT of combat the sheathed
        /// NO_WEAPON pose. Steps down to fists / the original art when the composed set doesn't ship
        /// (the engine's wield check refuses art that doesn't exist).
        /// </summary>
        public static uint WieldArt(WorldObject critter, IActorArt world, bool combatMode)
        {
            uint art = critter != null ? critter.ArtId : 0u;
            if (critter == null || world == null) return art;

            int weapon = 0, shield = 0; // NO_WEAPON, no shield — the sheathed out-of-combat pose
            if (combatMode)
            {
                weapon = WeaponUnarmed;
                if (critter.Inventory != null)
                    foreach (WorldObject it in critter.Inventory)
                    {
                        if (it.InvLocation == EquipmentSlots.LocOf(EquipmentSlots.Weapon))
                            weapon = Math.Max(WeaponUnarmed, EquipmentSlots.WieldSubtype(it));
                        else if (it.InvLocation == EquipmentSlots.LocOf(EquipmentSlots.Shield) && it.Type == ObjectType.Armor)
                            shield = 1;
                    }
            }

            uint composed = WithWield(art, weapon, shield);
            if (StandExists(world, composed)) return composed;
            composed = WithWield(art, combatMode ? WeaponUnarmed : 0, 0); // unwieldable set → bare fists
            return StandExists(world, composed) ? composed : art;
        }

        // weapon = low nibble, shield = bit 19 (shared by critter/monster/unique-NPC art ids).
        private static uint WithWield(uint art, int weapon, int shield)
            => (art & ~0xFu & ~(1u << 19)) | (uint)(weapon & 0xF) | ((uint)(shield & 1) << 19);

        private static bool StandExists(IActorArt world, uint artId)
            => world.TryLoadCombatAnim(CritterArtResolver.WithAnimRotation(artId, 0, CritterArtResolver.RotationOf(artId)),
                out _, out _);

        /// <summary>Starts an attack after its ART is resolved and its cost accepted. The completion
        /// callback also releases the caller's action when setup fails or another animation interrupts it.</summary>
        public static bool PlayAttack(SpriteFrameAnimator anim, IActorArt world, uint artId, int facing,
            Critter owner, Weapon weapon, Action onImpact, Action onDone = null, WorldObject target = null,
            Func<bool> canRepeat = null, Func<bool> onStart = null)
        {
            uint attackArt = CritterArtResolver.WithAnimRotation(artId, AttackAnimation(weapon, target), facing);
            if (!anim || world == null || !world.TryLoadCombatAnim(attackArt, out Sprite[] frames, out float fps, out _, out int actionFrame)
                || (onStart != null && !onStart()))
            {
                onDone?.Invoke();
                return false;
            }
            int speed = owner != null ? CombatStats.Speed(owner) : 8;
            int delay = CombatAnimationRate.AttackFrameMilliseconds(attackArt, (int)fps, speed,
                owner?.Body ? owner.Body.SpellFlags : 0, CombatStats.WeaponSpeed(weapon, owner));
            int weaponArt = (int)(attackArt & 15);
            int repeat = weaponArt == 8 ? actionFrame : (weaponArt == 6 || weaponArt == 10 ? actionFrame + 2 : -1);
            anim.PlayOnce(frames, 1000f / delay, onImpact, onDone, actionFrame: actionFrame,
                repeatFrame: repeat, canRepeat: canRepeat);
            return true;
        }

        public static void PlayAttack(SpriteFrameAnimator anim, IActorArt world, uint artId, int facing, Action onImpact)
            => PlayAttack(anim, world, artId, facing, null, null, onImpact);

        // sub_42B9C0 selects the clip from the target's size or posture. In retail
        // tig_art_critter_id_size_get indexes humanoids by tig_art_num_get (always 0).
        private static int AttackAnimation(Weapon weapon, WorldObject target)
        {
            if (weapon != null && weapon.Boomerangs) return 14;
            if (!target) return AnimAttack;
            int anim = (int)((target.ArtId >> 6) & 31);
            if ((target.ObjectFlags & 0x80) != 0 || (anim >= 7 && anim <= 11) || target.Critter?.Status.IsProne == true) return 21;
            if (ArtId.Type(target.ArtId) != ArtId.TypeMonster) return AnimAttack;
            int species = (int)((target.ArtId >> 23) & 31);
            return species == 0 || species == 1 || species == 9 || species == 10 || (species >= 18 && species <= 22) || species == 25
                ? 21 : AnimAttack;
        }

        /// <summary>The clip a killing blow asks for (combat.c:1852, 0x4B5306): over 20 points of damage tear the
        /// body apart where they hit, anything less and an outright death fell it.</summary>
        internal static int DeathClip(int damage, HitLocation location, DamageFlags flags)
        {
            if ((flags & DamageFlags.Death) != 0 || damage <= 20) return AnimFallDown;
            return location == HitLocation.Head ? AnimDecapitation
                : location == HitLocation.Leg ? AnimSeveredLeg : AnimBlownOutChunk;
        }

        internal static bool IsBloodyDeath(int anim) => anim >= AnimDecapitation && anim <= AnimSeveredLeg;

        /// <summary>The way a body faces: the clip it shows knows it, its art id only the way it was placed.</summary>
        internal static int FacingOf(WorldObject body, SpriteFrameAnimator anim)
            => CritterArtResolver.RotationOf((anim ? anim.StanceArt : null) ?? body.ArtId);

        /// <summary>Collapse animation, frozen on the final frame as the corpse pose. The death is the one the art id names. Tries the fallback
        /// chain in <see cref="TryDeathClip"/>; with no death art at all, <paramref name="onDone"/> still
        /// fires so death proceeds (the corpse keeps its last pose). A body that is falling or lies already
        /// does not fall a second time (AG_DYING, 0x5A93D0: critter_is_prone goes straight to the end).</summary>
        public static void PlayDeath(SpriteFrameAnimator anim, IActorArt world, uint artId, int facing, Action onDone)
        {
            if (anim && anim.IsLying)
            {
                anim.StayDown();
                onDone?.Invoke();
                return;
            }

            if (anim != null && world != null && TryDeathClip(world, artId, facing, out Sprite[] frames, out float fps))
                anim.PlayOnce(frames, fps, null, onDone, impactFraction: 1f, holdLast: true);
            else
                onDone?.Invoke(); // no death art in any form → just become a corpse in place
        }

        /// <summary>Set the <b>static</b> corpse pose — the death art's final frame, no animation (engine
        /// <c>critter_kill</c>'s editor path). For objects that are already dead on load (script <c>SAT_KILL</c>),
        /// so you don't watch them fall. Returns false if the critter has no death art at all (caller keeps
        /// the current sprite).</summary>
        public static bool SetCorpse(SpriteFrameAnimator anim, IActorArt world, uint artId, int facing)
        {
            if (anim == null || world == null) return false;
            if (!TryDeathClip(world, artId, facing, out Sprite[] frames, out _)) return false;
            anim.ShowStatic(frames[frames.Length - 1]);
            return true;
        }

        // The death-art fallback chain: the death of the art id (FALL_DOWN when it names none); the same sheathed (the engine drops
        // combat mode — weapon/shield art — before the death anim, and many sets only ship an unarmed
        // collapse); then the engine's missing-death-art default BLOWN_OUT_CHUNK (anim.c sub_42BC10,
        // "Missing Death Art: Using Default").
        private static bool TryDeathClip(IActorArt world, uint artId, int facing, out Sprite[] frames, out float fps)
        {
            uint sheathed = artId & ~0xFu & ~(1u << 19);
            int death = (int)((artId >> 6) & 0x1F);
            if (!IsBloodyDeath(death)) death = AnimFallDown;
            (uint art, int anim)[] chain = { (artId, death), (sheathed, death), (sheathed, AnimBlownOutChunk) };
            foreach ((uint art, int anim) in chain)
            {
                uint clip = CritterArtResolver.WithAnimRotation(art, anim, facing);
                if (world.TryLoadCombatAnim(clip, out frames, out fps) && frames != null && frames.Length > 0)
                    return true;
            }
            frames = null;
            fps = 0f;
            return false;
        }

    }
}
