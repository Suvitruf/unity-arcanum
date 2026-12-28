using System;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using UnityEngine;
using Random = System.Random;

namespace Arcanum.Runtime.Character
{
    /// <summary>World services required by skill.c's reusable skill invocation. Environment queries are
    /// explicit: unavailable environmental contributions are omitted, never replaced with invented values.</summary>
    public sealed class SkillActionEnvironment
    {
        public CharacterStory GamblingState;
        public Func<WorldObject, int?> Luminance;
        public Func<Vector2Int, int?> TileLuminance;
        public Func<Critter, Vector2Int, int> TileCoverPenalty;
        public Func<Critter, Critter, bool?> TargetUnaware;
        public Func<Critter, bool> HasDarkSight;
        public Func<Critter, WorldObject, int?> CoverPenalty;
        public Func<WorldObject, WorldObject, bool> TransferItem;
        public Func<Critter, Critter, WorldObject, int, bool> TransferGold;
        public Func<Critter, Critter, WorldObject, int, bool> TransferAmmo;
        public Action<WorldObject> ConsumeItem;
        public Action<Critter, Critter, WorldObject> CaughtStealing;
        public Func<WorldObject, bool> IsMagicalTrap;
        /// <summary>A lock that held was picked at: (who, what, failed).</summary>
        public Action<Critter, WorldObject, bool> LockAttempt;
        public Action<WorldObject, bool> SetLocked;

        /// <summary>object_locked_get — whether the lock holds now; without it the raw flag is read.</summary>
        public Func<WorldObject, bool> IsLocked;

        /// <summary>object_jammed_set(target, true).</summary>
        public Action<WorldObject> Jam;

        /// <summary>An open lock was picked shut.</summary>
        public Action<Critter, WorldObject> LockMade;

        /// <summary>trap_handle_disarm: what the roll does to the trap; it may overrule the roll.</summary>
        public TrapDisarm DisarmTrap;

        /// <summary>The disarm attempt is over (the interface reports it).</summary>
        public Action<Critter, WorldObject, bool> DisarmAttempt;

        /// <summary>For Prowling: the line from an observer to the prowler — −1 when something stands in
        /// it, else what lies along it is worth as cover.</summary>
        public Func<WorldObject, WorldObject, int> SightCover;

        /// <summary>skill.c's <c>steal_item_func</c> / <c>plant_item_output</c>: an item was reached for,
        /// to take it or to leave it (who, on whom, what, whether it changed hands).</summary>
        public Action<Critter, WorldObject, WorldObject, bool> TheftAttempt;

        /// <summary>skill.c's <c>no_repair_func</c>: the item has nothing to mend.</summary>
        public Action<Critter, WorldObject> NoRepair;

        /// <summary>skill.c's <c>repair_func</c>: an item was worked on (who, what, whether it came to anything).</summary>
        public Action<Critter, WorldObject, bool> RepairAttempt;

        public delegate void TrapDisarm(Critter source, WorldObject trap, ref bool success, ref bool critical);
    }

    public readonly struct SkillActionResult
    {
        public readonly bool Processed, Success, Critical;
        public readonly int Effectiveness, Difficulty;
        public SkillActionResult(bool processed, bool success, bool critical, int effectiveness, int difficulty)
        { Processed = processed; Success = success; Critical = critical; Effectiveness = effectiveness; Difficulty = difficulty; }
    }

    /// <summary>Native skill effectiveness, roll and noncombat payloads (skill.c:771,1276,1520–2598).
    /// The caller owns approach/AP/animation; this service works for both PCs and NPCs.</summary>
    public static class SkillActions
    {
        private const int HitLocation = 1, Distance = 2, Light = 4, Awareness = 8, Eyes = 128, Arms = 256, Legs = 512, Combat = 1024, Clamp95 = 2048;
        private static readonly int[] Flags =
        {
            Combat | Arms | Eyes | Awareness | Light | Distance | HitLocation,
            Clamp95 | Combat | Legs | Eyes,
            Combat | Arms | Eyes | Awareness | Light | HitLocation,
            Combat | Arms | Eyes | Awareness | Light | Distance | HitLocation,
            Clamp95 | Eyes, Clamp95 | Arms | Eyes | Awareness, Legs | Eyes | Awareness,
            Clamp95 | Eyes | Light, Clamp95 | Eyes, Clamp95, Clamp95 | Arms | Eyes,
            Clamp95, Clamp95 | Arms | Eyes,
            Combat | Arms | Eyes | Awareness | Light | Distance | HitLocation,
            Clamp95 | Arms | Eyes | Light, Clamp95 | Arms | Eyes | Light,
        };
        private static readonly int[] Contest = { 55, 66, 78, 91, 105, 120, 136, 153, 171, 190, 209, 227, 244, 260, 275, 289, 302, 314, 325 };
        private static readonly int[] WornPenalty = { 50, 30, 30, 30, 70, 70, 1000, 1000, 1000 };

