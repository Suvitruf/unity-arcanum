using Arcanum.Magick;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What the next click of the primary button is for.</summary>
    public enum AimMode
    {
        None,

        /// <summary>A spell of the player's or of an item it carries.</summary>
        Spell,

        /// <summary>A thing taken out of the pack to be thrown.</summary>
        Throw,

        /// <summary>A thing to be used on something else (<c>INTGAME_MODE_ITEM</c>).</summary>
        Item,

        /// <summary>A skill of the bar whose target stands in the world.</summary>
        Skill,

        /// <summary>The Repair skill, whose target lies in the inventory window.</summary>
        Repair,

        /// <summary>An order to one follower (<c>INTGAME_MODE_FOLLOWER</c>).</summary>
        Order,
    }

    /// <summary>What is being aimed. The interface is in one mode at a time (<c>intgame_mode_set</c>, 0x551A80), so what
    /// is taken up here puts away what was aimed before, a thing in the hand included (<c>sub_575770</c>). Whether
    /// something may be aimed, and what a click does with it, is the world's to say. A spell stays aimed until it is
    /// cancelled; the others end with the click that takes them. Lives as long as a session.</summary>
    public sealed class Targeting
    {
        private AimMode _mode;
        private bool _hasBearer; // the aim is over when the thing or the follower it hangs on is gone

        public AimMode Mode => _hasBearer && !Item && !Follower ? AimMode.None : _mode;

        public bool IsOn => Mode != AimMode.None;

        /// <summary>The spell that waits for its target.</summary>
        public Spell Spell { get; private set; }

        /// <summary>The thing to be thrown or used, or the one that pays for the spell (none: the caster does).</summary>
        public WorldObject Item { get; private set; }

        /// <summary>How many of the stack are thrown.</summary>
        public int Quantity { get; private set; }

        /// <summary>The button of the skill bar.</summary>
        public int SkillButton { get; private set; } = -1;

        /// <summary>The follower the order is for.</summary>
        public WorldObject Follower { get; private set; }

        public FollowerCommand Command { get; private set; }

        /// <summary>Alt was down when Attack was chosen: anything will do as its target.</summary>
        public bool TakesAnyObject { get; private set; }

        /// <summary>The spell lands on a place, not on a creature: one cast at a location (<c>Tgt_Tile</c>, such as Wall
        /// of Fire) or one that takes in all within a radius.</summary>
        public bool TakesGround => Mode == AimMode.Spell && (Spell.Target == SpellTarget.Location || Spell.AoeRadius > 0);

        /// <summary>The spell reaches so far. Beyond its range it is refused without a word, and nobody walks up for it
        /// (<c>magictech_invocation_check</c>, 0x4564E0). Every spell of the book reaches 99 tiles.</summary>
        public bool Reaches(Vector2Int from, Vector2Int to)
            => Mode == AimMode.Spell && Mathf.Max(Mathf.Abs(from.x - to.x), Mathf.Abs(from.y - to.y)) <= Spell.Range;

        /// <summary>The target lies in the inventory window: Repair, or a spell cast at a carried thing.</summary>
        public bool IsAtPack => Mode == AimMode.Repair || IsSpellAtPack;

        public bool IsSpellAtPack => Mode == AimMode.Spell && IsCastAtItems(Spell);

        /// <summary>The spell is cast at a carried thing: its target mask has <c>TGT_OBJ_INVEN</c>, in the shipped game that
        /// of Divine Magick alone.</summary>
        public static bool IsCastAtItems(Spell spell)
            => spell != null && spell.StageTargets[(int)SpellStage.Begin] is SpellTargetParameters aim
               && (aim.Flags & SpellTargetFlags.ObjInven) == SpellTargetFlags.ObjInven;

        /// <summary>The spell takes no aiming (spell_ui.c:194): no target at all, its caster alone, or all within a
        /// radius.</summary>
        public static bool NeedsNoAim(Spell spell)
        {
            SpellTargetParameters aim = spell.StageTargets[(int)SpellStage.Begin];
            if (aim == null) return spell.Target == SpellTarget.Self;
            ulong flags = aim.Flags;
            return flags == 0 || flags == SpellTargetFlags.ObjRadius
                || (flags & (SpellTargetFlags.Self | SpellTargetFlags.Tile)) == SpellTargetFlags.Self;
        }

        /// <summary>A spell to be aimed at a creature that may be the caster: with Shift down it is cast on the caster as
        /// soon as it is aimed (0x57BF26).</summary>
        public static bool ShiftCastsOnCaster(Spell spell)
            => spell.StageTargets[(int)SpellStage.Begin] is SpellTargetParameters aim
               && (aim.Flags & (SpellTargetFlags.Object | SpellTargetFlags.ObjNoSelf)) == SpellTargetFlags.Object;

        public void AimSpell(Spell spell, WorldObject source)
        {
            if (spell == null) return;
            Begin(AimMode.Spell, source);
            Spell = spell;
        }

        public void AimThrow(WorldObject item, int quantity)
        {
            if (!item) return;
            Begin(AimMode.Throw, item);
            Quantity = quantity;
        }

        public void AimItem(WorldObject item)
        {
            if (item) Begin(AimMode.Item, item);
        }

        public void AimSkill(int button)
        {
            Begin(AimMode.Skill, null);
            SkillButton = button;
        }

        public void AimRepair() => Begin(AimMode.Repair, null);

        public void AimOrder(WorldObject follower, FollowerCommand command, bool takesAnyObject)
        {
            if (!follower) return;
            Begin(AimMode.Order, null);
            _hasBearer = true;
            Follower = follower;
            Command = command;
            TakesAnyObject = takesAnyObject;
        }

        /// <summary>Nothing is aimed any more, whatever it was.</summary>
        public void Cancel()
        {
            _mode = AimMode.None;
            _hasBearer = false;
            Spell = null;
            Item = null;
            Follower = null;
            Quantity = 0;
            SkillButton = -1;
            TakesAnyObject = false;
        }

        private void Begin(AimMode mode, WorldObject item)
        {
            Cancel();
            _mode = mode;
            _hasBearer = item;
            Item = item;
        }
    }
}
