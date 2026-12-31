using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        /// <summary>Takes the item out of the pack to be thrown: it rides on the pointer until the next click.</summary>
        public bool BeginThrowTargeting(WorldObject item, int quantity = 0)
        {
            if (!Player || !item || !(Player.Inventory?.Contains(item) ?? false) || (item.ItemFlags & 0x20) != 0
                || quantity < 0 || quantity > ItemRules.StackSize(item)
                || !Combat.IsTurn(LocalCritter) || !CombatStats.CanAct(LocalCritter)) return false;
            _targeting.AimThrow(item, quantity);
            UI.FloatingText.Spawn(Player.transform.position + Vector3.up * FloatTextHeight,
                _texts.Own("Choose where to throw %1", item.DisplayName), Color.white);
            return true;
        }

        public bool ThrowSelectedItemAt(Vector2Int tile)
        {
            WorldObject item = _targeting.Mode == AimMode.Throw ? _targeting.Item : null;
            int quantity = _targeting.Quantity;
            _targeting.Cancel();
            return item && TryThrowItem(Player, item, tile, false, quantity);
        }

        internal bool IsWeaponActionPending(WorldObject actor) => actor && _map.WeaponFlights.ContainsKey(actor);

        // 0x4377C0. Five slots per basic prototype, keys start at 1 with a stride of 10.
        // The second call really uses offset 5 (0x437929), the next block's first entry.
        internal static int HitEffectKey(int prototype, bool secondary) => WeaponFxKey(prototype, secondary ? 11 : 4);

        private static int WeaponFxKey(int prototype, int slot)
        {
            int block = prototype - BasicPrototypeOffset - 6029;
            return block < 0 || block >= 150 ? -1 : block * 10 + slot;
        }

        // Samples of its path that the missile of this thing does at a time, "Proj Speed" in the data.
        private int StrideOf(WorldObject source)
        {
            int stride = source && source.Type == ObjectType.Weapon ? _tables.WeaponVisuals?.ProjectileSpeed(WeaponFxKey(source.PrototypeNumber, 3)) ?? 0 : 0;
            return stride > 0 ? stride : SpellVfx.DefaultStride;
        }

        /// <summary>Shows a missile on its way. Without pictures, as in the tests, it is there at once.</summary>
        /// <param name="artId">Turned the way it flies (<see cref="MissileArt"/>).</param>
        /// <param name="source">The weapon, or what was thrown; none for the arrow of a trap.</param>
        /// <param name="advance">Takes the flight on to so many samples of its path. True when it is over.</param>
        private void ShowMissile(WeaponProjectile flight, uint artId, WorldObject source, Func<int, bool> advance, Action onArrive)
        {
            if (_vfx == null)
            {
                advance(int.MaxValue);
                onArrive?.Invoke();
                return;
            }

            // anim_goal_projectile (0x435870), combat_create_projectile (0x4B24F0)
            bool isWeapon = source && source.Type == ObjectType.Weapon;
            bool shines = isWeapon && ((source.WeaponData?.Flags ?? 0) & TransparentMissile) != 0;
            string path = _pictures.Find(artId);
            (Sprite[] frames, _) = path != null && _vfs.Exists(path)
                ? _objects.Animation(path, CritterArtResolver.RotationOf(artId), CritterArtResolver.PaletteOf(artId)) : (null, 0f);
            _vfx.Missile(frames, shines ? _materials.Additive : _materials.AtFeet, StrideOf(source), Fly, onArrive);

            bool Fly(SpriteRenderer picture, int samples)
            {
                if (advance(samples)) return true;
                picture.transform.localScale = Vector3.one * flight.Scale;
                PutMissile(picture, flight.PlaceAt(PixelsPerUnit));
                return false;
            }
        }

        private void PutMissile(SpriteRenderer picture, Vector3 at)
            => picture.forceRenderingOff = _map.Houses.IsCovered(DrawOrder.Put(picture, at, _map.State));

        private bool PlayWeaponHitVisual(WorldObject source, WorldObject target)
        {
            if (!source || source.Type != ObjectType.Weapon || !target || _vfx == null || _vfs == null) return false;
            int key = HitEffectKey(source.PrototypeNumber, false);
            if (key < 0) return false;
            if (!PlayHitFx(target, _tables.WeaponVisuals?.ResolveKey(key), 2)) return false;
            PlayHitFx(target, _tables.WeaponVisuals?.ResolveKey(HitEffectKey(source.PrototypeNumber, true)), 0, stack: true);
            return true;
        }

        private void DrawBlood(WorldObject target, DamageType channel, int hitPoints)
        {
            if (!target || _vfx == null || _vfs == null) return;
            int row = BloodSplash.Row(channel, hitPoints, target.CritterFlags, target.SpellFlags, Gameplay.ViolenceFilter);
            PlayHitFx(target, _tables.BloodVisuals?.ResolveKey(row), 3);
        }

        private bool PlayHitFx(WorldObject target, SpellFx fx, int limit, bool stack = false)
        {
            if (fx?.ArtPath == null || !_vfx.CanAddHit(target.transform, fx, limit)) return false;
            (Sprite[] frames, float fps) = ResolveFx(fx);
            (Sprite[] back, float backFps) = ResolveSpellArt(fx.BackArtPath, fx.Palette);
            return _vfx.PlayFx(target.transform.position, Color.white, fx, frames, fps, back, backFps,
                target.transform, fx.Loops, stack: stack) != null;
        }

        // combat_process_ranged_attack rolls once on release. Expert bowmen launch two missiles
        // carrying those flags. Damage and the victim's response belong to each missile's arrival.
        internal bool TryWeaponAttack(WorldObject attacker, WorldObject target, Weapon weapon,
            SpriteFrameAnimator anim, int facing, Action onDone = null, Func<bool> canRepeat = null,
            HitLocation location = HitLocation.Torso)
        {
            if (!attacker || !target || target.IsDead || !anim || anim.IsPlayingOnce || weapon == null
                || IsWeaponActionPending(attacker)) return false;
            Critter actor = attacker.EnsureCritter();
            Critter victim = target.EnsureCritter();
            if ((victim == null && !ObjectBreakage.IsWeaponTarget(target)) || !CombatStats.CanAttack(actor)) return false;
            WorldObject item = weapon.SourceItem;
            if (item && ((item.WeaponData?.Flags ?? 0) & 0x200) != 0 && (item.ItemFlags & 0x20) == 0)
            {
                if (attacker == Player)
                    item = attacker.Inventory.Find(other => other && other != item && Hotkeys.IsSameItem(other, item)) ?? item;
                bool accepted = TryThrowItem(attacker, item, target.Tile, removeOnOrder: true);
                onDone?.Invoke();
                return accepted;
            }

            bool projectile = weapon.IsRanged && (weapon.MissileAid >= 0 || weapon.Skill == WeaponSkill.Throwing);
            int flags = item ? item.WeaponData?.Flags ?? 0 : 0;
            int loudness = (flags & 1) != 0 ? 15 : (flags & 2) != 0 ? 2 : 8;
            int missiles = 0;
            bool finished = false;
            bool Spend()
            {
                if (!Combat.TrySpend(actor, CombatAction.AttackCost(weapon, actor))) return false;
                NotifyWornItems(attacker, target, CombatScriptCallbacks.ParentAttacking);
                NotifySwing(attacker, target);
                RecordCombatAction(attacker, weapon.IsRanged ? "shoot" : "attack", target, LiveTileOf(target), item ? item.PrototypeNumber : 0);
                return true;
            }
            void FinishMissile()
            {
                missiles--;
                if (missiles == 0)
                {
                    _map.WeaponFlights.Remove(attacker);
                    if (finished) onDone?.Invoke();
                }
            }
            void Impact(WorldObject struck, AttackResult roll, bool accidental)
            {
                if (!attacker || !struck) return;
                Critter defender = struck.EnsureCritter();
                if (defender == null)
                {
                    if (projectile && !accidental) NotifyFollowerCombatFocus(attacker, struck);
                    if (!attacker || !struck) return;
                    CombatScriptCallbacks.AttackResolved(attacker, struck, item, roll.Hit, roll.Critical);
                    if (roll.Hit && roll.Critical && attacker == Player && struck)
                        TauntPcCritical(attacker, struck, false);
                    if (roll.Hit) DamageWeaponObstacle(attacker, struck, weapon);
                    if (struck) RecordCombatAction(attacker, "hit", struck, LiveTileOf(struck));
                    return;
                }
                if (projectile && struck != attacker && !struck.IsDead) RespondToAttack(attacker, struck, loudness, accidental);
                if (!struck) return;
                bool wasDead = struck.IsDead;
                CombatAction.Outcome result = CombatAction.ApplyAttack(actor, defender, weapon, roll);
                PublishAttack(attacker, struck, weapon, result.Hit, result.Critical);
                RecordCombatAction(attacker, result.Hit ? "hit" : "miss", struck, LiveTileOf(struck));
                if (!wasDead && result.TargetDied) KillCritter(struck, attacker, animate: true);
            }
            void Release()
            {
                if (!attacker) return;
                // AG_ATTEMPT_ATTACK asks for the reach a second time before the blow falls, and ends without it (0x5A7DD0, state 13).
                if (!InReach()) { anim.InterruptAttack(); return; }
                if (target.IsDead || !CombatStats.CanAttack(actor)) return;
                // combat.c:812: only the release finds the magazine empty. The swing and its points are spent.
                bool fired = Ammunition.TryConsume(attacker, weapon, NotifyObjectConsumed, CaptureItemLocation);
                _events?.Combat.RaiseWeaponReleased(attacker, weapon, fired);
                if (!fired)
                {
                    RecordCombatAction(attacker, "empty", target, LiveTileOf(target), item ? item.PrototypeNumber : 0);
                    if (attacker.Type == ObjectType.Npc) attacker.NpcFlags |= SwitchWeaponFlags;
                    else SwitchPlayerWeapon(attacker, target);
                    return;
                }
                Vector2Int start = LiveTileOf(attacker), aim = LiveTileOf(target);
                // combat.c:793–864. A direct strike alerts its intended victim before a
                // blocker can intercept it. A projectile alerts only the actor it strikes.
                Backstab backstab = BackstabOn(attacker, target, weapon, item);
                bool turnedOut = target.Type == ObjectType.Npc && Interaction.IsAsleep(target);
                if (turnedOut)
                {
                    WakeUp(target);
                    turnedOut = target && !Interaction.IsAsleep(target);
                }
                if (!projectile)
                {
                    if (victim != null) RespondToAttack(attacker, target, loudness);
                    else NotifyFollowerCombatFocus(attacker, target);
                }
                if (!attacker || !target || target.IsDead) return;
                WorldObject aimedTarget = target;
                if (weapon.IsRanged && _map.State != null)
                {
                    SpellGeometry.Trace(start, aim, _map.State.ObjectsAt, target, true, true, out _, out WorldObject blocker);
                    if (blocker) aimedTarget = blocker;
                }
                Critter defender = aimedTarget.EnsureCritter();

                AttackResult roll = defender != null
                    ? CombatMath.ResolveAttack(actor, defender, weapon, aimed: location != HitLocation.Torso, aimLocation: location, rollDamage: false,
                        targetUnaware: IsUnawareTarget(aimedTarget, attacker), backstab: backstab,
                        turnedOutOfBed: turnedOut)
                    : CombatMath.ResolveObjectAttack(actor, weapon, location, CriticalRules.Rng);
                if (defender != null && location != HitLocation.Torso)
                    RecordCombatAction(attacker, "aim", aimedTarget, aim, (int)roll.Location);
                if (roll.Dodged)
                {
                    FloatOver(aimedTarget, _texts.Combat(LineDodge), Color.white);
                    RecordCombatAction(aimedTarget, "dodge", attacker, LiveTileOf(aimedTarget));
                }
                if (!roll.Hit && roll.Critical)
                {
                    // combat_process_crit_miss: the blow, or each missile, lands on the one who dealt it.
                    CriticalRules.TurnOnAttacker(ref roll, actor, weapon);
                    RecordCombatAction(attacker, "fumble", aimedTarget, start);
                    for (int i = projectile ? WeaponProjectile.MissileCount(weapon, actor) : 1; i > 0 && attacker && !attacker.IsDead; i--)
                        Impact(attacker, roll, false);
                    return;
                }
                if (!projectile)
                {
                    Impact(aimedTarget, roll, aimedTarget != target);
                    return;
                }
                bool groundTarget = !roll.Hit && weapon.Skill == WeaponSkill.Throwing && !weapon.Boomerangs;
                if (groundTarget)
                {
                    int scatter = Mathf.Min(CombatGeometry.TileDistance(start, aim), (20 - Advancement.SkillLevel(actor, BasicSkill.Throwing)) / 5 + 1);
                    aim += IsoProjection.DirDelta[UnityEngine.Random.Range(0, 8)] * scatter;
                    aimedTarget = null;
                }
                int count = WeaponProjectile.MissileCount(weapon, actor);
                missiles += count;
                _map.WeaponFlights[attacker] = missiles;
                for (int i = 0; i < count; i++) Launch(aimedTarget, aim, start, roll, groundTarget);
            }
            void Launch(WorldObject aimedTarget, Vector2Int aim, Vector2Int start, AttackResult release, bool groundTarget)
            {
                var flight = new WeaponProjectile(start, aim, weapon.Range, attacker, aimedTarget, release.Hit, groundTarget);
                Func<WorldObject, Vector2Int> liveTile = LiveTileOf;
                Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt = _map.State.SightObjectsAt;
                Func<bool> intercept = Intercept;
                uint art = MissileArt.Turn(weapon.MissileAid >= 0 ? (uint)weapon.MissileAid : weapon.ItemArtId,
                    MissileArt.Direction(aim.x - start.x, aim.y - start.y));
                void Arrive()
                {
                    if (!attacker) { FinishMissile(); return; }
                    WorldObject struck = flight.Struck;
                    Vector2Int at = struck ? LiveTileOf(struck) : flight.Tile;
                    if (struck)
                    {
                        release.Hit = true;
                        if (flight.Diverted) { release.Critical = false; release.Location = HitLocation.Torso; }
                        Impact(struck, release, flight.Diverted || struck != target);
                    }
                    else
                    {
                        bool hitTile = !flight.Expired;
                        if (item)
                        {
                            RunAttachedScript(attacker, item, hitTile ? Sap.Hit : Sap.Miss, aimedTarget);
                            if (release.Critical && item && item.Type == ObjectType.Weapon)
                                RunAttachedScript(attacker, item, hitTile ? Sap.CriticalHit : Sap.CriticalMiss, aimedTarget);
                        }
                        if (aimedTarget && !hitTile) PublishAttack(attacker, aimedTarget, weapon, false, release.Critical);
                        RecordCombatAction(attacker, hitTile ? "hit" : "miss", aimedTarget, at);
                    }
                    if (item) InvokeThrownItemTriggers(attacker, item, at);
                    if (weapon.Boomerangs && attacker) ComeBack();
                    else FinishMissile();
                }
                // To where the thrower stands now, with the picture of the way out.
                void ComeBack()
                {
                    WeaponProjectile back = flight.Back(LiveTileOf(attacker), StrideOf(item));
                    ShowMissile(back, art, item, samples => back.Advance(samples, liveTile, objectsAt, intercept), FinishMissile);
                }
                ShowMissile(flight, art, item, samples => flight.Advance(samples, liveTile, objectsAt, intercept), Arrive);
            }
            // 0x429960
            bool InReach() => target && !target.Off && (target.ObjectFlags & 3) == 0
                && CombatGeometry.InAttackRange(LiveTileOf(attacker), LiveTileOf(target), weapon.Range, IsWalkable);
            // The weapon may have been dropped, broken or destroyed by the last blow.
            bool StillHeld() => ReferenceEquals(item, null) || (item && item.InvLocation == WeaponResolver.WeaponSlot
                && (attacker.Inventory?.Contains(item) ?? false));
            bool Repeat() => !Combat.TurnBasedActive && !weapon.Boomerangs && attacker && StillHeld() && target && !target.IsDead
                && !ObjectBreakage.IsBusted(target) && CombatStats.CanAttack(actor) && Ammunition.Has(attacker, weapon) && (canRepeat?.Invoke() ?? false) && InReach();
            void Finish()
            {
                finished = true;
                if (missiles == 0) onDone?.Invoke();
            }
            uint art = attacker == Player && _playerCtrl ? _playerCtrl.Body.ArtId : attacker.ArtId;
            return CombatAnim.PlayAttack(anim, this, art, facing, actor, weapon, Release, Finish, target, Repeat, Spend);
        }

        // ai_switch_weapon (0x4ADFF0): ONF_CHECK_WEAPON, ONF_LOOK_FOR_WEAPON and ONF_LOOK_FOR_AMMO.
        private const int SwitchWeaponFlags = 0x0A000080;

        private const int TransparentMissile = 0x20; // OWF_TRANS_PROJECTILE

        private static bool Intercept() => UnityEngine.Random.Range(0, 3) == 0;
    }
}
