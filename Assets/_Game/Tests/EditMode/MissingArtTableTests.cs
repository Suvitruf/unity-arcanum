using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The engine's critter art-id normalization (name.c name_normalize_aid) and missing-art table
    /// (name_missing_art_init / fix_missing_art): the per-animation weapon/shield rewrite, the start-up probe,
    /// and the substitution of animations a body does not ship.</summary>
    public class MissingArtTableTests
    {
        private const int Sword = 3, Bow = 8;
        private const int Walk = 1, StealthWalk = 3, Run = 6, Decapitation = 17, Attack = 20, AttackLow = 21,
            Stunned = 23, Explode = 24;

        // Human male in leather: type=critter, gender bit 27 (1 = male), body bits 24-26, armor bits 20-23.
        private static uint HumanMale(int anim, int weapon, int shield = 0, int armor = 2)
            => ((uint)ArtId.TypeCritter << 28) | (1u << 27) | ((uint)armor << 20) | ((uint)shield << 19)
               | ((uint)anim << 6) | (uint)weapon;

        private static uint Monster(int specie, int anim, int weapon, int shield = 0)
            => ((uint)ArtId.TypeMonster << 28) | ((uint)specie << 23) | ((uint)shield << 19) | ((uint)anim << 6) | (uint)weapon;

        private static uint UniqueNpc(int num, int anim, int weapon, int shield = 0)
            => ((uint)ArtId.TypeUniqueNpc << 28) | ((uint)num << 20) | ((uint)shield << 19) | ((uint)anim << 6) | (uint)weapon;

        private static MesFile Names(params string[] names)
        {
            var entries = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < names.Length; i++) entries.Add(new KeyValuePair<int, string>(i, names[i]));
            return new MesFile(entries);
        }

        private static string Critter(uint artId, MissingArtTable table = null)
        {
            CritterArtResolver resolver = CritterArtResolver.Create();
            resolver.MissingArt = table;
            return resolver.Resolve(artId);
        }

        [Test]
        public void Walk_DropsShield_KeepsWeaponWithoutTable()
        {
            Assert.AreEqual("art/critter/hmm/hmmlaxdb.art", Critter(HumanMale(Walk, Sword, shield: 1)));
        }

        [Test]
        public void Run_IsSheathedAndShieldless()
        {
            Assert.AreEqual("art/critter/hmm/hmmlaxag.art", Critter(HumanMale(Run, Sword, shield: 1)));
        }

        [Test]
        public void Stunned_UsesBareFistsSet()
        {
            Assert.AreEqual("art/critter/hmm/hmmlaxbx.art", Critter(HumanMale(Stunned, Sword, shield: 1)));
        }

        [Test]
        public void StealthWalk_TreatsFistsAsNoWeapon()
        {
            Assert.AreEqual("art/critter/hmm/hmmlaxad.art", Critter(HumanMale(StealthWalk, weapon: 1)));
            Assert.AreEqual("art/critter/hmm/hmmlaxdd.art", Critter(HumanMale(StealthWalk, Sword)));
        }

        [Test]
        public void Explode_UsesGenderlessGibsSet()
        {
            Assert.AreEqual("art/critter/hmx/hmxxxxay.art", Critter(HumanMale(Explode, Sword, shield: 1)));
        }

        [Test]
        public void Attack_KeepsWeaponAndShield()
        {
            Assert.AreEqual("art/critter/hmm/hmmlasdu.art", Critter(HumanMale(Attack, Sword, shield: 1)));
        }

        [Test]
        public void Monster_ExplodeUsesXxArmourString_AndStunnedUsesFists()
        {
            MonsterArtResolver monsters = MonsterArtResolver.FromMes(Names("wolf"));
            Assert.AreEqual("art/monster/wolf/wolfxxxay.art", monsters.Resolve(Monster(0, Explode, Sword, shield: 1), forceStand: false));
            Assert.AreEqual("art/monster/wolf/wolfuwxbx.art", monsters.Resolve(Monster(0, Stunned, Sword), forceStand: false));
        }

        [Test]
        public void UniqueNpc_RunIsSheathed()
        {
            UniqueNpcArtResolver uniques = UniqueNpcArtResolver.FromMes(Names("virgil"));
            Assert.AreEqual("art/unique_npc/virgil/virgilxag.art", uniques.Resolve(UniqueNpc(0, Run, Sword, shield: 1), forceStand: false));
        }

        // The underwear files a shipped human male body has for the 19 probed pairs.
        private static HashSet<string> HumanMaleFiles() => new HashSet<string>
        {
            "art/critter/hmm/hmmuwxaa.art", // stand, no weapon
            "art/critter/hmm/hmmuwxab.art", // walk, no weapon (probed pair is walk + fists: missing)
            "art/critter/hmm/hmmuwxag.art", // run
            "art/critter/hmm/hmmuwxbx.art", // stunned
            "art/critter/hmm/hmmuwxbv.art", // low attack, fists
            "art/critter/hmm/hmmuwxiv.art", // low attack, bow
            "art/critter/hmm/hmmuwxar.art", // decapitation
            "art/critter/hmm/hmmuwxas.art", // blown-out chunk
            "art/critter/hmm/hmmuwxat.art", // severed leg
            "art/critter/hmx/hmxxxxay.art", // explode
            "art/critter/hmm/hmmuwxad.art", // stealth walk
        };

        [Test]
        public void Probe_MarksMissingPairsPerBody()
        {
            HashSet<string> files = HumanMaleFiles();
            files.Add("art/monster/wolf/wolfuwxaa.art");
            MissingArtTable table = MissingArtTable.Probe(files.Contains, CritterArtResolver.Create(),
                MonsterArtResolver.FromMes(Names("wolf")), UniqueNpcArtResolver.FromMes(Names("virgil")));

            Assert.AreEqual(MissingArtTable.CritterCount, table.Critters.Count);
            Assert.AreEqual(0x37E1u, table.Critters[1], "human male — the shipped missing.dat value");
            Assert.AreEqual(0x5FFFFu, table.Critters[0], "human female: only the shared explosion exists");
            Assert.AreEqual(0x7FFFFu, table.Critters[2], "dwarf female is probed as-is, without our male-body fallback");
            Assert.AreEqual(0x7FFFFu, table.Critters[3]);
            Assert.AreEqual(1, table.Monsters.Count);
            Assert.AreEqual(0x7FFFFu & ~0x8u, table.Monsters[0], "only stand + no weapon exists");
            Assert.AreEqual(0x7FFFFu, table.UniqueNpcs[0]);
        }

        [Test]
        public void Probe_IgnoresTableAlreadyAttached()
        {
            CritterArtResolver critters = CritterArtResolver.Create();
            critters.MissingArt = new MissingArtTable(new uint[MissingArtTable.CritterCount], null, null);
            MissingArtTable table = MissingArtTable.Probe(HumanMaleFiles().Contains, critters, null, null);
            Assert.AreEqual(0x37E1u, table.Critters[1]);
        }

        [Test]
        public void Fix_ArmedWalkUsesSheathedWalk()
        {
            MissingArtTable table = MissingArtTable.Probe(HumanMaleFiles().Contains, CritterArtResolver.Create(), null, null);
            Assert.AreEqual("art/critter/hmm/hmmlaxab.art", Critter(HumanMale(Walk, Sword, shield: 1), table));
        }

        [Test]
        public void Fix_MissingLowAttackBecomesAttack_PerWeapon()
        {
            MissingArtTable table = MissingArtTable.Probe(HumanMaleFiles().Contains, CritterArtResolver.Create(), null, null);
            Assert.AreEqual("art/critter/hmm/hmmlaxdu.art", Critter(HumanMale(AttackLow, Sword), table), "sword low attack is missing");
            Assert.AreEqual("art/critter/hmm/hmmlaxiv.art", Critter(HumanMale(AttackLow, Bow), table), "bow low attack ships");
        }

        [Test]
        public void Fix_MissingBloodyDeathBecomesFallDown()
        {
            var rows = new uint[MissingArtTable.CritterCount];
            rows[1] = 1u << 14; // decapitation missing
            var table = new MissingArtTable(rows, null, null);
            Assert.AreEqual("art/critter/hmm/hmmlaxah.art", Critter(HumanMale(Decapitation, Sword), table));
        }

        [Test]
        public void Fix_MissingRunFallsBackToWalk()
        {
            var rows = new uint[MissingArtTable.CritterCount];
            rows[1] = (1u << 1) | 1u; // run missing, walk-with-fists missing
            var table = new MissingArtTable(rows, null, null);
            Assert.AreEqual("art/critter/hmm/hmmlaxab.art", Critter(HumanMale(Run, Sword), table));
        }

        [Test]
        public void Fix_MissingSheathedStandUsesFists()
        {
            var table = new MissingArtTable(null, new uint[] { 0x8 }, null);
            MonsterArtResolver monsters = MonsterArtResolver.FromMes(Names("wolf"));
            monsters.MissingArt = table;
            Assert.AreEqual("art/monster/wolf/wolfuwxba.art", monsters.Resolve(Monster(0, Walk, weapon: 0)), "forced stand, no weapon");
        }

        [Test]
        public void Fix_PlateIsLookedUpAsTheMaleBody()
        {
            var rows = new uint[MissingArtTable.CritterCount];
            rows[1] = 1u; // human male: walk-with-fists missing
            var table = new MissingArtTable(rows, null, null);
            uint femalePlate = ((uint)ArtId.TypeCritter << 28) | (4u << 20) | ((uint)Walk << 6) | Sword; // gender 0, plate
            Assert.AreEqual("art/critter/hmx/hmxpmxab.art", Critter(femalePlate, table));
        }
    }
}
