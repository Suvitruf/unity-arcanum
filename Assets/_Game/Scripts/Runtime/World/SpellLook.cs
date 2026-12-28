using Arcanum.Formats.Art;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>How spells change the look of a thing: another shape, half the size, other colours, half seen or not at all.</summary>
    public sealed class SpellLook
    {
        private readonly ISpellWorld _world;
        private readonly SpellTargets _targets;
        private readonly WorldMaterials _materials;
        private bool _seesInvisible;

        internal SpellLook(ISpellWorld world, SpellTargets targets, WorldMaterials materials)
        {
            _world = world;
            _targets = targets;
            _materials = materials;
        }

        // ---- shape ----

        internal void ApplyShape(WorldObject target, uint art)
        {
            if (!target) return;
            _world.ShowArt(target, art);
            if (!IsElementalShape(art)) return;
            target.CritterFlags2 |= 2;
            target.BlitFlags = WorldObject.Shines;
            ShowVisibility(target);
        }

        internal void RestoreShape(WorldObject target, uint? original)
        {
            if (IsElementalShape(target.ArtId))
            {
                target.CritterFlags2 &= ~2u;
                target.BlitFlags &= ~WorldObject.Shines;
                ShowVisibility(target);
            }
            if (original.HasValue) _world.ShowArt(target, (original.Value & ~0x3FCFu) | (target.ArtId & 0x3FC0u));
            if (target.Inventory != null)
                for (int slot = 0; slot <= EquipmentSlots.Boots && target && !target.IsDead; slot++) _world.WieldBest(target, slot);
        }

        private static bool IsElementalShape(uint art) => ArtId.Type(art) == ArtId.TypeMonster && ((art >> 23) & 31) is >= 26 and <= 29;

        // ---- what is seen ----

        /// <summary>What the flags on a thing make of it, those that stay after their spell is over too.</summary>
        // Raw flags survive an invocation's retirement. Derive presentation from the whole mask so
        // removing one overlapping effect cannot reset a different effect's appearance.
        internal void ShowFlags(WorldObject target)
        {
            if (!target) return;
            if (target.Critter != null)
            {
                target.Critter.Status.Blind = (target.CritterFlags & 0x80) != 0;
                target.Critter.Status.CrippledArm = (target.CritterFlags & 0x300) != 0;
                target.Critter.Status.CrippledLeg = (target.CritterFlags & 0x400) != 0;
            }
            if (target.OriginalShapeArt.HasValue && IsElementalShape(target.ArtId)) target.BlitFlags |= WorldObject.Shines; // out of a save
            target.transform.localScale = Vector3.one * target.DrawnScale;
            ShowVisibility(target);
        }

        private bool SeesInvisible => _world.Player && ((_world.Player.SpellFlags & 0x200) != 0 ||
            _world.Player.Critter?.Stats.Effective(Stat.Perception) >= 20);

        /// <summary>Asked every frame: whether the hero begins to see the invisible, or no longer does.</summary>
        internal void Advance()
        {
            bool detects = SeesInvisible;
            if (detects == _seesInvisible) return;
            _seesInvisible = detects;
            foreach (WorldObject obj in _targets.All())
                if (obj && obj.IsInvisible) ShowVisibility(obj);
        }

        internal void ShowVisibility(WorldObject target)
        {
            if (!target.View) return;
            target.View.enabled = !target.Off && (target.ObjectFlags & 0x100) == 0 &&
                (!target.IsInvisible || target == _world.Player || SeesInvisible);
            target.View.color = target.StateTint;
            // Which of the materials for what stands there it has is up to the shadows of the sun (SunShadows).
            Material wanted = _materials.Of(target), shown = target.View.sharedMaterial;
            if (wanted && !ReferenceEquals(wanted, shown) && !(_materials.IsForStanding(wanted) && _materials.IsForStanding(shown)))
                target.View.sharedMaterial = wanted;
            target.IndexedWorld?.NoteFixture(target);
        }
    }
}