        public static int Level(Critter actor, int skill) => skill < 12
            ? Advancement.SkillLevel(actor, (BasicSkill)skill) : Advancement.SkillLevel(actor, (TechSkill)(skill - 12));
        public static SkillTraining Training(Critter actor, int skill) => skill < 12
            ? Advancement.Training(actor, (BasicSkill)skill) : actor.Skills.TechTraining((TechSkill)(skill - 12));

        public static int Effectiveness(Critter actor, int skill, Critter target)
        {
            if (actor == null || skill < 0 || skill >= Flags.Length) return 0;
            int level = Level(actor, skill), value;
            if (skill == 5 || skill == 6 || skill == 8 || skill == 11)
            {
                int opposing = target == null ? 0 : skill == 8 ? Level(target, skill)
                    : target.Stats.Effective(skill == 11 ? Stat.Intelligence : Stat.Perception);
                int delta = level - opposing;
                value = target == null || delta >= 10 ? 100 : delta <= -10 ? 0 : Contest[delta + 9] / 4;
            }
            else
            {
                switch (skill)
                {
                    case 0: case 2: case 13: value = 5 * level + 25; break;
                    case 1: case 10: value = 5 * level; break;
                    case 3: value = 7 * level + 25; break;
                    case 7: case 12: value = 4 * level; break;
                    case 9: value = 4 * level + 10; break;
                    case 14: value = 6 * level; break;
                    case 15: value = level == 0 ? 0 : 4 * level + 20; break;
                    default: value = 0; break;
                }
            }
            if (skill == 13 && target?.Body && (target.Body.SpellFlags & 0x00400000u) != 0) value -= 20;
            if (actor.Stats.Effective(Stat.Intelligence) >= 20) value += 10;
            // skill.c:825 and 1316 — only the local player's character, before the cap at 95.
            if (actor is PlayerCharacter pc && pc.IsLocal) value = GameDifficultyRules.Scale(value, pc.Difficulty);
            if ((Flags[skill] & Clamp95) != 0) value = Math.Min(95, value);
            return Math.Max(0, value);
        }

        // skill.c:2091-2174. Apply the weapon contribution before adjusting the
        // complete chance through the actor's effects. Only failures have a floor.
        internal static int CriticalHitChance(Critter source, WorldObject item, int chance, bool noMagic = false)
        {
            if (!noMagic && item && item.Type == ObjectType.Weapon && item.WeaponData != null)
                chance += ItemPower.AdjustMagic(item.WeaponData.MagicCritHitChance, item.ItemComplexity, source?.MagickAptitude);
            return source?.Effects.Adjust("crithitchance", chance) ?? chance;
        }

        internal static int FumbleChance(Critter source, WorldObject item, int effective, int divisor, bool noMagic = false)
        {
            int chance = (100 - effective) / divisor;
            if (item)
            {
                int maximum = MaxHp(item);
                if (maximum > 0) chance += 100 * Math.Max(0, item.HpDamage) / (maximum * divisor);
                if (!noMagic && item.Type == ObjectType.Weapon && item.WeaponData != null)
                    chance += ItemPower.AdjustMagic(item.WeaponData.MagicCritMissChance, item.ItemComplexity, source?.MagickAptitude);
            }
            return Math.Max(2, source?.Effects.Adjust("critfailchance", chance) ?? chance);
        }

