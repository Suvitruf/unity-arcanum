using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public readonly struct NpcMagicAction
    {
        public Spell Spell { get; }
        public WorldObject Item { get; }
        public WorldObject Target { get; }
        public bool Pickup { get; }
        public bool UseHealSkill { get; }

        internal NpcMagicAction(Spell spell, WorldObject item, WorldObject target, bool pickup = false, bool useHealSkill = false)
        {
            Spell = spell;
            Item = item;
            Target = target;
            Pickup = pickup;
            UseHealSkill = useHealSkill;
        }
    }

    public sealed partial class ArcanumSectorDemo
    {
        // OBJ_F_ITEM_AI_ACTION uses these indices in mt_ai.h order.
        private enum NpcMagicCategory { Flee, Summon, Defensive, Offensive, HealLight, HealMedium, HealHeavy, CurePoison, RecoverFatigue, Resurrect }

        private static int Priority(Spell spell, NpcMagicCategory category) => category switch
        {
            NpcMagicCategory.Flee => spell.AiFlee,
            NpcMagicCategory.Summon => spell.AiSummon,
            NpcMagicCategory.Defensive => spell.AiDefensive,
            NpcMagicCategory.Offensive => spell.AiOffensive,
            NpcMagicCategory.HealLight => spell.AiHealLight,
            NpcMagicCategory.HealMedium => spell.AiHealMedium,
            NpcMagicCategory.HealHeavy => spell.AiHealHeavy,
            NpcMagicCategory.CurePoison => spell.AiCurePoison,
            NpcMagicCategory.RecoverFatigue => spell.AiFatigueRecover,
            NpcMagicCategory.Resurrect => spell.AiResurrect,
            _ => -1
        };

        private static int HpPercent(Critter actor) => actor == null || actor.Stats.MaxHp <= 0 ? 100 : 100 * actor.Stats.Hp / actor.Stats.MaxHp;
        private static int FatiguePercent(Critter actor) => actor.Stats.MaxFatigue <= 0 ? 0 : 100 * actor.Stats.Fatigue / actor.Stats.MaxFatigue;

        /// <summary>One combat decision, in ai_heal and sub_4ABC70 order. The selected target may be a patient, the caster or the enemy.</summary>
        public bool ChooseCombatMagic(Critter actor, WorldObject enemy, out NpcMagicAction action)
        {
            action = default;
            if (actor == null || !actor.Body || !enemy || (actor.Body.CritterFlags & WorldObject.OcfFleeing) != 0) return false;
            WorldObject self = actor.Body;
            if (actor.Spells.Known.Count == 0 && (self.Inventory == null || !self.Inventory.Exists(HasAiMagic)))
                return ChooseNpcPickup(self, out action);
            AiParams packet = AiParamsFor(self);
            if (ChoosePatient(actor, true, out action)) return true;
            WorldObject leader = FindNpcLeader(self);
            if (ChooseNpcPickup(self, out action)) return true;
            if (self.Invulnerable || (self.CritterFlags2 & 0x200) != 0) return false;
            if (leader && HpPercent(actor) > 50 && HpPercent(leader.EnsureCritter()) > 50
                && !FollowerRules.StrongerTarget(actor.Level, enemy.EnsureCritter()?.Level ?? 0)) return false;
            if (Random.Range(1, 101) > (packet.MinCombatDistance > 1 ? 50 : 25)) return false;
            // critter_num_followers(false) reads the direct follower array, including forced followers.
            if (FollowerRules.CountFollowers(DirectFollowersOf(self), excludeForced: false) == 0
                && ChooseMagic(actor, self, NpcMagicCategory.Summon, out action)) return true;
            if (packet.DefensiveSpellChance < Random.Range(1, 101)
                && ChooseMagic(actor, enemy, NpcMagicCategory.Defensive, out action)) return true;
            return ChooseMagic(actor, enemy, NpcMagicCategory.Offensive, out action);
        }

        private bool ChooseNpcPickup(WorldObject self, out NpcMagicAction action)
        {
            bool pickup = TryStartNpcPickup(self);
            action = new NpcMagicAction(null, null, self, pickup);
            return pickup;
        }

        private static bool HasAiMagic(WorldObject item)
            => item && ((item.ItemFlags & ValidItemAiAction) != 0 || (item.SpellMana != 0 && (item.ItemSpell >= 0 || item.AdditionalItemSpells != null)));

        private static readonly System.Predicate<WorldObject> HealingSource = IsHealingSource;

        private static bool CanOfferHealing(WorldObject actor) => actor.Type == ObjectType.Npc &&
            (actor.Critter?.Spells.Known.Count > 0 || actor.SubstituteInventoryOid != null ||
            (actor.Inventory != null && actor.Inventory.Exists(HealingSource)));

        private static bool IsHealingSource(WorldObject item) => item && (HasAiMagic(item) ||
            (item.Type == ObjectType.Generic && (item.GenericFlags & OgfIsHealingItem) != 0));

        internal bool ChoosePatient(Critter actor, bool danger, out NpcMagicAction action)
        {
            action = default;
            WorldObject self = actor.Body;
            if (!self || IsAsleep(self) || (self.CritterFlags & WorldObject.OcfFleeing) != 0) return false;
            bool force = (self.CritterFlags & CombatScriptCallbacks.CombatModeFlag) == 0 ||
                Random.Range(1, 101) <= AiParamsFor(self).HealSpellChance;
            if (ChooseHealing(actor, self, force, danger, out action)) return true;
            WorldObject head = FollowerRules.PcLeader(self, FindNpcLeader);
            if (!head) head = FindNpcLeader(self);
            if (head && ChooseHealing(actor, head, force, danger, out action)) return true;
            foreach (WorldObject follower in AllFollowersOf(head ? head : self))
                if (follower != self && ChooseHealing(actor, follower, force, danger, out action)) return true;
            return false;
        }

        private bool ChooseHealing(Critter actor, WorldObject target, bool force, bool danger, out NpcMagicAction action)
        {
            action = default;
            // ai_heal_func reads this bit from OBJ_F_CRITTER_FLAGS, not NPC_FLAGS.
            if (!target || (target.CritterFlags & 0x20000000) != 0) return false;
            Critter patient = target.EnsureCritter();
            if (target.IsDead || CombatStats.IsDead(patient)) return ChooseMagic(actor, target, NpcMagicCategory.Resurrect, out action);
            int hp = HpPercent(patient);
            if (hp > 30 && !force) return false;
            if (!danger && hp < 90)
            {
                WorldObject kit = SkillSupplementaryItem(actor.Body, SkillHeal);
                if (AiCheckUseSkill(actor.Body, target, kit, SkillHeal) == UseSkillOk)
                {
                    action = new NpcMagicAction(null, kit, target, useHealSkill: true);
                    return true;
                }
            }
            if (danger && FatiguePercent(actor) < 20 && ChooseMagic(actor, target, NpcMagicCategory.RecoverFatigue, out action)) return true;
            if (hp < 40 && ChooseMagic(actor, target, NpcMagicCategory.HealHeavy, out action)) return true;
            if (hp < 55 && ChooseMagic(actor, target, NpcMagicCategory.HealMedium, out action)) return true;
            if (patient.Stats.PoisonLevel > 0 && ChooseMagic(actor, target, NpcMagicCategory.CurePoison, out action)) return true;
            return hp < (danger ? 70 : 90) && ChooseMagic(actor, target, NpcMagicCategory.HealLight, out action);
        }

        /// <summary>Runs a selected action. A raw item fires inside selection and leaves the normal combat action available.</summary>
        public bool PerformNpcMagic(Critter actor, NpcMagicAction action)
        {
            if (action.Pickup) return true;
            if (action.UseHealSkill)
            {
                QueueNpcSkill(actor.Body, action.Target, action.Item, SkillHeal, false);
                return true;
            }
            if (action.Item && (action.Spell == null || IsAiItemUse(action.Item)))
            {
                UseNpcAiItem(actor, action.Item, action.Target);
                return action.Spell != null;
            }
            if (!Combat.CanSpend(actor, CombatManager.CastApCost))
            {
                if (Combat.Current == actor) Combat.EndTurn();
                return true;
            }
            NpcCastSpell(actor.Body, action.Spell, action.Target, action.Item);
            return true;
        }
    }
}
