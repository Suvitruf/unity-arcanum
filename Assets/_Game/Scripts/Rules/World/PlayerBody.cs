using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// How the player looks: the clip being shown, where the body faces, what it wears and holds. A concealed player
    /// stands in a crouch, and out of combat mode the weapon is put away.
    /// </summary>
    public sealed class PlayerBody
    {
        private const int StandAnim = 0;     // TigArtAnim
        private const int WeaponUnarmed = 1; // TIG_ART_WEAPON_TYPE_UNARMED (fists; 0 = NO_WEAPON / sheathed)
        private const uint WeaponBits = 0xF, WornBits = 0xF00000 | 0x80000 | WeaponBits; // armour, shield, weapon
        private const int ShieldShift = 19, ArmorShift = 20; // CRITTER_ID_SHIELD_SHIFT, CRITTER_ID_ARMOR_SHIFT

        private readonly IBodyWorld _world;
        private int _facing = 3;
        private int _turnTo = -1; // the facing to take once the player stands
        private int _shownAnim = -1, _shownFacing = -1;
        private bool _wasArmed;
        private float _stride;

        public PlayerBody(IBodyWorld world, SpriteFrameAnimator animator, uint artId)
        {
            _world = world;
            Animator = animator;
            ArtId = artId;
        }

        public SpriteFrameAnimator Animator { get; }

        /// <summary>The picture of the body with what it wears, whatever it is doing.</summary>
        public uint ArtId { get; private set; }

        /// <summary>What the player strikes with.</summary>
        public Weapon Weapon { get; private set; } = Weapon.Unarmed();

        /// <summary>Tiles in a second, by the clip being shown.</summary>
        public float Speed => _stride * Animator.RateMultiplier;

        /// <summary>Where the player faces, or is about to once it stands.</summary>
        public int Facing => _turnTo >= 0 ? _turnTo : _facing;

        /// <summary>A swing, a cast or another action is being played through.</summary>
        public bool IsActing => Animator && Animator.IsPlayingOnce;

        /// <summary>Turns at once.</summary>
        public void Face(int facing) => _facing = facing;

        /// <summary>Turns as soon as the player stands.</summary>
        public void TurnTo(int facing) => _turnTo = facing;

        /// <summary>The turn that was waiting is not made.</summary>
        public void ForgetTurn() => _turnTo = -1;

        /// <summary>Takes the turn that was waiting.</summary>
        public void Turn()
        {
            if (_turnTo < 0) return;
            _facing = _turnTo;
            _turnTo = -1;
        }

        /// <summary>The weapon in the holder's hand, as it is now (its charges and wear change in a fight).</summary>
        public void TakeWeaponOf(WorldObject holder) => Weapon = WeaponResolver.For(holder, Weapon.Unarmed());

        public void Stand() => Show(StandAnim);

        /// <summary>The clip of a gait, the way the body faces.</summary>
        public void Walk(int gait) => Show(gait);

        /// <summary>The body has changed: its clip is composed anew.</summary>
        public void Refresh() => _shownAnim = -1;

        public void ChangeArt(uint artId)
        {
            ArtId = artId;
            Refresh();
        }

        // The looping clip is changed only when the pose or the facing does.
        private void Show(int anim)
        {
            // The weapon is drawn and put away with the combat mode, and with nothing else (combat.c:1300).
            bool isArmed = _world.CombatEngaged;
            if (isArmed != _wasArmed) Refresh();
            _wasArmed = isArmed;
            // A concealed player stands in its crouch (the goal cleanup sub_42B090, anim.c:8095).
            bool stands = anim == StandAnim;
            if (stands) anim = Concealment.StandAnimOf(_world.Player);
            if (Animator.IsPlayingOnce || (anim == _shownAnim && _facing == _shownFacing)) return;
            uint artId = Compose(anim);
            if (!_world.TryLoadCombatAnim(artId, out Sprite[] frames, out float fps, out ArtFrame[] motion)) return;
            if (!stands)
                _stride = CritterMovement.Speed(motion, fps, _facing, anim == CritterMovement.Run ? CritterMovement.RunSpeed : CritterMovement.WalkSpeed);
            Animator.SetClip(frames, fps, artId: artId);
            _shownAnim = anim;
            _shownFacing = _facing;
        }

        // The sheathed set of the walk is picked by the table of missing art (name.c fix_missing_art), not here.
        private uint Compose(int anim)
        {
            uint artId = CritterArtResolver.WithAnimRotation(ArtId, anim, _facing);
            return _world.CombatEngaged ? artId : artId & ~WeaponBits;
        }

        /// <summary>Plays one of the body's action clips through once, where the player stands (the pick-pocket fumble,
        /// anim 12).</summary>
        public void PlayAction(int anim)
        {
            Turn();
            uint artId = Compose(anim);
            if (!_world.TryLoadCombatAnim(artId, out Sprite[] frames, out float fps)) return;
            Refresh(); // the standing clip is put back when this one is through
            Animator.PlayOnce(frames, fps, null, artId: artId);
        }

        /// <summary>
        /// Recomposes the armour, weapon and shield bits from what the holder wears (item.c sub_465020 / sub_465AE0): the
        /// armour on the torso (else underwear), the weapon in hand (else fists), a shield or none.
        /// </summary>
        public void Wear(WorldObject holder)
        {
            TakeWeaponOf(holder);
            int armor = 0, weapon = WeaponUnarmed, shield = 0;
            if (holder && holder.Inventory != null)
                foreach (WorldObject item in holder.Inventory)
                {
                    if (item.InvLocation == EquipmentSlots.LocOf(EquipmentSlots.Armor)) armor = ItemSubtype(item.ArtId);
                    else if (item.InvLocation == EquipmentSlots.LocOf(EquipmentSlots.Weapon)) weapon = ItemSubtype(item.ArtId);
                    else if (item.InvLocation == EquipmentSlots.LocOf(EquipmentSlots.Shield) && item.Type == ObjectType.Armor) shield = 1;
                }

            uint bits = ((uint)armor << ArmorShift) | ((uint)shield << ShieldShift) | (uint)weapon;
            ChangeArt((ArtId & ~WornBits) | bits);
            // The object's CURRENT art id carries what is worn, as in the engine: the greeting reads its armour bits for
            // "Where are your clothes?!" (dialog.c:3650, retail 0x419554) and the footsteps go by them.
            if (holder) holder.ArtId = (holder.ArtId & ~WornBits) | bits;
        }

        // The item's subtype (weapon type / armour type) lies in bits 6–9 of its art id (ITEM_ID_SUBTYPE_SHIFT).
        private static int ItemSubtype(uint itemArtId) => (int)((itemArtId >> 6) & 0xF);

        /// <summary>For the developer tools: the animation of the clip being shown.</summary>
        public string DescribeClip() => _shownAnim.ToString();
    }
}