        /// <param name="forced">Engine <c>SKILL_INVOCATION_FORCED</c> (0x1000): the roll is still made but
        /// the use succeeds regardless — a paid NPC service.</param>
        /// <param name="plant">Invocation flag 0x02 with Pick Pocket: the item is the source's own and is
        /// slipped to the target.</param>
        public static SkillActionResult Invoke(Critter source, WorldObject target, WorldObject item, int skill,
            int modifier, SkillActionEnvironment environment, Random random, bool forced = false, Vector2Int? targetTile = null,
            bool disarm = false, bool plant = false)
        {
            if (source == null || (!target && (!targetTile.HasValue || skill != (int)BasicSkill.Throwing)) || skill < 0 || skill >= Flags.Length || random == null) return default;
            Critter victim = target ? target.EnsureCritter() : null;
            int effective = Effectiveness(source, skill, victim);
            if (!TryDifficulty(source, target, item, skill, modifier, environment, out int difficulty, targetTile)) return default;
            // Retail adds modifier in both skill_invocation_difficulty and skill_invocation_run
            // (4C721C..4C7233); a script modifier is intentionally counted twice.
            difficulty += modifier;
            int roll = random.Next(1, 101);
            if (skill == (int)BasicSkill.Gambling)
            {
                CharacterStory state = environment?.GamblingState ?? (source as PlayerCharacter)?.Story;
                if (state != null)
                {
                    int previous = state.NextGamblingRoll;
                    state.NextGamblingRoll = roll;
                    roll = previous;
                }
            }
            bool success = roll + difficulty <= effective || forced;
            int divisor = (Flags[skill] & Combat) != 0 ? (success ? 20 : 7) : 2;
            int criticalChance = success ? CriticalHitChance(source, item, effective / divisor)
                : FumbleChance(source, item, effective, divisor);
            bool critical = random.Next(1, 101) <= criticalChance;
            SkillTraining training = Training(source, skill);
            if (!success && skill == 2 && training == SkillTraining.Master) critical = false;
            // skill.c:1587 (retail 0x4C72E0): a player's armed fate for this skill makes the use a
            // critical success — and is used up by this roll, whatever the roll was.
            bool fated = FateRules.ForSkill(skill) is Fate fate && FateRules.Resolve(source, fate);
            if (fated) success = critical = true;
            switch (skill)
            {
                case 1:
                    if (!Arcanum.Runtime.Combat.CombatStats.CanAct(source)) success = critical = false;
                    break;
                case 5:
                    if (victim == null || !item) { success = critical = false; break; }
                    // skill.c:1629 (steal) and :1700 (plant, retail 0x4C7735): the same roll, the item
                    // going the other way. Retail fails a plant of an item that is not the planter's.
                    Critter giver = plant ? source : victim, taker = plant ? victim : source;
                    if (success)
                    {
                        bool moved = giver.Body && item.ParentOid == giver.Body.Oid;
                        if (moved)
                        {
                            if (item.Type == ObjectType.Gold)
                                moved = environment?.TransferGold?.Invoke(giver, taker, item, Math.Min(100, item.GoldQuantity)) ?? false;
                            else if (item.Type == ObjectType.Ammo)
                                moved = environment?.TransferAmmo?.Invoke(giver, taker, item, Math.Min(20, item.AmmoQuantity)) ?? false;
                            else moved = environment?.TransferItem?.Invoke(item, taker.Body) ?? false;
                        }
                        if (!moved) success = critical = false; // refused, too heavy, no room: nobody notices
                        else if (!plant)
                        {
                            target.CritterFlags2 |= 1u; // OCF2_ITEM_STOLEN
                            AdjustAlignment(source, victim, kill: false);
                        }
                    }
                    // Caught on a critical failure, or — untrained — when the victim's perception tells;
                    // a Master is never caught planting.
                    else if (!(plant && training == SkillTraining.Master)
                        && (critical || (training == SkillTraining.None
                            && random.Next(1, RaceCaps.MaxStat(victim.Race, Stat.Perception) + 1) <= victim.Stats.Effective(Stat.Perception))))
                        environment?.CaughtStealing?.Invoke(source, victim, item);
                    environment?.TheftAttempt?.Invoke(source, target, item, success);
                    break;
                case (int)BasicSkill.SpotTrap:
                    if (!success && !critical && training >= SkillTraining.Master)
                        success = random.Next(1, 101) + difficulty <= effective;
                    if (success && training < SkillTraining.Expert && (environment?.IsMagicalTrap?.Invoke(target) ?? false))
                        success = critical = false;
                    break;
                case 10:
                    if (success)
                    {
                        int healing = Level(source, skill);
                        if (training != SkillTraining.None) healing = 3 * healing / 2;
                        healing = Math.Max(1, healing);
                        if (critical || training == SkillTraining.Master) HealInjury(target, victim);
                        else healing = random.Next(1, healing + 1);
                        // combat_heal rejects non-critters and a corpse without CDF_RESURRECT.
                        if (victim != null && !target.IsDead && victim.Stats.Hp > 0)
                            victim.Stats.HpDamage = Math.Max(0, victim.Stats.HpDamage - healing);
                    }
                    else if (critical && training >= SkillTraining.Expert) critical = false;
                    if (item && item.Type == ObjectType.Generic && (item.GenericFlags & 8) != 0)
                    {
                        item.GenericUsageCountRemaining -= !success && critical ? 5 : 1;
                        if (item.GenericUsageCountRemaining <= 0) environment?.ConsumeItem?.Invoke(item);
                    }
                    break;
                case 12:
                    // Retail sets the outcome to a success as the Repair case begins (0x4C7BDC; arcanum-ce
                    // lost the line): the roll decides nothing, only a repair of zero points fails.
                    success = true;
                    Repair(source, target, effective, training, forced, fated, environment, ref success, critical);
                    break;
                case 14:
                    if (target.Type != ObjectType.Portal && target.Type != ObjectType.Container) break;
                    // skill.c:1969: a lock that holds is opened, or jammed by a critical failure; an open
                    // one is locked by a success, and a failure on it does nothing.
                    bool wasLocked = environment?.IsLocked != null ? environment.IsLocked(target) : target.Locked;
                    if (wasLocked)
                    {
                        if (success) environment?.SetLocked?.Invoke(target, false);
                        else if (critical)
                        {
                            if (environment?.Jam != null) environment.Jam(target);
                            else ObjectLocks.SetFlag(target, ObjectLocks.Jammed, true);
                        }

                        environment?.LockAttempt?.Invoke(source, target, !success);
                    }
                    else if (success)
                    {
                        environment?.SetLocked?.Invoke(target, true);
                        environment?.LockMade?.Invoke(source, target);
                    }

                    break;
                case 15:
                    // DISARM_TRAPS without invocation flag 0x04 has no trap-disarming payload in retail.
                    // ACTION_USE_ITEM carries only a skill and modifier, so it does not set that flag;
                    // the skill bar does (skill_ui.c:296).
                    if (!disarm) break;
                    // A Master who failed, but not critically, tries once more (skill.c:2011).
                    if (!success && !critical && training >= SkillTraining.Master
                        && difficulty + random.Next(1, 101) <= effective) success = true;
                    environment?.DisarmTrap?.Invoke(source, target, ref success, ref critical);
                    environment?.DisarmAttempt?.Invoke(source, target, success);
                    break;
            }
            return new SkillActionResult(true, success, critical, effective, difficulty);
        }

