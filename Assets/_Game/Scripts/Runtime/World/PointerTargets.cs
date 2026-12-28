using System;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What <see cref="PointerTargets"/> needs of the world.</summary>
    internal interface IPointerTargetWorld : IHeroWorld
    {
        WorldState World { get; }

        WorldObject CombatPcLeader(WorldObject obj);
        WorldObject SleeperFor(WorldObject picked);
        bool CanAimItemAt(WorldObject target);
        bool CanAimSpellAt(WorldObject target, bool alt);
        void RefuseAimAt(WorldObject target);
    }

    /// <summary>What a point of the world means to the pointer: for a look and for a click alike, in the main mode and while
    /// something is aimed (<c>sub_4F28A0</c>, 0x4F28A0). Lives as long as a session.</summary>
    internal sealed class PointerTargets
    {
        private static readonly Func<WorldObject, bool> IsNoWall = obj => obj.Type != ObjectType.Wall;

        private readonly IPointerTargetWorld _world;
        private readonly Targeting _targeting;
        private readonly Controls.GameInput _input;
        private readonly Func<WorldObject, bool> _isPlayer, _isPassedInCombat, _isOfParty, _isTarget;
        private bool _alt;

        public PointerTargets(IPointerTargetWorld world, Targeting targeting, Controls.GameInput input)
        {
            _world = world;
            _targeting = targeting;
            _input = input;
            _isPlayer = obj => obj == _world.Player;
            _isOfParty = obj => obj.Type == ObjectType.Npc && _world.CombatPcLeader(obj) == _world.Player;
            _isPassedInCombat = obj => _isPlayer(obj) || (obj.Type == ObjectType.Npc && obj.IsDead) || _isOfParty(obj);
            _isTarget = obj => Takes(_world.SleeperFor(obj));
        }

        private bool IsFinger => _input.PointerDevice == Controls.InputDeviceKind.Touch;

        /// <summary>In the main mode (<c>sub_551F80</c>): a wall is never a target. In combat mode the pointer goes through
        /// the player, and unless Alt is held through the party and the dead.</summary>
        public WorldObject InMainMode(Vector3 point, bool alt)
        {
            Func<WorldObject, bool> passesThrough = null;
            if (_world.CombatEngaged) passesThrough = alt ? _isPlayer : _isPassedInCombat;
            return _world.SleeperFor(_world.World.ObjectUnder(point, passesThrough, IsNoWall, IsFinger));
        }

        /// <summary>While something is aimed. A spell and a thing in the hand ask the picture on top whether they take it, and
        /// then what stands on the tile. A harmful spell goes through the party unless Alt is held
        /// (<c>spell_ui_aggressive_mode_on</c>, 0x57C0E0).</summary>
        public WorldObject InAim(Vector3 point, bool alt)
        {
            _alt = alt;
            bool isSpell = _targeting.Mode == AimMode.Spell, isChoice = isSpell || _targeting.Mode == AimMode.Item;
            Func<WorldObject, bool> passesThrough = isChoice ? null : _isPlayer;
            if (isSpell && _targeting.Spell.Offensive && !alt) passesThrough = _isOfParty;
            return _world.SleeperFor(_world.World.ObjectUnder(point, passesThrough, isChoice ? _isTarget : null, IsFinger));
        }

        /// <summary>A click of the aim found no target: what is there says why, if it is that nothing ails it.</summary>
        public void Refuse(Vector3 point)
        {
            WorldObject refused = _world.SleeperFor(_world.World.ObjectUnder(point, isFinger: IsFinger));
            if (refused) _world.RefuseAimAt(refused);
        }

        private bool Takes(WorldObject target)
        {
            if (_targeting.Mode == AimMode.Item) return _world.CanAimItemAt(target);
            if (!_targeting.TakesGround) return _world.CanAimSpellAt(target, _alt);

            // A spell for a place lands where the thing stands, if the place will do (sub_4F2680, 0x4F2680). It asks about
            // the thing itself only when it is for things as well.
            SpellTargetParameters mask = _targeting.Spell.StageTargets[(int)SpellStage.Begin];
            if (mask == null) return true;
            const ulong forThings = SpellTargetFlags.Object | SpellTargetFlags.ObjRadius | SpellTargetFlags.Self;
            return ((mask.Flags & forThings) == 0 || _world.CanAimSpellAt(target, _alt)) && !SpellTargets.Fills(mask.Flags, target);
        }
    }
}
