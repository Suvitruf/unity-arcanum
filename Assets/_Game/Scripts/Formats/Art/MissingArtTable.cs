using System;
using System.Collections.Generic;

namespace Arcanum.Formats.Art
{
    /// <summary>
    /// The engine's "missing art" table for the three critter-like art types (paper-doll critter, monster,
    /// unique NPC) and the art-id rewrite that uses it — ports arcanum-ce <c>name.c</c>
    /// <c>name_missing_art_init</c> (0x41CE60), <c>fix_missing_art</c> (0x41DA40) and the critter/monster/
    /// unique-NPC branches of <c>name_normalize_aid</c> (0x41D510).
    /// <para>
    /// Most animation/weapon combinations ship for only some bodies (walk art exists only for the sheathed
    /// pose, the low attack only for fists and the bow, the bloody deaths and the explosion only for a few
    /// bodies…). At start-up the engine probes 19 (animation, weapon) pairs per body and records one bit per
    /// missing pair; every later path lookup substitutes a missing animation with one that exists.
    /// </para>
    /// <para>
    /// The engine caches the table in <c>art/missing.dat</c> (an art-file count, then one <c>uint32</c> per
    /// body) and rebuilds it by probing whenever the count no longer matches the installed art. We always
    /// probe: <see cref="Probe"/> reproduces the shipped <c>missing.dat</c> exactly (all 82 rows verified), so
    /// the cache file is never read.
    /// </para>
    /// </summary>
    public sealed class MissingArtTable
    {
        /// <summary>Rows in the critter table: gender + 2 × body type (5 bodies × 2 genders).</summary>
        public const int CritterCount = 10;

        /// <summary>Number of (animation, weapon) pairs probed per body — one bit each.</summary>
        public const int CheckCount = 19;

        internal const int AnimStand = 0;
        internal const int AnimWalk = 1;
        internal const int AnimStealthWalk = 3;
        internal const int AnimConcealFidget = 5;
        internal const int AnimRun = 6;
        internal const int AnimFallDown = 7;
        internal const int AnimDecapitation = 17;
        internal const int AnimBlownOutChunk = 18;
        internal const int AnimSeveredLeg = 19;
        internal const int AnimAttack = 20;
        internal const int AnimAttackLow = 21;
        internal const int AnimStunned = 23;
        internal const int AnimExplode = 24;

        private const int WeaponNone = 0;
        private const int WeaponUnarmed = 1;

        private const int MonsterSpecieLimit = 32;  // TIG_ART_MONSTER_SPECIE_COUNT
        private const int UniqueNpcLimit = 256;     // UNIQUE_NPC_ID_MAX_NUM
        private const int ProbeRotation = 4;

        // name.c name_check_anims (0x5A10B8): the animation probed for each bit.
        private static readonly int[] CheckAnims =
        {
            AnimWalk, AnimRun, AnimStunned, AnimStand,
            AnimAttackLow, AnimAttackLow, AnimAttackLow, AnimAttackLow, AnimAttackLow,
            AnimAttackLow, AnimAttackLow, AnimAttackLow, AnimAttackLow, AnimAttackLow,
            AnimDecapitation, AnimBlownOutChunk, AnimSeveredLeg, AnimExplode, AnimStealthWalk,
        };

        // name.c name_check_weapons (0x5A1104): the weapon type probed for each bit.
        private static readonly int[] CheckWeapons =
        {
            WeaponUnarmed, WeaponUnarmed, WeaponUnarmed, WeaponNone,
            WeaponUnarmed, 2, 3, 4, 5, 6, 7, 8, 10, 13, // fists, dagger, sword, axe, mace, pistol, 2H sword, bow, rifle, staff
            WeaponUnarmed, WeaponUnarmed, WeaponUnarmed, WeaponUnarmed, WeaponNone,
        };

        // name.c dword_5A1150: the animation substituted when the probed one is missing.
        private static readonly int[] Replacements =
        {
            AnimWalk, AnimWalk, AnimStand, AnimStand,
            AnimAttack, AnimAttack, AnimAttack, AnimAttack, AnimAttack,
            AnimAttack, AnimAttack, AnimAttack, AnimAttack, AnimAttack,
            AnimFallDown, AnimFallDown, AnimFallDown, AnimFallDown, AnimWalk,
        };

        private readonly uint[] _critters;
        private readonly uint[] _monsters;
        private readonly uint[] _uniqueNpcs;

        public MissingArtTable(uint[] critters, uint[] monsters, uint[] uniqueNpcs)
        {
            _critters = critters ?? Array.Empty<uint>();
            _monsters = monsters ?? Array.Empty<uint>();
            _uniqueNpcs = uniqueNpcs ?? Array.Empty<uint>();
        }

        /// <summary>Missing-pair bits per paper-doll body, indexed by gender + 2 × body type.</summary>
        public IReadOnlyList<uint> Critters => _critters;

        /// <summary>Missing-pair bits per monster specie (the <c>monster.mes</c> key).</summary>
        public IReadOnlyList<uint> Monsters => _monsters;