        public static bool TryDifficulty(Critter source, WorldObject target, WorldObject item, int skill,
            int modifier, SkillActionEnvironment environment, out int difficulty, Vector2Int? targetTile = null)
        {
            difficulty = modifier;
            int flags = Flags[skill];
            SkillTraining training = Training(source, skill);
            uint actorFlags = (uint)(source.Body ? source.Body.CritterFlags : 0);
            Critter victim = target ? target.EnsureCritter() : null;
            if (item && item.Type == ObjectType.Weapon && item.WeaponData != null)
            {
                difficulty -= item.WeaponData.BonusToHit + ItemPower.AdjustMagic(item.WeaponData.MagicHitAdjustment, item.ItemComplexity, source.MagickAptitude);
                difficulty += 5 * Math.Max(0, Arcanum.Runtime.Combat.WeaponResolver.MinStrength(item, source.Body) - source.Stats.Effective(Stat.Strength));
            }
            if ((flags & Awareness) != 0 && victim != null)
            {
                uint targetFlags = (uint)target.CritterFlags;
                if ((targetFlags & 0x40) != 0 || CombatStats.IsUnconscious(victim)) difficulty -= 50;
                else if ((targetFlags & 0x20) != 0 || victim.Status.IsProne || victim.Status.IsStunned) difficulty -= 30;
                else if ((targetFlags & 0x1000) != 0) difficulty -= 50;
                else if (skill != 6 && (targetFlags & 0x40000) == 0)
                {
                    bool? unaware = environment?.TargetUnaware?.Invoke(source, victim);
                    if (unaware == true) difficulty -= 30;
                }
            }
            // ACTION_USE_ITEM does not request an aimed/backstab attack, but normal AC and range
            // contributions still apply when its skill operand selects a combat skill.
            if ((flags & HitLocation) != 0 && victim != null)
                difficulty += Effectiveness(source, skill, victim) * (CombatStats.ArmorClass(victim) / 2) / 100;
            if ((flags & Distance) != 0 && source.Body && (target || targetTile.HasValue))
            {
                Vector2Int tile = targetTile ?? target.Tile;
                int distance = CombatGeometry.TileDistance(source.Body.Tile, tile);
                if (item)
                {
                    int range = item.Type == ObjectType.Weapon && item.WeaponData != null ? item.WeaponData.Range : 10;
                    if (skill == (int)BasicSkill.Throwing) range = ThrowingDistance(source, item);
                    if (distance > range) difficulty += 1000000;
                }
                if (training < SkillTraining.Master)
                    difficulty += 5 * Math.Max(0, distance - source.Stats.Effective(Stat.Perception) / 2);
                difficulty += targetTile.HasValue ? environment?.TileCoverPenalty?.Invoke(source, tile) ?? 0
                    : environment?.CoverPenalty?.Invoke(source, target) ?? 0;
            }
            if ((flags & Light) != 0 && (actorFlags & 4) == 0
                && !(training >= SkillTraining.Expert && (skill == 2 || skill == 14))
                && !(training >= SkillTraining.Apprentice && (skill == 7 || skill == 15)))
            {
                int? luminance = target ? environment?.Luminance?.Invoke(target)
                    : targetTile.HasValue ? environment?.TileLuminance?.Invoke(targetTile.Value) : null;
                if (luminance.HasValue)
                {
                    int penalty = 30 * (255 - Math.Max(0, Math.Min(255, luminance.Value))) / 255;
                    if ((actorFlags & 0x400000) != 0) penalty /= 4;
                    else if ((actorFlags & 0x200000) != 0) penalty /= 3;
                    else if ((actorFlags & 0x100000) != 0) penalty /= 2;
                    else if ((actorFlags & 0x80000) != 0) penalty = 2 * penalty / 3;
                    if (environment?.HasDarkSight?.Invoke(source) ?? false) penalty = 30 - penalty;
                    difficulty += penalty;
                }
            }
            if ((flags & Eyes) != 0 && ((actorFlags & 0x80) != 0 || source.Status.Blind)) difficulty += 30;
            if ((flags & Arms) != 0)
            {
                if ((actorFlags & 0x200) != 0) difficulty += 50;
                else if ((actorFlags & 0x100) != 0 || source.Status.CrippledArm) difficulty += 20;
            }
            if ((flags & Legs) != 0 && ((actorFlags & 0x400) != 0 || source.Status.CrippledLeg)) difficulty += 30;
            if (skill == 5)
            {
                if (!item) { difficulty += 1000000; return true; }
                int loc = item.InvLocation;
                if (loc >= 1000 && loc <= 1008) difficulty += WornPenalty[loc - 1000];
                int width = item.Icon ? Math.Max(1, UnityEngine.Mathf.CeilToInt(item.Icon.rect.width / 32f)) : 1;
                int height = item.Icon ? Math.Max(1, UnityEngine.Mathf.CeilToInt(item.Icon.rect.height / 32f)) : 1;
                int penalty = 5 * width * height;
                if (training >= SkillTraining.Expert) penalty /= 2;
                difficulty += penalty;
            }
            if ((skill == 10 || skill == 14) && item && item.Type == ObjectType.Generic
                && (item.GenericFlags & (skill == 10 ? 8 : 2)) != 0) difficulty -= item.GenericUsageBonus;
            if (skill == 14)
            {
                if (target.Type != ObjectType.Portal && target.Type != ObjectType.Container) difficulty += 1000000;
                else difficulty += training >= SkillTraining.Master && target.LockDifficulty > 0
                    ? target.LockDifficulty / 2 : target.LockDifficulty;
            }
            if (skill == 15 && target && target.Type == ObjectType.Trap) difficulty += target.TrapDifficulty;
            return true;
        }

