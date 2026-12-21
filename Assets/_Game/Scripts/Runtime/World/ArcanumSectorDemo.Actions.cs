using System;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private System.Random _skillRandom = new System.Random();

        /// <summary>For the developer tools: the dice of the skills come up as these values in turn,
        /// each brought into the range asked for; with none, the dice are given back.</summary>
        public void FixSkillRolls(params int[] values)
            => _skillRandom = values != null && values.Length > 0 ? new FixedRolls(values) : new System.Random();

        private sealed class FixedRolls : System.Random
        {
            private readonly int[] _values;
            private int _next;

            public FixedRolls(int[] values) => _values = values;

            public override int Next(int minValue, int maxValue)
            {
                int value = _values[_next++ % _values.Length];
                return UnityEngine.Mathf.Clamp(value, minValue, maxValue - 1);
            }
        }

        /// <summary>Per-object skill environment hooks; native light/perception services can supply
        /// these without changing skill arithmetic or any script handler.</summary>
        public Func<WorldObject, int?> SkillLuminance;
        public Func<Critter, Critter, bool?> SkillTargetUnaware;

        private WorldObject FindNpcLeader(WorldObject npc)
        {
            if (!npc || npc.Type != ObjectType.Npc) return null;
            if (!string.IsNullOrEmpty(npc.LeaderOid)) return FindSpellObject(npc.LeaderOid);
            FollowerController follower = npc.GetComponent<FollowerController>();
            if (follower && follower.enabled && follower.Leader) return follower.Leader;
            if (npc.IsFollower || (_party != null && npc.Critter != null && _party.Contains(npc.Critter))) return _playerObject;
            return null;
        }

        public void ActionWaitForLeader(object obj)
        {
            if (obj is WorldObject body && body && body.Type == ObjectType.Npc
                && body.EnsureCritter() is NpcCharacter npc) WaitFollower(npc);
        }

        private void TickWaitingFollowers()
        {
            if (_worldState == null || !_timeOfDay) return;
            long now = _timeOfDay.Calendar.TotalMs;
            foreach (WorldObject body in _worldState.Objects)
                if (body && body.Type == ObjectType.Npc && body.WaitUntilMs >= 0 && body.WaitUntilMs <= now)
                    FollowerWaitRules.Expire(body, FindNpcLeader(body)?.EnsureCritter(), now);
        }

        public void ActionUseItem(object source, object item, object target, int skill, int modifier)
        {
            WorldObject actor = source as WorldObject;
            WorldObject tool = item as WorldObject;
            WorldObject victim = target as WorldObject;
            if (!victim) victim = tool; // anim.c:428E10 target fallback
            if (!actor || !victim || skill < 0 || skill >= 16 || !CombatStats.CanAct(actor.EnsureCritter())) return;
            bool hadTool = !ReferenceEquals(item, null);
            QueueSkillAction(actor, victim, () => RunItemSkill(actor, tool, victim, skill, modifier, hadTool), false);
        }

        // sub_428E10, once the actor stands by the target: the tool must still be the actor's, the target
        // still there; then the skill is rolled and does its work.
        private bool RunItemSkill(WorldObject actor, WorldObject tool, WorldObject victim, int skill, int modifier, bool hadTool)
        {
            if (!actor || !victim || victim.Off) return false;
            if (tool && (tool.Off || tool.ParentOid != actor.Oid || actor.Inventory == null || !actor.Inventory.Contains(tool))) return false;
            if (hadTool && !tool) return false; // tool was destroyed during approach
            SkillActionResult result = SkillActions.Invoke(actor.EnsureCritter(), victim, tool, skill, modifier,
                CreateSkillEnvironment(), _skillRandom);
            RefreshSkillItem(victim);
            return result.Processed && result.Success;
        }

        public void ActionStealCoins(object thief, object victim)
        {
            WorldObject actor = thief as WorldObject;
            WorldObject target = victim as WorldObject;
            if (!actor || !target || !CombatStats.CanAct(actor.EnsureCritter()) || target.EnsureCritter() == null) return;
            WorldObject purse = EnsureGoldPurse(target.Critter);
            if (!purse || purse.GoldQuantity < 100) return; // script.c:2580 admission before approach
            QueueSkillAction(actor, target, () =>
            {
                if (!actor || !target || !purse || (purse.ObjectFlags & 1u) != 0) return false;
                EnsureInventoryIcon(purse);
                if (!Combat.TrySpend(actor.Critter, 4)) return false; // ordinary USE_SKILL_ON goal
                // The pick-pocket animation is the fumble: it plays after a failed roll only.
                SkillActionResult result = SkillActions.Invoke(actor.Critter, target, purse, (int)BasicSkill.PickPocket,
                    0, CreateSkillEnvironment(), _skillRandom);
                return result.Processed && !result.Success;
            }, true);
        }

        public WorldObject EnsureGoldPurse(Critter actor) => GoldPurses.Ensure(actor,
            () => CreateItemFromBasicPrototype(GoldPurses.GoldPrototype, $"GOLD_{Guid.NewGuid():N}"),
            NotifyItemMoved, TryConsumeSkillItem);

        private bool TryConsumeSkillItem(WorldObject item)
        {
            NotifyObjectConsumed(item);
            return !item || (item.ObjectFlags & 1u) != 0;
        }

        public void AbsorbGoldPiles(WorldObject holder, Critter into)
        {
            if (!holder || holder.Inventory == null || into == null) return;
            WorldObject purse = EnsureGoldPurse(into);
            if (!purse) return;
            foreach (WorldObject pile in new System.Collections.Generic.List<WorldObject>(holder.Inventory))
                if (pile && pile != purse && pile.Type == ObjectType.Gold)
                    GoldPurses.Transfer(pile, purse, pile.GoldQuantity,
                        item => RunAttachedScript(into.Body, item, Sap.InsertItem), TryConsumeSkillItem,
                        () => EnsureGoldPurse(into));
            purse = into.Body ? into.Body.GoldPurse : null;
            if (purse && (purse.ObjectFlags & 1u) == 0) CaptureItemLocation(purse, FindSpellObject(purse.ParentOid));
        }

        private bool TransferSkillGold(Critter from, Critter to, WorldObject source, int quantity)
        {
            WorldObject destination = EnsureGoldPurse(to);
            bool moved = GoldPurses.Transfer(source, destination, quantity,
                item => RunAttachedScript(to.Body, item, Sap.InsertItem), TryConsumeSkillItem,
                () => EnsureGoldPurse(to));
            destination = to.Body ? to.Body.GoldPurse : null;
            if (source && (source.ObjectFlags & 1u) == 0) CaptureItemLocation(source, FindSpellObject(source.ParentOid));
            if (destination && (destination.ObjectFlags & 1u) == 0) CaptureItemLocation(destination, FindSpellObject(destination.ParentOid));
            return moved;
        }

        private bool TransferSkillAmmo(Critter from, Critter to, WorldObject source, int quantity)
        {
            if (!source || !to?.Body || quantity <= 0 || source.AmmoQuantity < quantity) return false;
            int type = source.AmmoItemType;
            if (type < 0 || type > 3) return false;
            WorldObject destination = to.Body.EnsureInventory().Find(item => item && item.Type == ObjectType.Ammo && item.AmmoItemType == type);
            bool created = !destination;
            // item_ammo_create uses BP_ARROW/BULLET/BATTERY/FUEL, independent of the source instance.
            if (created) destination = CreateItemFromBasicPrototype(7038 + type, $"AMMO_{Guid.NewGuid():N}");
            if (!destination) return false;
            RunAttachedScript(to.Body, source, Sap.InsertItem); // notification, no transfer admission/veto
            if (!source || (source.ObjectFlags & 1u) != 0 || source.AmmoQuantity < quantity)
            {
                if (created) TryConsumeSkillItem(destination);
                return false;
            }
            if (source.AmmoQuantity == quantity)
            {
                if (!TryConsumeSkillItem(source)) { if (created) TryConsumeSkillItem(destination); return false; }
            }
            else { source.AmmoQuantity -= quantity; CaptureItemLocation(source, FindSpellObject(source.ParentOid)); }
            if (created) { destination.AmmoQuantity = quantity; InsertCreatedItem(destination, to.Body); }
            else { destination.AmmoQuantity += quantity; CaptureItemLocation(destination, FindSpellObject(destination.ParentOid)); }
            return true;
        }

        // The goal runs `execute` beside the target; with `animateAfter`, a true from it is followed by
        // the pick-pocket animation.
        private void QueueSkillAction(WorldObject actor, WorldObject target, Func<bool> execute, bool animateAfter,
            bool underDialog = false)
        {
            ScriptedSkillController controller = actor.GetComponent<ScriptedSkillController>()
                ?? actor.gameObject.AddComponent<ScriptedSkillController>();
            // Each order of a conversation is a goal of its own in the engine: one still on its way is
            // not thrown away by the next (the healer paid twice treats twice).
            if (underDialog && controller.Busy) controller.FinishNow();
            controller.Begin(this, actor, target, PixelsPerUnit, execute, animateAfter, underDialog: underDialog);
        }

        private SkillActionEnvironment CreateSkillEnvironment() => new SkillActionEnvironment
        {
            GamblingState = _localPlayer?.Character?.Story,
            Luminance = obj => SkillLuminance?.Invoke(obj) ?? ObjectSkillLuminance(obj),
            TargetUnaware = (actor, target) => SkillTargetUnaware?.Invoke(actor, target) ?? IsUnawareOf(target.Body, actor.Body),
            CoverPenalty = (actor, target) => _worldState == null ? (int?)null
                : CombatGeometry.LineOfSight(actor.Body.Tile, target.Tile, IsWalkable) ? 0 : 1000000,
            HasDarkSight = HasDarkSight,
            IsMagicalTrap = obj => ((GetScript(obj.UseScriptNum)?.Flags ?? 0) & 2) != 0,
            TransferItem = (item, holder) => TryTransferItem(item, holder),
            TransferGold = TransferSkillGold,
            TransferAmmo = TransferSkillAmmo,
            ConsumeItem = NotifyObjectConsumed,
            SetLocked = (target, locked) => SetLocked(target, locked),
            IsLocked = IsLocked,
            Jam = target => SetJammed(target, true),
            LockAttempt = LockPickAttempted,
            LockMade = LockMade,
            DisarmTrap = HandleTrapDisarm,
            DisarmAttempt = (source, trap, disarmed) => SkillFeedback(source, disarmed ? DisarmedLine : DisarmFailedLine, disarmed),
            CaughtStealing = NotifyCaughtStealing,
            TheftAttempt = (source, victim, item, done) => PlayerSkillFeedback(source, done ? SucceedLine : FailLine, done),
            NoRepair = (source, item) => PlayerSkillFeedback(source, NoRepairLine, false),
            RepairAttempt = (source, item, mended) => PlayerSkillFeedback(source, mended ? SucceedLine : FailLine, mended),
        };

        private void RefreshSkillItem(WorldObject target)
        {
            if (!target) return;
            if (target.View && _vfs != null) target.View.sprite = ReRenderObject(target);
            if (IsItem(target.Type))
            {
                target.Icon = null;
                if (_vfs != null) EnsureInventoryIcon(target);
                CaptureItemLocation(target, FindSpellObject(target.ParentOid));
            }
        }
    }
}
