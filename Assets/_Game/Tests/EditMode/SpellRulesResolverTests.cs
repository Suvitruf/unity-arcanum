using System.Collections.Generic;
using NUnit.Framework;
using Arcanum.Formats.Text;
using Arcanum.Magick;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the spell-rules parse: the spelllist.mes header (Cost/Range/Maintain/Duration/Resist/Info)
    /// + Damage/Heal/Effect/Summon components (with the type resolved through magictech.mes names), targeting
    /// from the AoE line, and college/level from the spell number. Entry syntax mirrors the real shipped data
    /// (parenthesised <c>(a @ b)</c> pairs, <c>Dmg: min-max</c>, <c>Dmg_Flags: Scaled</c>).</summary>
    public class SpellRulesResolverTests
    {
        private static MesFile Mes(params (int k, string v)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach (var (k, v) in entries) list.Add(new KeyValuePair<int, string>(k, v));
            return new MesFile(list);
        }

        // magictech.mes: component type names at key 10 + MTC index (Damage = 6 → key 16, Heal = 12 → key 22).
        private static MesFile ComponentNames() => Mes((16, "Damage"), (22, "Heal"));

        [TestCase(6, false, 3)]
        [TestCase(6, true, 6)]
        [TestCase(10, false, 5)]
        [TestCase(9, false, 5)]
        public void ActualMasteryCharge_RoundsUpBeforeDwarf(int cost, bool dwarf, int expected)
        {
            var spell = new Spell { Id = 1, FatigueCost = cost };
            Assert.AreEqual(expected, SpellRules.ChargeCost(spell, dwarf, true));
            spell.Id = 140;
            Assert.AreEqual(cost * (dwarf ? 2 : 1), SpellRules.ChargeCost(spell, dwarf, true));
        }

        [Test]
        public void Damage_Spell_Parses_Cost_Range_College_Level_And_DamageRange()
        {
            // num 2 → college 0 (Conveyance), level 2%5+1 = 3. key base = 1000 + 50*2 = 1100.
            var names = Mes((2, "Fireball"));
            var rules = Mes((1101, "IQ: 5, Cost: 12, Range: 8, Info: aggressive"),
                            (1105, "[Begin], Type: Damage, DmgType: Dmg_Fire, Dmg: 6-12, Dmg_Flags: Scaled"));
            var r = new SpellRulesResolver(names, rules, ComponentNames());

            Spell s = r.Build(2, out int unmodelled);
            Assert.IsNotNull(s);
            Assert.AreEqual("Fireball", s.Name);
            Assert.AreEqual(MagickCollege.Conveyance, s.College);
            Assert.AreEqual(3, s.Level);
            Assert.AreEqual(12, s.FatigueCost);
            Assert.AreEqual(5, s.MinWillpower);
            Assert.AreEqual(8, s.Range);
            Assert.AreEqual(SpellTarget.Other, s.Target);
            Assert.IsTrue(s.HasDamage);
            Assert.AreEqual(6, s.DamageMin[3]);  // DamageType.Fire = index 3 — the RAW range, no averaging
            Assert.AreEqual(12, s.DamageMax[3]);
            Assert.IsTrue(s.DamageScaled);       // Dmg_Flags: Scaled ⇒ aptitude walks the range, no roll
            Assert.IsTrue(s.Offensive);          // Info: aggressive
            Assert.AreEqual(0, unmodelled);
        }

        [Test]
        public void Heal_Spell_Parses_Heal_And_Defaults_To_Self()
        {
            // num 3 → key base 1150.
            var names = Mes((3, "Cure"));
            var rules = Mes((1151, "Cost: 4"),
                            (1155, "[Begin], Type: Heal, Dmg: 5-30, Dmg_Flags: Scaled"));
            var r = new SpellRulesResolver(names, rules, ComponentNames());

            Spell s = r.Build(3, out _);
            Assert.AreEqual(5, s.HealMin);
            Assert.AreEqual(30, s.HealMax);
            Assert.IsTrue(s.HealScaled);
            Assert.IsFalse(s.HasDamage);
            Assert.AreEqual(SpellTarget.Self, s.Target);
        }

        [Test]
        public void Header_Parses_Maintain_Duration_And_Resist()
        {
            // Real data shapes: "Maintain: (1 @ 10)", "Duration: (0 @ 2), DurationStatInfo: (21 @ 180)",
            // "Resist: (stat_constitution @ -5)".
            var names = Mes((2, "Body of Stone"));
            var rules = Mes((1101, "Cost: 15, Maintain: (1 @ 10), Resist: (stat_constitution @ -5), Info: friendly"));
            Spell s = new SpellRulesResolver(names, rules, ComponentNames()).Build(2, out _);

            Assert.AreEqual(1, s.MaintainCost);
            Assert.AreEqual(10, s.MaintainPeriod);
            Assert.IsTrue(s.IsMaintained);
            Assert.AreEqual(2, s.ResistStat);   // stat_constitution = STAT index 2
            Assert.AreEqual(-5, s.ResistValue);
            Assert.IsFalse(s.Offensive);        // friendly, no damage
        }

        [Test]
        public void Header_Parses_StatDriven_Duration()
        {
            var names = Mes((2, "Timed effect"));
            var rules = Mes((1101, "Cost: 10, Duration: (0 @ 2), DurationStatInfo: (21 @ 180)"));
            Spell s = new SpellRulesResolver(names, rules, ComponentNames()).Build(2, out _);

            Assert.IsTrue(s.HasDuration);
            Assert.AreEqual(0, s.DurationPeriod);
            Assert.AreEqual(2, s.DurationStat);      // scales with Constitution
            Assert.AreEqual(21, s.DurationLevel);
            Assert.AreEqual(180, s.DurationModifier);
            // 0x4542E9 applies the one-second minimum before adding the Constitution term.
            Assert.AreEqual(2341f, SpellRules.DurationSeconds(s, casterStatLevel: 8, masteredCollege: false));
        }

        [Test]
        public void UnnamedSpell_IsNull()
        {
            var r = new SpellRulesResolver(Mes((0, "Only")), Mes(), ComponentNames());
            Assert.IsNull(r.Build(5, out _));
        }

        [Test]
        public void Aggressive_Info_MakesOffensive_Curse()
        {
            // num 2 → key base 1100: +0 AoE (real Harm shape: plain AoE + [Begin]AoE), +1 Info: aggressive.
            var rules = Mes((1100, "AoE: Tgt_None, [Begin]AoE: Tgt_Obj_T_Critter | Tgt_Obj_No_Self"),
                            (1101, "Cost: 5, Info: aggressive"));
            Spell s = new SpellRulesResolver(Mes((2, "Curse")), rules, Mes()).Build(2, out _);
            Assert.AreEqual(SpellTarget.Other, s.Target);
            Assert.IsTrue(s.Offensive);
            Assert.AreEqual(0, s.AoeRadius); // single-target
        }

        [Test]
        public void Parses_AoE_Radius_From_BeginList()
        {
            // Real Fireflash shape: tile-targeted with a [Begin]Radius and a [Callback] list that must NOT
            // leak into targeting.
            var rules = Mes((1100, "AoE: Tgt_None, [Begin]AoE: Tgt_Tile | Tgt_Obj_Radius | Tgt_Obj_No_Self, " +
                                   "[Begin]Radius: 2, [Callback]AoE: Tgt_Summoned"));
            Spell s = new SpellRulesResolver(Mes((2, "Fireflash")), rules, Mes()).Build(2, out _);
            Assert.AreEqual(2, s.AoeRadius);
            Assert.AreEqual(SpellTarget.Location, s.Target); // Tgt_Tile ⇒ ground-targeted
        }

        [Test]
        public void EndAoE_DoesNotLeakInto_Targeting()
        {
            // Strength-of-Earth shape: the [End]AoE list mentions Tgt_Object but BEGIN targeting is the
            // critter filter — the spell targets a critter, not a tile/self.
            var rules = Mes((1100, "AoE: Tgt_None, [Begin]AoE: Tgt_Obj_T_Critter, [End]AoE: Tgt_Object"));
            Spell s = new SpellRulesResolver(Mes((2, "Strength of Earth")), rules, Mes()).Build(2, out _);
            Assert.AreEqual(SpellTarget.Other, s.Target);
        }

        [Test]
        public void SelfBuff_Targets_Self_NotOffensive()
        {
            // num 3 → key base 1150: +0 AoE = Tgt_Self.
            Spell s = new SpellRulesResolver(Mes((3, "Bless")), Mes((1150, "AoE: Tgt_Self")), Mes()).Build(3, out _);
            Assert.AreEqual(SpellTarget.Self, s.Target);
            Assert.IsFalse(s.Offensive);
        }

        [Test]
        public void Parses_Effect_Num_Count_And_Summon_Proto()
        {
            // num 2 → key base 1100; magictech.mes type names: Effect = MTC 9 (key 19), Summon = MTC 18 (key 28).
            // The [End] Remove line must not overwrite the Add side.
            var names = Mes((2, "Bless"));
            var rules = Mes((1101, "Cost: 5, Duration: (40 @ -1)"),
                            (1105, "[Begin], Type: Effect, 70, Add, Count: 4"),
                            (1106, "[Begin], Type: Summon, Proto: 5012"),
                            (1107, "[End], Type: Effect, 70, Remove, Count: 4"));
            var comp = Mes((19, "Effect"), (28, "Summon"));
            var r = new SpellRulesResolver(names, rules, comp);

            Spell s = r.Build(2, out _);
            Assert.AreEqual(70, s.EffectNum);
            Assert.AreEqual(4, s.EffectCount);
            Assert.AreEqual(40, s.DurationPeriod);
            Assert.AreEqual(-1, s.DurationStat);
            Assert.AreEqual(5012, s.SummonProto);
            Assert.AreEqual(40f, SpellRules.DurationSeconds(s, 0, false));
        }

        [TestCase(139, 7950, false)]
        [TestCase(140, 10000, true)]
        [TestCase(216, 13800, true)]
        [TestCase(222, 14100, true)]
        public void Catalog_UsesNativeTechOffset(int id, int key, bool isTech)
        {
            var rules = Mes((key, "AoE: Tgt_Object"), (key + 1, "Cost: 17, IQ: 20"));
            Spell spell = new SpellRulesResolver(Mes((id, "Catalog effect")), rules, Mes()).Build(id, out _);
            Assert.AreEqual(17, spell.FatigueCost);
            Assert.AreEqual(isTech, spell.IsTech);
            Assert.AreEqual(0, spell.MinWillpower);
        }

        [Test]
        public void BuildCatalog_IncludesItemPowersWithoutChangingLearnableCatalog()
        {
            var resolver = new SpellRulesResolver(Mes((0, "Spell"), (80, "Item"), (216, "Spirit")), Mes(), Mes());
            Assert.AreEqual(1, resolver.BuildAll().Count);
            Assert.AreEqual(3, resolver.BuildCatalog().Count);
            Assert.IsNull(resolver.Build(-1, out _));
            Assert.IsNull(resolver.Build(223, out _));
        }

        [Test]
        public void TechSpirit_ParsesActualProgramWithoutPayloadOverride()
        {
            var rules = Mes((13800, "AoE: Tgt_None, [Begin]AoE: Tgt_Obj_T_Critter | Tgt_Obj_ST_Critter_Dead, [End]AoE: Tgt_Object"),
                (13801, "Cost: 0, Maintain: (0 @ 86400), DurationTriggerCount: 80000"),
                (13805, "[Begin], Type: ObjFlag, obj_f_spell_flags, OSF_SPOKEN_WITH_DEAD, FLAG_ON"),
                (13806, "[End], Type: ObjFlag, obj_f_spell_flags, OSF_SPOKEN_WITH_DEAD, FLAG_OFF"));
            Spell spell = new SpellRulesResolver(Mes((216, "Conjure Spirit")), rules, Mes((26, "ObjFlag"))).Build(216, out _);
            Assert.IsTrue(spell.RaisesSpirit);
            Assert.AreEqual(86400, spell.MaintainPeriod);
            Assert.AreEqual(2, spell.Components.Count);
            Assert.AreEqual(0x02000000u, spell.Components[0].FlagMask);
            Assert.IsFalse(spell.Components[1].FlagOn);
        }

        [Test]
        public void Program_KeepsActionOrderAndDoesNotFoldRepeatingDamageIntoBegin()
        {
            var rules = Mes((1105, "[Begin], Type: Damage, Dmg: 2-8"),
                (1106, "[Maintain], Type: Damage, Dmg: 1-8"),
                (1107, "[End], Type: Damage, Dmg_Flags: Stunned"),
                (1108, "[Callback], Type: Damage, Dmg: 50-100, Dmg_Flags: Scaled"),
                (1109, "[EndCallback], Type: Damage, Dmg_Flags: Full | Death"));
            Spell spell = new SpellRulesResolver(Mes((2, "Program")), rules, ComponentNames()).Build(2, out int unmodelled);
            Assert.AreEqual(0, unmodelled);
            Assert.AreEqual(2, spell.DamageMin[0]);
            Assert.AreEqual(8, spell.DamageMax[0]);
            Assert.AreEqual(5, spell.Components.Count);
            Assert.AreEqual(SpellStage.Maintain, spell.Components[1].Stage);
            Assert.AreEqual(SpellStage.End, spell.Components[2].Stage);
            Assert.AreEqual(0x40u, spell.Components[2].DamageFlags);
            Assert.IsTrue(spell.Components[3].Scaled);
            Assert.AreEqual(0x5u, spell.Components[4].DamageFlags);
            Assert.AreEqual(4, spell.Components[4].Sequence);
        }

        [Test]
        public void Program_RetainsZeroAmountDamageAndFullResurrectionHealing()
        {
            var rules = Mes((1105, "[Begin], Type: Damage, Dmg: 0, Dmg_Flags: Weap_Dropped"),
                (1106, "[Callback], Type: Heal, Dmg_Flags: Full | Reanimate | Scars | Crippling"));
            Spell spell = new SpellRulesResolver(Mes((2, "Program")), rules, ComponentNames()).Build(2, out _);
            Assert.IsTrue(spell.HasDamage);
            Assert.IsTrue(spell.HasHeal);
            Assert.AreEqual(0x2000u, spell.Components[0].DamageFlags);
            Assert.AreEqual(0x401E03u, spell.Components[1].DamageFlags);
        }

        [Test]
        public void AuthoredMagicDamage_UsesFatigueType()
        {
            var rules = Mes((1105, "[Begin], Type: Damage, DmgType: Dmg_Magic, Dmg: 2-8"));
            Spell spell = new SpellRulesResolver(Mes((2, "Stinking Cloud")), rules, ComponentNames()).Build(2, out _);
            Assert.AreEqual(4, spell.Components[0].DamageType);
            Assert.AreEqual(2, spell.DamageMin[4]);
            Assert.AreEqual(0, spell.DamageMin[0]);
        }

        [Test]
        public void Targeting_CombinesCommonAndStageFlagsAndPreservesComponentSelectors()
        {
            var rules = Mes((1100, "AoE: Tgt_Obj_No_Self, Radius: 7, Count: 4, AoE_NO_SF: OSF_INVISIBLE, " +
                "[Begin]AoE: Tgt_Tile | Tgt_Obj_Radius, [Begin]Radius: 2, [End]AoE: Tgt_Summoned, [End]Radius: 9"),
                (1105, "[Begin], AoE: Tgt_Obj_T_Critter, AoE_SF: OSF_BODY_OF_AIR, " +
                "Apply_AoE: Tgt_Self | Tgt_Tile, Type: Damage, Dmg: 30-50"));
            Spell spell = new SpellRulesResolver(Mes((2, "Program")), rules, ComponentNames()).Build(2, out _);
            Assert.AreEqual(2, spell.AoeRadius);
            Assert.AreEqual(SpellTargetFlags.Object | SpellTargetFlags.ObjNoSelf | SpellTargetFlags.Tile | SpellTargetFlags.ObjRadius,
                spell.StageTargets[0].Flags);
            Assert.AreEqual(SpellTargetFlags.Object | SpellTargetFlags.ObjNoSelf | SpellTargetFlags.Summoned, spell.StageTargets[2].Flags);
            Assert.AreEqual(4, spell.StageTargets[0].Count);
            Assert.AreEqual(9, spell.StageTargets[2].Radius);
            Assert.AreEqual(1u, spell.StageTargets[0].ExcludedSpellFlags);
            Assert.AreEqual(SpellTargetFlags.Object | SpellTargetFlags.ObjTCritter, spell.Components[0].Targets.Flags);
            Assert.AreEqual(4u, spell.Components[0].Targets.RequiredSpellFlags);
            Assert.AreEqual(2, spell.Components[0].Targets.Radius);
            Assert.AreEqual(SpellTargetFlags.Self | SpellTargetFlags.Tile, spell.Components[0].ApplyTargets.Flags);
        }

        [Test]
        public void Header_ParsesCostsCancellationRestrictionsAndAIAtTheirNativeOffsets()
        {
            var rules = Mes((1101, "Cost: 5, ChargeBeginCost: 0, ChargesFromCells: 1, Disabled: 1, Info: may_be_aggressive"),
                (1102, "CastingAnim: 3, Missile: 4, Is_Tech: 1"),
                (1103, "No_Stack: 1, Cancels_SF: OSF_INVISIBLE | OSF_SHRUNK, Cancels_EnvSF: OSF_DETECTING_TRAPS, " +
                    "Disallowed_SF: OSF_BONDS_OF_MAGIC, Disallowed_TSF: OSF_STONED, Disallowed_TCF: OCF_PARALYZED, ItemTriggers: Item_Used"),
                (1104, "AI_Offensive: 6, AI_Defensive: (7 @ 1), AI_Flee: 3, AI_CurePoison: 4, AI_Resurrect: 8, No_Resist: 0, No_Reflect: 0"));
            Spell spell = new SpellRulesResolver(Mes((2, "Program")), rules, Mes()).Build(2, out _);
            Assert.AreEqual(5, spell.FatigueCost);
            Assert.IsFalse(spell.ChargeBeginCost);
            Assert.IsTrue(spell.ChargesFromCells);
            Assert.IsFalse(spell.Enabled);
            Assert.IsTrue(spell.IsTech);
            Assert.IsTrue(spell.Friendly);
            Assert.IsTrue(spell.Offensive);
            Assert.AreEqual(0x80001u, spell.CancelsSpellFlags);
            Assert.AreEqual(0x100u, spell.CancelsEnvironmentSpellFlags);
            Assert.AreEqual(0x1000u, spell.DisallowedCasterSpellFlags);
            Assert.AreEqual(0x10000u, spell.DisallowedTargetSpellFlags);
            Assert.AreEqual(0x40u, spell.DisallowedTargetCritterFlags);
            Assert.AreEqual(0x3000u, spell.ItemTriggers); // Native Item_Used also sets Target_Attacker.
            Assert.AreEqual(6, spell.AiOffensive);
            Assert.AreEqual(7, spell.AiDefensive);
            Assert.AreEqual(1, spell.AiDefensive2);
            Assert.AreEqual(3, spell.AiFlee);
            Assert.AreEqual(4, spell.AiCurePoison);
            Assert.AreEqual(8, spell.AiResurrect);
            Assert.IsTrue(spell.NoResist);
            Assert.IsTrue(spell.NoReflect);
        }

        [Test]
        public void Program_ParsesBranchCastGoalsAndScaledEffects()
        {
            var rules = Mes((1105, "[Begin], Type: AGoal, anim_goal_knockback, SubGoal: 1"),
                (1106, "[Begin], Type: Cast, Spell: 205"),
                (1107, "[Maintain], Type: ChargeNBranch, Cost: 1, Branch: 4"),
                (1108, "[Begin], Type: Effect, 0, Add, Count: 2, Scaled: 3, Cause: Tech"),
                (1109, "[Begin], Type: Dispel"));
            var names = Mes((11, "AGoal"), (14, "Cast"), (15, "ChargeNBranch"), (19, "Effect"), (18, "Dispel"));
            Spell spell = new SpellRulesResolver(Mes((2, "Program")), rules, names).Build(2, out _);
            Assert.AreEqual(43, spell.Components[0].Goal);
            Assert.AreEqual(1, spell.Components[0].SubGoal);
            Assert.AreEqual(205, spell.Components[1].SpellId);
            Assert.AreEqual(4, spell.Components[2].Branch);
            Assert.AreEqual(1, spell.Components[2].Cost);
            Assert.AreEqual(0, spell.Components[3].EffectNum);
            Assert.AreEqual(3, spell.Components[3].EffectScale);
            Assert.AreEqual(8, spell.Components[3].Cause);
            Assert.AreEqual(SpellComponentType.Dispel, spell.Components[4].Type);
        }

        [Test]
        public void Mastery_DoublesBothDurationTicksAndUpkeepInterval()
        {
            var spell = new Spell { DurationPeriod = 10, DurationTriggerCount = 2, MaintainPeriod = 4 };
            Assert.AreEqual(20f, SpellRules.DurationIntervalSeconds(spell, 0, true));
            Assert.AreEqual(60f, SpellRules.DurationSeconds(spell, 0, true));
            Assert.AreEqual(8f, SpellRules.MaintainIntervalSeconds(spell, true));
        }
    }
}