        /// <summary><c>skill_invocation_difficulty</c> for Prowling (skill.c:2210, retail 0x4C8430), asked
        /// each time somebody looks at (<c>CHECK_SEEING</c>, 0x4000) or listens for (<c>CHECK_HEARING</c>,
        /// 0x2000) a concealed critter. The source is the prowler, the target the observer.
        /// <para>Both: an observer that is paralysed, unconscious or asleep −50, down or stunned −30; a
        /// blinded prowler +30, one with both legs crippled +30.</para>
        /// <para>Seeing: the light ON THE PROWLER, for the untrained only — 0 in the dark to +30 in
        /// daylight, the other way round to an observer with dark sight; then the line of sight:
        /// something in it makes the whole −100, nothing along it costs anybody below Expert +50, and
        /// cover is taken off.</para>
        /// <para>Hearing: what each piece of worn armour does to silent movement (its adjustment is
        /// negative when it is noisy), halved from Apprentice on.</para></summary>
        public static int ProwlingDifficulty(Critter prowler, WorldObject observer, bool seeing, SkillActionEnvironment environment)
        {
            const int Prowling = (int)BasicSkill.Prowling;
            if (prowler == null || !observer) return 0;
            TryDifficulty(prowler, observer, null, Prowling, 0, environment, out int difficulty);
            SkillTraining training = Training(prowler, Prowling);
            WorldObject body = prowler.Body;
            uint flags = body ? (uint)body.CritterFlags : 0;
            if (!seeing)
            {
                if (!body || body.Inventory == null) return difficulty;
                foreach (WorldObject item in body.Inventory)
                {
                    if (!item || item.Type != ObjectType.Armor || !EquipmentSlots.IsWornLoc(item.InvLocation)) continue;
                    int noise = item.ArmorSilentMove
                        + ItemPower.AdjustMagic(item.ArmorMagicSilentMove, item.ItemComplexity, prowler.MagickAptitude);
                    if (training >= SkillTraining.Apprentice) noise /= 2;
                    difficulty -= noise;
                }

                return difficulty;
            }

            if (training == SkillTraining.None && (flags & 4) == 0)
            {
                int? luminance = body ? environment?.Luminance?.Invoke(body) : null;
                if (luminance.HasValue)
                {
                    int penalty = 30 * (255 - Math.Max(0, Math.Min(255, luminance.Value))) / 255;
                    if ((flags & 0x400000) != 0) penalty /= 4;
                    else if ((flags & 0x200000) != 0) penalty /= 3;
                    else if ((flags & 0x100000) != 0) penalty /= 2;
                    else if ((flags & 0x80000) != 0) penalty = 2 * penalty / 3;
                    if (!(environment?.HasDarkSight?.Invoke(observer.EnsureCritter()) ?? false)) penalty = 30 - penalty;
                    if (penalty > 0) difficulty += penalty;
                }
            }

            int cover = body ? environment?.SightCover?.Invoke(observer, body) ?? 0 : 0;
            if (cover < 0) return -100;
            if (training < SkillTraining.Expert && cover == 0) difficulty += 50;
            else difficulty -= cover;
            return difficulty;
        }

