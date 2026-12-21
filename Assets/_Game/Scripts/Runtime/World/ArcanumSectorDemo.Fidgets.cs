using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Sound;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // Idle fidgets (anim.c 0x4300D0-0x430460): every four real seconds one creature in view that stands
    // with nothing to do plays its standing art through once and makes its fidget sound. Between
    // fidgets a standing creature shows its first frame — the standing art is not a loop. Humanoid
    // bodies have a one-frame stand, so what is seen fidgeting are animals, monsters and about half the
    // unique NPCs.
    //
    // Not as retail, on purpose (documentation_unity/gameplay-options.md): in retail the timer is armed once per
    // run of the program and does not arm itself again when it fires during turn-based combat or under
    // the main menu, nor after a load — from then on nothing fidgets until the game is restarted. Here
    // such a firing is skipped and the timer goes on.
    public sealed partial class ArcanumSectorDemo
    {
        private const float FidgetSeconds = 4f;                 // anim.c:11304
        private const int FidgetBlockers = 0x20 | 0x40;         // OCF_STUNNED | OCF_PARALYZED
        private const uint FidgetStoned = 0x10000;              // OSF_STONED

        private readonly List<SpriteFrameAnimator> _fidgetCandidates = new List<SpriteFrameAnimator>();
        private readonly List<WorldObject> _fidgetOwners = new List<WorldObject>();
        private float _nextFidget;
        private WorldObject _lastFidgeter;

        // On real time: the engine's fidget event is not on the game clock.
        private void TickFidgets()
        {
            if (Time.unscaledTime < _nextFidget) return;
            _nextFidget = Time.unscaledTime + FidgetSeconds;
            if (Combat.TurnBasedActive || _menuHoldsTime) return; // skipped; retail would stop for good here
            PlayOneFidget();
        }

        /// <summary><c>anim_fidget_timeevent_process</c> (anim.c:11171, retail 0x4300D0): of the
        /// creatures in view that may fidget one is taken at random — never the one that fidgeted last,
        /// while there is another — and plays its standing art once. Returns it, or null.</summary>
        internal WorldObject PlayOneFidget()
        {
            CollectFidgeters();
            int count = _fidgetOwners.Count;
            if (count == 0) return null;
            if (count > 1)
            {
                int last = _fidgetOwners.IndexOf(_lastFidgeter);
                if (last >= 0)
                {
                    _fidgetOwners.RemoveAt(last);
                    _fidgetCandidates.RemoveAt(last);
                    count--;
                }
            }

            int pick = count > 1 ? RandomBetween(0, count - 1) : 0;
            WorldObject who = _fidgetOwners[pick];
            _lastFidgeter = who;
            _fidgetCandidates[pick].Fidget(() =>
            {
                // sfx_critter_sound(obj, CRITTER_SOUND_FIDGETING): the creature's sound set, entry 3.
                int sound = who ? SfxSelect.ObjectSound(who.SoundEffect, (int)CritterSound.Fidgeting) : -1;
                if (sound > 0) PlaySoundOn(sound, who);
            });
            return who;
        }

        // object_list_rect over the view + sub_4303D0 (anim.c:11285, retail 0x4303D0): a player or an NPC
        // that is switched on, alive, conscious, neither stunned, paralysed nor turned to stone, not in
        // combat mode, not the NPC being talked to, standing, with nothing else playing.
        private void CollectFidgeters()
        {
            _fidgetCandidates.Clear();
            _fidgetOwners.Clear();
            if (_worldState == null) return;
            IReadOnlyList<WorldObject> objects = _worldState.Objects;
            for (int i = 0; i < objects.Count; i++)
            {
                WorldObject obj = objects[i];
                if (!obj || (obj.Type != ObjectType.Npc && obj.Type != ObjectType.Pc)) continue;
                if (obj.Off || obj.IsDead || (obj.ObjectFlags & 1u) != 0 || obj == _dialogWith) continue;
                if ((obj.CritterFlags & (FidgetBlockers | CombatScriptCallbacks.CombatModeFlag)) != 0) continue;
                if ((obj.SpellFlags & FidgetStoned) != 0) continue;
                if (obj.Critter != null && CombatStats.IsUnconscious(obj.Critter)) continue;
                if (!IsTileOnScreen(LiveTileOf(obj))) continue;
                SpriteFrameAnimator animator = FidgetAnimatorOf(obj);
                if (!animator || !animator.CanFidget) continue;
                _fidgetCandidates.Add(animator);
                _fidgetOwners.Add(obj);
            }
        }

        private static SpriteFrameAnimator FidgetAnimatorOf(WorldObject obj)
        {
            if (obj.View && obj.View.TryGetComponent(out SpriteFrameAnimator onView)) return onView;
            return obj.TryGetComponent(out SpriteFrameAnimator own) ? own : null;
        }

        /// <summary>Fidgets for the console and probes: how many creatures in view could fidget now and
        /// who did last. <paramref name="action"/> "now" has the timer fire at once (it still respects
        /// turn-based combat and the main menu).</summary>
        public string DescribeFidgets(string action = "")
        {
            WorldObject played = null;
            bool held = Combat.TurnBasedActive || _menuHoldsTime;
            if (action == "now" && !held) played = PlayOneFidget();
            CollectFidgeters();
            return $"candidates={_fidgetOwners.Count} held={held} played={(played ? played.DisplayName?.Replace(' ', '_') : "none")}"
                + $" last={(_lastFidgeter ? _lastFidgeter.DisplayName?.Replace(' ', '_') : "none")}";
        }

        /// <summary>How a creature stands, for probes: on which frame, whether it is held still, whether
        /// it is fidgeting.</summary>
        public string DescribeStance(WorldObject obj)
        {
            SpriteFrameAnimator animator = obj ? FidgetAnimatorOf(obj) : null;
            return animator ? animator.Describe() : "no animator";
        }
    }
}
