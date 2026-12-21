using System;

namespace Arcanum.Magick
{
    public sealed partial class SpellRulesResolver
    {
        private static readonly string[] StageNames = { "Begin", "Maintain", "End", "Callback", "EndCallback" };
        private static readonly string[] GoalNames =
        {
            "anim_goal_animate", "anim_goal_knockback", "anim_goal_follow",
            "anim_goal_floating", "anim_goal_destroy_obj", "anim_goal_knock_down"
        };
        private static readonly int[] GoalValues = { 0, 43, 24, 44, 32, 62 };
        private static readonly string[] CauseNames =
        {
            "Race", "Background", "Class", "Bless", "Curse", "Item", "Spell", "Injury", "Tech", "Gender"
        };
        private static readonly string[] DamageFlagNames =
        {
            "None", "Full", "Resurrect", "Reanimate", "Death", "Stunned", "Scars", "Scaled", "Weap_Dropped", "Crippling"
        };
        private static readonly uint[] DamageFlagValues =
        {
            0, 0x1, 0x2, 0x400002, 0x4, 0x40, 0x1000, 0x800000, 0x2000, 0xE00
        };

        private void ParseProgram(Spell spell, int key)
        {
            string header = _spellList?.Get(key + 1);
            spell.ChargesFromCells = ParseNamed(header, "ChargesFromCells:", 0) != 0;
            spell.ChargeBeginCost = ParseNamed(header, "ChargeBeginCost:", 1) != 0;
            spell.Enabled = ParseNamed(header, "Disabled:", 0) == 0;
            string info = NamedToken(header, "Info:");
            spell.Friendly = Eq(info, "friendly") || Eq(info, "may_be_aggressive");

            string animation = _spellList?.Get(key + 2);
            spell.CastingAnimation = ParseNamed(animation, "CastingAnim:", -1);
            spell.Missile = ParseNamed(animation, "Missile:", -1);
            spell.IsTech |= ParseNamed(animation, "Is_Tech:", 0) != 0;

            string flags = _spellList?.Get(key + 3);
            spell.NoStack = ParseNamed(flags, "No_Stack:", 0);
            spell.CancelsSpellFlags = SpellFlagLookup.Object(NamedToken(flags, "Cancels_SF:"));
            spell.CancelsEnvironmentSpellFlags = SpellFlagLookup.Object(NamedToken(flags, "Cancels_EnvSF:"));
            spell.DisallowedCasterSpellFlags = SpellFlagLookup.Object(NamedToken(flags, "Disallowed_SF:"));
            spell.DisallowedTargetSpellFlags = SpellFlagLookup.Object(NamedToken(flags, "Disallowed_TSF:"));
            spell.DisallowedTargetCritterFlags = SpellFlagLookup.Object(NamedToken(flags, "Disallowed_TCF:"));
            spell.ItemTriggers = SpellFlagLookup.Item(NamedToken(flags, "ItemTriggers:"));

            string ai = _spellList?.Get(key + 4);
            // The native flags are enabled by the presence of a parseable key, even "No_Resist: 0".
            spell.NoResist = ParseNamed(ai, "No_Resist:", int.MinValue) != int.MinValue;
            spell.NoReflect = ParseNamed(ai, "No_Reflect:", int.MinValue) != int.MinValue;
            spell.AiFlee = ParseNamed(ai, "AI_Flee:", -1);
            spell.AiSummon = ParseNamed(ai, "AI_Summon:", spell.AiSummon);
            spell.AiOffensive = ParseNamed(ai, "AI_Offensive:", spell.AiOffensive);
            if (ParseComplex(ai, "AI_Defensive:", out int defensive, out int defensiveTarget))
            {
                spell.AiDefensive = defensive;
                spell.AiDefensive2 = defensiveTarget;
            }
            spell.AiHealLight = ParseNamed(ai, "AI_HealingLight:", spell.AiHealLight);
            spell.AiHealMedium = ParseNamed(ai, "AI_HealingMedium:", spell.AiHealMedium);
            spell.AiHealHeavy = ParseNamed(ai, "AI_HealingHeavy:", spell.AiHealHeavy);
            spell.AiCurePoison = ParseNamed(ai, "AI_CurePoison:", -1);
            spell.AiFatigueRecover = ParseNamed(ai, "AI_FatigueRecover:", spell.AiFatigueRecover);
            spell.AiResurrect = ParseNamed(ai, "AI_Resurrect:", -1);

            string targeting = _spellList?.Get(key);
            SpellTargetParameters common = ParseTargets(targeting, "", 0);
            for (int stage = 0; stage < StageNames.Length; stage++)
            {
                SpellTargetParameters target = ParseTargets(targeting, "[" + StageNames[stage] + "]", common.Radius);
                target.Flags |= common.Flags;
                target.RequiredSpellFlags |= common.RequiredSpellFlags;
                target.ExcludedSpellFlags |= common.ExcludedSpellFlags;
                if (target.Count < 0) target.Count = common.Count;
                // These three targeting exceptions are explicitly part of magictech_build_aoe_info.
                if (spell.Id != 1 && spell.Id != 2 && spell.Id != 9)
                    target.Flags |= SpellTargetFlags.ObjNoInvulnerable;
                spell.StageTargets[stage] = target;
            }

            for (int i = 0; i < CompCount; i++)
            {
                string entry = _spellList?.Get(key + CompFirst + i);
                if (entry == null) break; // Native component programs stop at the first missing entry.
                int type = ComponentType(entry);
                if (type < 0) continue;
                SpellStage stage = ParseStage(entry);
                var component = new SpellComponent
                {
                    Stage = stage,
                    Type = (SpellComponentType)type,
                    Sequence = i,
                    Targets = ParseTargets(entry, "", spell.StageTargets[(int)stage].Radius),
                    ApplyTargets = ParseTargets(entry, "Apply_", 0),
                    ItemTriggers = SpellFlagLookup.Item(NamedToken(entry, "ItemTriggers:")),
                };
                ParseComponentPayload(component, entry);
                spell.Components.Add(component);
            }
        }