        /// <summary><c>skill_pick_best_follower</c> (skill.c:2663, retail 0x4C9050): who of the PC and its
        /// followers should make this use of a skill. Each is scored by effectiveness less the difficulty
        /// of the same invocation with the candidate as its source (the item stays the same for all). A
        /// follower replaces the PC, or an earlier follower, only on a strictly higher score. Nothing
        /// about the follower is tested — not distance, not consciousness.</summary>
        public static Critter PickBestFollower(Critter pc, System.Collections.Generic.IEnumerable<Critter> followers,
            WorldObject target, WorldObject item, int skill, SkillActionEnvironment environment)
        {
            if (pc == null || followers == null || skill < 0 || skill >= Flags.Length) return pc;
            Critter victim = target ? target.EnsureCritter() : null;
            Critter best = pc;
            int bestScore = Score(pc);
            foreach (Critter follower in followers)
            {
                if (follower == null) continue;
                int score = Score(follower);
                if (score <= bestScore) continue;
                best = follower;
                bestScore = score;
            }

            return best;

            int Score(Critter candidate)
            {
                TryDifficulty(candidate, target, item, skill, 0, environment, out int difficulty);
                return Effectiveness(candidate, skill, victim) - difficulty;
            }
        }

        public static int ThrowingDistance(Critter source, WorldObject item)
        {
            int range = 50 * source.Stats.Effective(Stat.Strength);
            if (Training(source, (int)BasicSkill.Throwing) >= SkillTraining.Expert) range += range / 2;
            return Math.Max(1, range / Math.Max(1, CritterMovement.ItemWeight(item, source) / 10) / 5);
        }

