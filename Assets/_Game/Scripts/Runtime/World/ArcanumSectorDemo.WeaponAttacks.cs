using System;
using System.Collections.Generic;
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
        private readonly Dictionary<WorldObject, int> _weaponFlights = new Dictionary<WorldObject, int>();

        private WorldObject _selectedThrowItem;
        private int _selectedThrowQuantity;
        public bool IsTargetingThrow => _selectedThrowItem;

        /// <summary>The item taken out of the pack to be thrown: it rides on the pointer.</summary>
        public WorldObject ThrowItemInHand => _selectedThrowItem;

        public bool BeginThrowTargeting(WorldObject item, int quantity = 0)
        {
            if (!Player || !item || !(Player.Inventory?.Contains(item) ?? false) || (item.ItemFlags & 0x20) != 0
                || quantity < 0 || quantity > StackSize(item)
                || !Combat.IsTurn(LocalCritter) || !CombatStats.CanAct(LocalCritter)) return false;
            CancelSpellTargeting();
            _selectedThrowItem = item;
            _selectedThrowQuantity = quantity;
            UI.FloatingText.Spawn(Player.transform.position + Vector3.up * FloatTextHeight,
                "Choose where to throw " + item.DisplayName, Color.white);
            return true;
        }

        public bool ThrowSelectedItemAt(Vector2Int tile)
        {
            WorldObject item = _selectedThrowItem;
            _selectedThrowItem = null;
            return item && TryThrowItem(Player, item, tile, false, _selectedThrowQuantity);
        }

        internal bool IsWeaponActionPending(WorldObject actor) => actor && _weaponFlights.ContainsKey(actor);

        private SpellEyeCandyResolver _weaponHitFx;
        private Formats.Text.MesFile _combatMessages;

        // 0x4377C0. Five slots per basic prototype, keys start at 1 with a stride of 10.
        // The second call really uses offset 5 (0x437929), the next block's first entry.
        internal static int HitEffectKey(int prototype, bool secondary)
        {
            int block = prototype - BasicPrototypeOffset - 6029;
            if (block < 0 || block >= 150) return -1;
            return block * 10 + (secondary ? 11 : 4);
        }

        private bool PlayWeaponHitVisual(WorldObject source, WorldObject target)
        {
            if (!source || source.Type != ObjectType.Weapon || !target || _vfx == null || _vfs == null) return false;
            int key = HitEffectKey(source.PrototypeNumber, false);
            if (key < 0) return false;
            _weaponHitFx ??= new SpellEyeCandyResolver(null, LoadMesIfExists("rules/weaponeyecandy.mes"),
                LoadMesIfExists("art/eye_candy/eye_candy.mes"));
            if (!Play(_weaponHitFx.ResolveKey(key), false)) return false;
            Play(_weaponHitFx.ResolveKey(HitEffectKey(source.PrototypeNumber, true)), true);
            return true;

            bool Play(SpellFx fx, bool stack)
            {
                if (fx?.ArtPath == null || !_vfx.CanAddHit(target.transform, fx, stack ? 0 : 2)) return false;
                (Sprite[] frames, float fps) = ResolveFx(fx);
                (Sprite[] back, float backFps) = ResolveSpellArt(fx.BackArtPath, fx.Palette);
                return _vfx.PlayFx(target.transform.position, Color.white, fx, frames, fps, back, backFps,
                    target.transform, fx.Loops, lightSprite: SpellLightSprite(fx), stack: stack) != null;
            }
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
            if ((victim == null && !ObjectBreakage.IsWeaponTarget(target)) || !CombatStats.CanAttack(actor) || !Ammunition.Has(attacker, weapon)) return false;
            WorldObject item = weapon.SourceItem;
            if (item && ((item.WeaponData?.Flags ?? 0) & 0x200) != 0 && (item.ItemFlags & 0x20) == 0)
            {
                if (attacker == Player)
                    item = attacker.Inventory.Find(other => other && other != item && other.PrototypeNumber == item.PrototypeNumber) ?? item;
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
                    _weaponFlights.Remove(attacker);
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
                    if (roll.Hit) DamageWeaponObstacle(attacker, struck, weapon, roll.Critical);
                    if (struck) RecordCombatAction(attacker, "hit", struck, LiveTileOf(struck));
                    return;
                }
                if (projectile && !struck.IsDead) RespondToAttack(attacker, struck, loudness, accidental);
                if (!struck) return;
                bool wasDead = struck.IsDead;
                CombatAction.Outcome result = CombatAction.ApplyAttack(actor, defender, weapon, roll);
                PublishAttack(attacker, struck, weapon, result.Hit, result.Critical);
                RecordCombatAction(attacker, result.Hit ? "hit" : "miss", struck, LiveTileOf(struck));
                if (!wasDead && result.TargetDied) KillCritter(struck, attacker, animate: true);
            }
            void Release()
            {
                if (!attacker || !target || target.IsDead || !CombatStats.CanAttack(actor) || !Ammunition.TryConsume(attacker, weapon, NotifyObjectConsumed, CaptureItemLocation)) return;
                Vector2Int start = LiveTileOf(attacker), aim = LiveTileOf(target);
                // combat.c:793–864. A direct strike alerts its intended victim before a
                // blocker can intercept it. A projectile alerts only the actor it strikes.
                Backstab backstab = BackstabOn(attacker, target, weapon, item);
                bool turnedOut = target.Type == ObjectType.Npc && IsAsleep(target);
                if (turnedOut)
                {
                    WakeUp(target);
                    turnedOut = target && !IsAsleep(target);
                }
                if (!projectile)
                {
                    if (victim != null) RespondToAttack(attacker, target, loudness);
                    else NotifyFollowerCombatFocus(attacker, target);
                }
                if (!attacker || !target || target.IsDead) return;
                WorldObject aimedTarget = target;
                if (weapon.IsRanged && _worldState != null)
                {
                    SpellGeometry.Trace(start, aim, _worldState.ObjectsAt, target, true, true, out _, out WorldObject blocker);
                    if (blocker) aimedTarget = blocker;
                }
                Critter defender = aimedTarget.EnsureCritter();

                AttackResult roll = defender != null
                    ? CombatMath.ResolveAttack(actor, defender, weapon, aimed: location != HitLocation.Torso, aimLocation: location, rollDamage: false,
                        targetUnaware: IsUnawareTarget(aimedTarget, attacker), backstab: backstab,
                        turnedOutOfBed: turnedOut)
                    : new AttackResult { Hit = true, Location = HitLocation.Torso, Damage = new int[Weapon.DamageTypeCount] };
                if (defender != null && location != HitLocation.Torso)
                    RecordCombatAction(attacker, "aim", aimedTarget, aim, (int)roll.Location);
                if (roll.Dodged)
                {
                    _combatMessages ??= ReadMes("mes/combat.mes");
                    string message = _combatMessages?.Get(11);
                    if (message != null) UI.FloatingText.Spawn(aimedTarget.transform.position + Vector3.up * FloatTextHeight, message, Color.white);
                    RecordCombatAction(aimedTarget, "dodge", attacker, LiveTileOf(aimedTarget));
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
                _weaponFlights[attacker] = missiles;
                for (int i = 0; i < count; i++) Launch(aimedTarget, aim, start, roll, groundTarget);
            }
            void Launch(WorldObject aimedTarget, Vector2Int aim, Vector2Int start, AttackResult release, bool groundTarget)
            {
                var flight = new WeaponProjectile(start, aim, weapon.Range, attacker, aimedTarget, release.Hit, groundTarget);
                Func<WorldObject, Vector2Int> liveTile = LiveTileOf;
                Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt = _worldState.ObjectsAt;
                Func<bool> intercept = Intercept;
                Vector3 height = Vector3.up * 0.4f;
                Vector3 end = IsoProjection.TileToWorld(flight.End.x, flight.End.y, PixelsPerUnit) + height;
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
                    if (weapon.Boomerangs && attacker)
                        FireProjectile(weapon.MissileAid, IsoProjection.TileToWorld(at.x, at.y, PixelsPerUnit) + height,
                            attacker.transform.position + height, weapon.ItemArtId, FinishMissile);
                    else FinishMissile();
                }
                FireProjectile(weapon.MissileAid, attacker.transform.position + height, end, weapon.ItemArtId, Arrive,
                    progress => flight.Advance(progress, liveTile, objectsAt, Player, intercept));
            }
            bool Repeat() => !Combat.TurnBasedActive && !weapon.Boomerangs && attacker && target && !target.IsDead
                && !target.Off && (target.ObjectFlags & 3) == 0 && !ObjectBreakage.IsBusted(target)
                && CombatStats.CanAttack(actor) && Ammunition.Has(attacker, weapon) && (canRepeat?.Invoke() ?? false)
                && CombatGeometry.InAttackRange(attacker == Player ? PlayerTile : attacker.Tile, target == Player ? PlayerTile : target.Tile, weapon.Range, IsWalkable);
            void Finish()
            {
                finished = true;
                if (missiles == 0) onDone?.Invoke();
            }
            uint art = attacker == Player && _playerCtrl ? _playerCtrl.CombatArt : attacker.ArtId;
            return CombatAnim.PlayAttack(anim, this, art, facing, actor, weapon, Release, Finish, target, Repeat, Spend);
        }

        private static bool Intercept() => UnityEngine.Random.Range(0, 3) == 0;
    }
}
