using Arcanum.Magick;

namespace Arcanum.Runtime.World
{
    /// <summary>What a creature has chosen to cast in a fight, or to do in its place (ai.c).</summary>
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
}