        public static int MaxHp(WorldObject target) => target.Critter != null
            ? target.Critter.Stats.MaxHp : target.HpPoints + target.HpAdjustment;

        // skill.c:1880-1958 (retail 0x4C7C55-0x4C7DFB).
        private static void Repair(Critter source, WorldObject target, int effectiveness, SkillTraining training,
            bool forced, bool fated, SkillActionEnvironment environment, ref bool success, bool critical)
        {
            bool broken = ObjectBreakage.IsItemArtDestroyed(target.ArtId);
            if (target.HpDamage <= 0 && (!broken || training != SkillTraining.Master))
            {
                environment?.NoRepair?.Invoke(source, target);
                return;
            }

            int repair = fated ? MaxHp(target) : effectiveness * MaxHp(target) / 100; // a fate mends it whole (skill.c:1897)
            if (repair <= 0) { repair = effectiveness > 0 || forced ? 1 : 0; if (repair == 0) success = false; }
            target.HpDamage = Math.Max(0, target.HpDamage - repair);
            int durability;
            if (training == SkillTraining.Master)
            {
                if (broken) { durability = 5; target.ArtId = ObjectBreakage.WithItemArtDestroyed(target.ArtId, false); success = true; }
                else durability = critical && !success ? 1 : 0;
            }
            else durability = training == SkillTraining.Expert ? 1 : training == SkillTraining.Apprentice ? 5 : 10;
            target.HpAdjustment -= durability * MaxHp(target) / 100;
            environment?.RepairAttempt?.Invoke(source, target, success);
        }

        private static void HealInjury(WorldObject target, Critter victim)
        {
            if (victim != null)
                foreach (Effect effect in victim.Effects.Active)
                    if (effect.Cause == EffectCause.Injury) { victim.Effects.Remove(effect); break; }
            int flags = target.CritterFlags;
            if ((flags & 0x80) != 0) flags &= ~0x80;
            else if ((flags & 0x200) != 0) flags &= ~0x200;
            else if ((flags & 0x100) != 0) flags &= ~0x100;
            else if ((flags & 0x400) != 0) flags &= ~0x400;
            target.CritterFlags = flags;
            if (victim == null) return;
            victim.Status.Blind = (flags & 0x80) != 0;
            victim.Status.CrippledArm = (flags & 0x300) != 0;
            victim.Status.CrippledLeg = (flags & 0x400) != 0;
        }

        // sub_45DC90. Compare effective levels, then lower the source's base alignment.
        // Retail 0x45DCE2 calculates the limit before negating a good victim's alignment.
        internal static void AdjustAlignment(Critter source, Critter victim, bool kill)
        {
            if (source == null || victim == null) return;
            if (victim.Body && (victim.Body.SpellFlags & 0x00004000u) != 0 && Casting.Maintenance != null)
                foreach (MaintainedSpell run in Casting.Maintenance.Active)
                    if (run.Parent == source.Body && run.SummonedObjects.Contains(victim.Body)) return;

            int other = EffectiveAlignment(victim);
            if (other < 0 && EffectiveAlignment(source) > other) return;
            int loss = Math.Abs(other) / 20;
            if (!kill) loss /= 2;
            if (loss == 0) return;
            int current = BaseAlignment(source);
            int limit = -100 - Math.Abs(other);
            if (current <= limit) return;
            SetBaseAlignment(source, Math.Max(current - loss, limit));
        }

        /// <summary><c>stat_base_set</c> for the alignment: within its limits (stat.c:63, :99). The followers of a player look at
        /// their leader again (<see cref="CharacterStory.AlignmentChanged"/>).</summary>
        internal static void SetBaseAlignment(Critter actor, int value)
        {
            if (actor is PlayerCharacter pc) pc.Story.Alignment = value;
            else if (actor?.Body) actor.Body.SetBaseAlignment(Mathf.Clamp(value, CharacterStory.MinAlignment, CharacterStory.MaxAlignment));
        }

        internal static int EffectiveAlignment(Critter actor)
            => Mathf.Clamp(actor.Effects.Adjust("alignment", BaseAlignment(actor)), -1000, 1000);

        /// <summary><c>stat_base_get</c>: without what effects add.</summary>
        internal static int BaseAlignment(Critter actor) => actor is PlayerCharacter pc ? pc.Story.Alignment
            : actor?.Body && actor.Body.StatBase != null && actor.Body.StatBase.Length > 19 ? actor.Body.StatBase[19] : 0;
    }
}