        private static SpellStage ParseStage(string entry)
        {
            string first = entry?.TrimStart();
            for (int i = 0; i < StageNames.Length; i++)
                if (first != null && first.StartsWith("[" + StageNames[i] + "]", StringComparison.OrdinalIgnoreCase))
                    return (SpellStage)i;
            return SpellStage.Begin;
        }

        private static SpellTargetParameters ParseTargets(string entry, string prefix, int radius)
        {
            return new SpellTargetParameters
            {
                Flags = SpellFlagLookup.Target(NamedToken(entry, prefix + "AoE:")),
                RequiredSpellFlags = SpellFlagLookup.Object(NamedToken(entry, prefix + "AoE_SF:")),
                ExcludedSpellFlags = SpellFlagLookup.Object(NamedToken(entry, prefix + "AoE_NO_SF:")),
                Radius = ParseNamed(entry, prefix + "Radius:", radius),
                Count = ParseNamed(entry, prefix + "Count:", -1),
            };
        }

        private static void ParseComponentPayload(SpellComponent component, string entry)
        {
            int start = FindKey(entry, "Type:");
            int comma = start >= 0 ? entry.IndexOf(',', start) : -1;
            string[] args = comma >= 0 ? entry.Substring(comma + 1).Split(',') : Array.Empty<string>();
            for (int i = 0; i < args.Length; i++) args[i] = args[i].Trim();
            string first = args.Length > 0 ? args[0] : "";
            string second = args.Length > 1 ? args[1] : "";
            switch (component.Type)
            {
                case SpellComponentType.AGoal:
                case SpellComponentType.AGoalTerminate:
                    for (int i = 0; i < GoalNames.Length; i++)
                        if (Eq(first, GoalNames[i])) component.Goal = GoalValues[i];
                    component.SubGoal = ParseNamed(entry, "SubGoal:", 0);
                    break;
                case SpellComponentType.AiRedirect:
                    component.FlagMask = SpellFlagLookup.Object(first);
                    component.MinIntelligence = ParseNamed(entry, "MinIQ:", -1);
                    break;
                case SpellComponentType.Cast:
                    component.SpellId = ParseNamed(entry, "Spell:", 10000);
                    break;
                case SpellComponentType.ChargeNBranch:
                    component.Cost = ParseNamed(entry, "Cost:", 0);
                    component.Branch = ParseNamed(entry, "Branch:", -1);
                    break;
                case SpellComponentType.Damage:
                case SpellComponentType.Heal:
                    ParseRange(entry, "Dmg:", out component.Min, out component.Max);
                    component.DamageType = MatchDmgType(entry);
                    string damageFlags = NamedToken(entry, "Dmg_Flags:");
                    if (damageFlags != null)
                        foreach (string token in damageFlags.Split('|'))
                            for (int i = 0; i < DamageFlagNames.Length; i++)
                                if (Eq(token.Trim(), DamageFlagNames[i])) component.DamageFlags |= DamageFlagValues[i];
                    component.Scaled = (component.DamageFlags & 0x800000) != 0;
                    break;
                case SpellComponentType.Effect:
                    component.EffectNum = int.TryParse(first, out int effect) ? effect : -1;
                    component.Remove = Eq(second, "Remove");
                    component.Count = ParseNamed(entry, "Count:", 1);
                    component.EffectScale = ParseNamed(entry, "Scaled:", 0);
                    string cause = NamedToken(entry, "Cause:");
                    for (int i = 0; i < CauseNames.Length; i++)
                        if (Eq(cause, CauseNames[i])) component.Cause = i;
                    break;
                case SpellComponentType.EnvFlag:
                    component.FlagField = "obj_f_spell_flags";
                    component.FlagMask = SpellFlagLookup.Object(first);
                    component.FlagOn = Eq(second, "FLAG_ON");
                    break;
                case SpellComponentType.EyeCandy:
                    component.EyeCandy = int.TryParse(first, out int eyeCandy) ? eyeCandy : -1;
                    component.Remove = Eq(second, "Remove");
                    component.Play = NamedToken(entry, "Play:");
                    break;
                case SpellComponentType.Interrupt:
                    component.SpellId = ParseNamed(entry, "MagicTech:", 10000);
                    break;
                case SpellComponentType.Movement:
                    component.Movement = NamedToken(entry, "Move_Location:");
                    component.TileRadius = ParseNamed(entry, "Tile_Radius:", 0);
                    break;
                case SpellComponentType.ObjFlag:
                    component.FlagField = first;
                    component.FlagMask = SpellFlagLookup.Object(second);
                    component.FlagOn = args.Length > 2 && Eq(args[2], "FLAG_ON");
                    break;
                case SpellComponentType.Recharge:
                    component.Value = int.TryParse(first, out int recharge) ? recharge : 0;
                    component.Max = ParseNamed(entry, "Max:", 9999);
                    break;
                case SpellComponentType.Summon:
                    component.Proto = ParseNamed(entry, "Proto:", -1);
                    component.SummonList = ParseNamed(entry, "List:", -1);
                    component.ClearFaction = ParseNamed(entry, "Clear_Faction:", 0) != 0;
                    component.Palette = ParseNamed(entry, "Palette:", 0);
                    break;
                case SpellComponentType.TestNBranch:
                    component.TraitField = string.Equals(first, "HP_Damage", StringComparison.OrdinalIgnoreCase) ? "obj_f_hp_damage" : first;
                    component.Comparison = second;
                    component.Value = ParseNamed(entry, "TestVal:", 0);
                    component.Branch = ParseNamed(entry, "Branch:", -1);
                    break;
                case SpellComponentType.Trait:
                    component.TraitField = first;
                    component.Value = int.TryParse(second, out int value) ? value : 0;
                    component.Palette = ParseNamed(entry, "Palette:", 0);
                    break;
                case SpellComponentType.TraitIdx:
                    component.TraitField = first;
                    component.TraitIndex = second;
                    component.Value = args.Length > 2 && int.TryParse(args[2], out int indexedValue) ? indexedValue : 0;
                    break;
                case SpellComponentType.Trait64:
                    component.TraitField = first;
                    component.ValueSource = second;
                    break;
            }
        }
    }
}