        /// <summary>Missing-pair bits per unique NPC (the <c>unique_npc.mes</c> key).</summary>
        public IReadOnlyList<uint> UniqueNpcs => _uniqueNpcs;

        /// <summary>
        /// Builds the table by probing which art files exist, exactly as the engine does when
        /// <c>missing.dat</c> is absent or stale. The probe resolves each path with the plain engine rules
        /// (no table, no body fallbacks of ours), so the result is independent of any table already
        /// attached to the resolvers.
        /// </summary>
        public static MissingArtTable Probe(Func<string, bool> exists, CritterArtResolver critters,
            MonsterArtResolver monsters, UniqueNpcArtResolver uniqueNpcs)
        {
            if (exists == null) throw new ArgumentNullException(nameof(exists));

            var critterRows = new uint[CritterCount];
            var monsterRows = new uint[monsters != null ? monsters.NameCount : 0];
            var uniqueRows = new uint[uniqueNpcs != null ? uniqueNpcs.NameCount : 0];

            for (int idx = 0; idx < CheckCount; idx++)
            {
                uint bit = 1u << idx;
                uint pose = ((uint)ProbeRotation << 11) | ((uint)CheckAnims[idx] << 6) | (uint)CheckWeapons[idx];

                for (int num = 0; num < critterRows.Length; num++)
                {
                    uint artId = ((uint)ArtId.TypeCritter << 28) | ((uint)(num & 1) << 27) | ((uint)(num / 2) << 24) | pose;
                    string path = critters?.ResolveCore(artId, false, null, false);
                    if (path == null || !exists(path)) critterRows[num] |= bit;
                }

                for (int num = 0; num < monsterRows.Length; num++)
                {
                    string path = null;
                    if (num < MonsterSpecieLimit)
                    {
                        uint artId = ((uint)ArtId.TypeMonster << 28) | ((uint)num << 23) | pose;
                        path = monsters.ResolveCore(artId, false, null);
                    }

                    if (path == null || !exists(path)) monsterRows[num] |= bit;
                }

                for (int num = 0; num < uniqueRows.Length; num++)
                {
                    string path = null;
                    if (num < UniqueNpcLimit)
                    {
                        uint artId = ((uint)ArtId.TypeUniqueNpc << 28) | ((uint)num << 20) | pose;
                        path = uniqueNpcs.ResolveCore(artId, false, null);
                    }

                    if (path == null || !exists(path)) uniqueRows[num] |= bit;
                }
            }

            return new MissingArtTable(critterRows, monsterRows, uniqueRows);
        }

        internal void FixCritter(int num, ref int anim, ref int weapon) => Fix(_critters, num, ref anim, ref weapon);

        internal void FixMonster(int num, ref int anim, ref int weapon) => Fix(_monsters, num, ref anim, ref weapon);

        internal void FixUniqueNpc(int num, ref int anim, ref int weapon) => Fix(_uniqueNpcs, num, ref anim, ref weapon);

        // name.c fix_missing_art (0x41DA40). The loop keeps running on the rewritten animation, as the
        // engine's does.
        private static void Fix(uint[] rows, int num, ref int anim, ref int weapon)
        {
            if (num < 0 || num >= rows.Length) return;
            uint missing = rows[num];

            for (int idx = 0; idx < CheckCount; idx++)
            {
                if ((missing & (1u << idx)) == 0) continue;
                if (anim != CheckAnims[idx]) continue;
                if (anim == AnimAttackLow && weapon != CheckWeapons[idx]) continue;

                anim = Replacements[idx];
                if (anim == AnimWalk)
                {
                    if ((missing & 0x1) != 0) weapon = WeaponNone;
                }
                else if (anim == AnimStand)
                {
                    if (weapon == WeaponNone && (missing & 0x8) != 0) weapon = WeaponUnarmed;
                }
            }
        }

        /// <summary>
        /// The per-animation weapon/shield rewrite shared by the critter, monster and unique-NPC branches of
        /// <c>name_normalize_aid</c>: the explosion and every animation from RUN to SEVERED_LEG are drawn
        /// sheathed and shieldless, STUNNED uses the bare-fists set, WALK drops the shield, and the
        /// stealth-walk / conceal-fidget animations treat bare fists as no weapon.
        /// </summary>
        internal static void NormalizeWield(int anim, ref int weapon, ref int shield)
        {
            if (anim == AnimExplode)
            {
                weapon = WeaponNone;
                shield = 0;
            }
            else if (anim == AnimStunned)
            {
                weapon = WeaponUnarmed;
                shield = 0;
            }
            else if (weapon == WeaponUnarmed && (anim == AnimStealthWalk || anim == AnimConcealFidget))
            {
                weapon = WeaponNone;
            }
            else if (anim >= AnimRun && anim <= AnimSeveredLeg)
            {
                weapon = WeaponNone;
                shield = 0;
            }
            else if (anim == AnimWalk)
            {
                shield = 0;
            }
        }
    }
}
