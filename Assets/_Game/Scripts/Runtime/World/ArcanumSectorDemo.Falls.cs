using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // Bodies on the ground. AG_KNOCK_DOWN (0x5AD1D0) plays the fall, waits 200 ms and gets up, unless the critter is
    // unconscious: that one lies until its fatigue is back (critter_fatigue_timeevent_process, critter.c:1347).
    // critter_fatigue_damage_set (0x45D5A0) starts the same fall for everybody who passes out.
    public partial class ArcanumSectorDemo
    {
        private const float LyingSeconds = 0.2f;
        private const int AnimFallDown = 7, AnimGetUp = 8, GetUpCost = 5;

        private void TickFalls(float dt)
        {
            if (!_sim || !_worldReady) return;
            Critter player = LocalCritter;
            TickFall(player, dt);
            IReadOnlyList<Critter> critters = _sim.Critters;
            for (int i = critters.Count - 1; i >= 0; i--)
                if (i < critters.Count && critters[i] != player) TickFall(critters[i], dt);
        }

        private void TickFall(Critter critter, float dt)
        {
            WorldObject body = critter?.Body;
            if (!body || body.IsDead || body.Off || CombatStats.IsDead(critter)) return;
            CritterStatus status = critter.Status;
            status.Tick(dt);
            bool unconscious = CombatStats.IsUnconscious(critter);
            if (status.HeldDown && !unconscious && !status.IsProne)
            {
                if (!status.SeenStanding) HoldDown(body); // loaded in its pose
                else if (!body.TryGetComponent(out SpriteFrameAnimator pose) || !pose.IsLying) status.HeldDown = false;
                return;
            }
            status.HeldDown = false; // whoever passes out in the pose gets up on coming to
            if (!unconscious && !status.IsProne && status.RiseTime <= 0f)
            {
                status.SeenStanding = true;
                return;
            }

            SpriteFrameAnimator animator = body.GetComponent<SpriteFrameAnimator>();
            bool lying = animator && animator.IsLying;
            if (!lying && (unconscious || (!status.SeenStanding && status.IsProne)))
            {
                float left = status.ProneTime;
                lying = KnockDown(body, instant: !status.SeenStanding);
                if (!unconscious) status.ProneTime = left; // a knock-down saved half way
                status.SeenStanding = true;
                return;
            }
            if (!lying)
            {
                if (!status.IsProne) status.RiseTime = 0f; // on its feet
                return;
            }
            if (unconscious) status.ProneTime = Mathf.Max(status.ProneTime, status.RiseTime);
            else if (status.ProneTime <= status.RiseTime) GetUp(critter, animator);
        }

        /// <summary><c>anim_goal_knockdown</c> (0x435A90): a body that lies already does not fall again.</summary>
        private bool KnockDown(WorldObject body, bool instant = false)
        {
            if (!body || body.IsDead || body.EnsureCritter() == null) return false;
            SpriteFrameAnimator animator = body.GetComponent<SpriteFrameAnimator>();
            if (animator && animator.IsLying) return true;
            WarpSpellTarget(body, LiveTileOf(body)); // cancel cached movement goals
            if (!TryLoadCombatAnim(PoseArt(body, AnimFallDown), out Sprite[] frames, out float fps) || frames.Length == 0) return false;
            if (!animator) animator = body.gameObject.AddComponent<SpriteFrameAnimator>();
            float rise = TryLoadCombatAnim(PoseArt(body, AnimGetUp), out Sprite[] up, out float upFps) && up != null
                ? up.Length / Mathf.Max(1f, upFps) : 0f;
            CritterStatus status = body.Critter.Status;
            status.RiseTime = Mathf.Max(rise, 0.01f);
            status.Knockdown((instant ? 0f : frames.Length / Mathf.Max(1f, fps)) + LyingSeconds + status.RiseTime);
            animator.Fall(frames, fps, instant);
            return true;
        }

        /// <summary><c>anim_goal_make_knockdown</c> (anim.c:14487): only the pose. Nothing counts down, nobody gets up
        /// by itself, and whatever the critter does next takes the pose's place.</summary>
        private void HoldDown(WorldObject body)
        {
            CritterStatus status = body.Critter.Status;
            status.SeenStanding = true;
            SpriteFrameAnimator animator = body.GetComponent<SpriteFrameAnimator>();
            if (!animator) animator = body.gameObject.AddComponent<SpriteFrameAnimator>();
            status.HeldDown = true;
            if (animator.IsLying) return;
            if (!TryLoadCombatAnim(PoseArt(body, AnimFallDown), out Sprite[] frames, out float fps) || frames.Length == 0)
            {
                status.HeldDown = false;
                return;
            }
            WarpSpellTarget(body, LiveTileOf(body)); // cancel cached movement goals
            animator.Fall(frames, fps, instant: true, posed: true);
        }

        // The clip the killing blow asked for, once. The engine's Violence Filter leaves only the fall (0x42BC10).
        private int TakeDeathClip(WorldObject body)
        {
            CritterStatus status = body.Critter?.Status;
            int clip = status?.DeathClip ?? 0;
            if (status != null) status.DeathClip = 0;
            return clip == 0 || Gameplay.ViolenceFilter ? AnimFallDown : clip;
        }

        // AG_DYING (0x5A93D0): the fall, the pool of blood under the fallen body, then whatever waits for the end.
        private void FallDead(WorldObject body, int clip, System.Action onDone)
        {
            SpriteFrameAnimator animator = LayOutDead(body, clip, out int facing);
            CombatAnim.PlayDeath(animator, this, body.ArtId, facing, () =>
            {
                LieFlat(body);
                LayPoolOfBlood(body);
                onDone?.Invoke();
            });
        }

        // 0x42FF40, the end of the dying goal: a fallen body no longer blocks and goes under all that stands.
        private void LieFlat(WorldObject body)
        {
            if (!body || !body.IsDead) return;
            body.ObjectFlags |= WorldObject.Flat | WorldObject.NoBlock;
            Relist(body);
        }

        // A body that lies down goes under all that stands, one that gets up comes out again. The player is on no list.
        private void Relist(WorldObject body)
        {
            _map.State?.Relist(body);
            if (body == _playerObject) DrawOrder.Put(body, LiveTileOf(body), PixelsPerUnit, _map.State);
        }

        // Who comes dead from the map or from a save lies in the last frame of the death that the art id names.
        private void LayCorpse(WorldObject body)
        {
            CombatAnim.SetCorpse(AnimatorOf(body), this, body.ArtId, CritterArtResolver.RotationOf(body.ArtId));
            LieFlatFromOldSave(body);
        }

        // A critter made with a standing art of one frame has no animator.
        private static SpriteFrameAnimator AnimatorOf(WorldObject body)
        {
            SpriteFrameAnimator animator = body.GetComponent<SpriteFrameAnimator>();
            return animator ? animator : body.gameObject.AddComponent<SpriteFrameAnimator>();
        }

        // Saves made before a death set these flags hold neither. The shipped corpses all have OF_NO_BLOCK, and
        // the few without OF_FLAT are drawn among the standing.
        private void LieFlatFromOldSave(WorldObject body)
        {
            if ((body.ObjectFlags & WorldObject.NoBlock) == 0) LieFlat(body);
        }

        // The art id keeps the death and the way the body lies, as the engine's current art does: it is what a save
        // and a map loaded again show the corpse by.
        private static SpriteFrameAnimator LayOutDead(WorldObject body, int clip, out int facing)
        {
            SpriteFrameAnimator animator = AnimatorOf(body);
            facing = CombatAnim.FacingOf(body, animator);
            body.ArtId = CritterArtResolver.WithAnimRotation(body.ArtId, clip, facing);
            if (body.Critter != null) body.Critter.Status.HeldDown = false;
            return animator;
        }

        // AGbeginGetUpAnim (0x42E590). In turn-based combat only the critter whose turn it is plays the clip, for
        // five points (0x42E5F4; arcanum-ce has the test the other way round). Everybody else, and whoever is
        // stunned or paralysed, is on its feet at once.
        private void GetUp(Critter critter, SpriteFrameAnimator animator)
        {
            WorldObject body = critter.Body;
            bool plays = CombatStats.IsActive(critter)
                && (!Combat.TurnBasedActive || (Combat.Current == critter && Combat.TrySpend(critter, GetUpCost)));
            critter.Status.RiseTime = 0f;
            if (plays && TryLoadCombatAnim(PoseArt(body, AnimGetUp), out Sprite[] frames, out float fps) && frames != null && frames.Length > 1)
            {
                animator.Rise(frames, fps, Stand);
                return;
            }
            critter.Status.ProneTime = 0f;
            Stand();

            void Stand()
            {
                if (!body || body.IsDead) return;
                if (!animator.ReturnToStance() && TryLoadCombatAnim(PoseArt(body, 0), out Sprite[] idle, out float idleFps))
                    animator.SetClip(idle, idleFps);
            }
        }

        private static uint PoseArt(WorldObject body, int anim)
            => CritterArtResolver.WithAnimRotation(body.ArtId, anim, CombatAnim.FacingOf(body, body.GetComponent<SpriteFrameAnimator>()));
    }
}
