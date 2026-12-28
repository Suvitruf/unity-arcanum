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
        private const int ValidItemAiAction = 0x00200000;
        private const int MaxMagicTechAiEntries = 200;

        // mt_ai_populate writes into a cache slot only on the first miss. On a hit it copies
        // all lists to the caller, so subsequent category misses populate the temporary copy.
        private sealed class MagicChoices
        {
            public WorldObject Actor;
            public NpcMagicCategory Category;
            public List<(Spell Spell, WorldObject Item)> Entries;
        }

        private readonly MagicChoices[] _magicChoices = new MagicChoices[40];
        private int _nextMagicChoice;

        internal void InvalidateMagicChoices(WorldObject body, WorldObject exhausted = null)
        {
            for (int i = 0; i < _magicChoices.Length; i++)
            {
                MagicChoices choices = _magicChoices[i];
                if (choices == null || choices.Actor != body) continue;
                if (!exhausted || choices.Entries.Exists(entry => entry.Item == exhausted)) _magicChoices[i] = null;
                return;
            }
        }

        private List<(Spell Spell, WorldObject Item)> MagicEntries(Critter caster, NpcMagicCategory category,
            bool hasPcLeader, int fatiguePercent)
        {
            WorldObject body = caster.Body;
            int empty = -1;
            bool cached = false;
            for (int i = 0; i < _magicChoices.Length; i++)
            {
                MagicChoices choices = _magicChoices[i];
                if (choices == null || !choices.Actor) { if (empty < 0) empty = i; continue; }
                if (choices.Actor != body) continue;
                if (choices.Category == category && choices.Entries.Count > 0) return choices.Entries;
                cached = true;
                break;
            }
            var entries = new List<(Spell Spell, WorldObject Item)>();
            bool preferItems = (body.CritterFlags & CombatScriptCallbacks.CombatModeFlag) != 0 && fatiguePercent <= 50;
            if (preferItems) AddMagicItems(caster, hasPcLeader, category, entries);
            if (entries.Count == 0 && caster.MagickPoints > 0)
            {
                foreach (Spell candidate in caster.Spells.Known)
                    if (candidate.Id >= 0 && candidate.Id < SpellRulesResolver.MagickSpellCount && Priority(candidate, category) != -1)
                        entries.Add((candidate, null));
                entries.Sort((a, b) => Priority(b.Spell, category).CompareTo(Priority(a.Spell, category)));
            }
            if (!preferItems && entries.Count == 0) AddMagicItems(caster, hasPcLeader, category, entries);
            if (!cached)
            {
                if (empty < 0)
                {
                    empty = _nextMagicChoice;
                    _nextMagicChoice = (_nextMagicChoice + 1) % _magicChoices.Length;
                }
                _magicChoices[empty] = new MagicChoices { Actor = body, Category = category, Entries = entries };
            }
            return entries;
        }

        public bool ChooseFleeMagic(Critter caster, out Spell spell, out WorldObject item)
        {
            bool selected = ChooseMagic(caster, caster?.Body, NpcMagicCategory.Flee, out NpcMagicAction action);
            spell = action.Spell;
            item = action.Item;
            return selected;
        }

        private bool ChooseMagic(Critter caster, WorldObject requestedTarget, NpcMagicCategory category, out NpcMagicAction action)
        {
            action = default;
            if (caster == null || !caster.Body || !requestedTarget) return false;
            WorldObject body = caster.Body;
            IReadOnlyList<Spell> known = caster.Spells.Known;
            if (known.Count == 0 && (body.Inventory == null || body.Inventory.Count == 0)) return false;

            bool hasPcLeader = FollowerRules.PcLeader(body, FindNpcLeader);
            int fatiguePercent = FatiguePercent(caster);
            var entries = MagicEntries(caster, category, hasPcLeader, fatiguePercent);
            if (entries.Count == 0) return false;

            int start = Random.Range(1, 101) >= 80 ? Random.Range(0, entries.Count) : 0;
            for (int i = 0; i < entries.Count; i++)
            {
                (Spell candidate, WorldObject source) = entries[(start + i) % entries.Count];
                if (!ReferenceEquals(source, null) && (!source || (source.ObjectFlags & 1) != 0)) continue;
                WorldObject target = category == NpcMagicCategory.Defensive && (candidate?.AiDefensive2 ?? 0) == 0
                    ? body : requestedTarget;
                if (candidate != null && !CanChooseMagic(caster, candidate, source, target, fatiguePercent, hasPcLeader)) continue;
                action = new NpcMagicAction(candidate, source, target);
                return true;
            }
            return false;
        }

        private bool CanChooseMagic(Critter caster, Spell spell, WorldObject item, WorldObject target, int fatiguePercent, bool hasPcLeader)
        {
            if (IsUnderSpell(target, spell.Id)) return false;
            int intelligence = caster.Stats.Effective(Stat.Intelligence);
            if (spell.IsMaintained && intelligence / 4 == (Casting.Maintenance?.CountFor(caster) ?? 0)) return false;
            if (!item)
            {
                if (!hasPcLeader && fatiguePercent < 20) return false;
                if (SpellRules.CastCost(spell, caster.Race == Race.Dwarf, Casting.Mastered(caster, spell)) >= caster.Stats.Fatigue
                    || intelligence < 5 || spell.MinWillpower > caster.Stats.Effective(Stat.Willpower)) return false;
                if ((caster.Body.NpcFlags & 0x40000) != 0 && !IsHighestKnownSpell(caster.Spells.Known, spell)) return false;
            }
            if (target == caster.Body) return true;
            bool checkFailure = spell.Id / 5 != (int)MagickCollege.NecromanticWhite
                || (HpPercent(target.EnsureCritter()) > 30 && (!item || fatiguePercent < 80));
            if (checkFailure && AiSpellFailure(item ? _tables.FindSpell(item.ItemSpell) : spell, target) >= 38) return false;
            return _map.State == null || SpellGeometry.CanReach(LiveTileOf(caster.Body), LiveTileOf(target), _map.State.ObjectsAt,
                target, aiSelection: true);
        }

        // magictech_cast_spell_fail_chance is the AI's forecast, with its own d20 save.
        private int AiSpellFailure(Spell spell, WorldObject target)
        {
            if (spell == null || spell.IsTech) return 0;
            Critter critter = target.EnsureCritter();
            if (critter == null) return 0;
            int resistance = SpellHitRules.RawResistance(target);
            if (critter.MagickAptitude < 0) resistance = 100 - (100 - resistance) * (critter.MagickAptitude + 100) / 100;
            int bonus = 0;
            if (resistance > 0 && !spell.HasDamage && !spell.IsMaintained)
            {
                if (spell.ResistStat >= 0) bonus = resistance / 10;
                else if (resistance > 40) return 100;
            }
            if (spell.ResistStat < 0) return resistance;
            int stat = StatLevels.Of(target, spell.ResistStat); // stat_level_get, not the script's reading (magictech.c:3518)
            if (spell.ResistStat == (int)Stat.Willpower && stat >= 20) return 100;
            int difficulty = stat + spell.ResistValue - bonus;
            if (difficulty > 0 && Random.Range(1, 21) <= difficulty)
            {
                if (spell.HasDamage) return Mathf.Max(50, resistance);
                if (!spell.IsMaintained) return 100;
            }
            return resistance;
        }

        private static bool IsHighestKnownSpell(IReadOnlyList<Spell> known, Spell candidate)
        {
            foreach (Spell other in known)
                if (other.Id < SpellRulesResolver.MagickSpellCount && other.College == candidate.College && other.Level > candidate.Level)
                    return false;
            return true;
        }

        // mt_ai.c sub_4CC810 / sub_4CC930: items keep inventory and spell-slot order. A hexed
        // equipped weapon excludes all other inventory choices.
        private void AddMagicItems(Critter caster, bool hasPcLeader, NpcMagicCategory category, List<(Spell Spell, WorldObject Item)> entries)
        {
            List<WorldObject> inventory = caster.Body.Inventory;
            if (inventory == null) return;
            WorldObject weapon = inventory.Find(it => it && it.InvLocation == EquipmentSlots.LocOf(EquipmentSlots.Weapon));
            if (weapon && (weapon.ItemFlags & 0x40) != 0) { AddMagicItem(caster, weapon, hasPcLeader, category, entries); return; }
            foreach (WorldObject it in inventory)
                if (it) AddMagicItem(caster, it, hasPcLeader, category, entries);
        }

        private void AddMagicItem(Critter caster, WorldObject item, bool hasPcLeader, NpcMagicCategory category, List<(Spell Spell, WorldObject Item)> entries)
        {
            // A follower does not drink what somebody asked for: the quest potions are ordinary ones with a name of their own.
            if (hasPcLeader && item.Type == ObjectType.Food && item.NameIndex != (_protos.Get(item.PrototypeNumber)?.NameIndex ?? 0)) return;
            int artType = ArtId.Type(item.ArtId) == ArtId.TypeItem ? (int)(item.ArtId & 0xF) : 0;
            bool identified = (item.ItemFlags & 1) != 0;
            if (item.SpellMana != 0 && (!hasPcLeader || identified || artType == 4 || artType == 5)
                && (item.ItemComplexity <= 0 || caster.MagickAptitude > 0 || ItemPower.EffectivePower(item.ItemComplexity, caster.MagickAptitude) > 0))
            {
                for (int slot = 0; slot < 5 && entries.Count < MaxMagicTechAiEntries; slot++)
                {
                    int id = item.ItemSpellAt(slot);
                    Spell candidate = id >= 0 ? _tables.FindSpell(id) : null;
                    if (candidate != null && Priority(candidate, category) != -1) entries.Add((candidate, item));
                }
            }
            if (entries.Count < MaxMagicTechAiEntries && (item.ItemFlags & ValidItemAiAction) != 0 && item.ItemAiAction == (int)category)
                entries.Add((null, item));
        }

        internal bool IsAiItemUse(WorldObject item)
            => item && item.SpellMana != 0 && (item.ItemSpell < 0 || (_tables.FindSpell(item.ItemSpell)?.ItemTriggers ?? 0) != 0
                || (item.ItemFlags & ValidItemAiAction) != 0);

        // item_use_on_obj passes the item as attachee, the user as triggerer and the target as extra.
        private void UseNpcAiItem(Critter actor, WorldObject item, WorldObject usedOn)
        {
            WorldObject self = actor.Body;
            if (item.Type == ObjectType.Scroll && actor.Stats.Effective(Stat.Intelligence) < 5) return;
            if (!RunAttachedScript(self, item, Sap.Use, usedOn))
            {
                Combat.TrySpend(actor, 4);
                return;
            }
            if (!item || !self || self.IsDead) return;
            if (item.SpellMana != 0 || (item.ItemFlags & 4) != 0)
            {
                Spell primary = _tables.FindSpell(item.ItemSpell);
                if (primary != null && primary.ItemTriggers == 0)
                {
                    DispatchSpell(actor, primary, usedOn, sourceItem: item, consumeItem: false, admitted: FinishUse);
                    return;
                }
                FinishUse();
                return;

                void FinishUse()
                {
                    if (item && !NotifyItemUsed(actor, item, usedOn)) return;
                    if (item) ConsumeItemCastCharge(item);
                }
            }

            Combat.TrySpend(actor, 4);
            if (item.Type == ObjectType.Generic && (item.GenericFlags & OgfIsHealingItem) != 0)
                ActionUseItem(self, item, usedOn, SkillHeal, 0);
            else if (item.Type == ObjectType.Scroll) NotifyObjectConsumed(item);
        }

        private static bool RollItemTrigger(uint flags)
        {
            int chance;
            if ((flags & 0x200) != 0) chance = 10;
            else if ((flags & 0x400) != 0) chance = 20;
            else if ((flags & 0x800) != 0) chance = 40;
            else if ((flags & 0x10) != 0) chance = 66;
            else return true;
            return Random.Range(1, 101) <= chance;
        }
    }
}
