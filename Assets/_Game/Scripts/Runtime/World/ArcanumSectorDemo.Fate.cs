using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The world's side of fate points (engine <c>fate.c</c>, <c>fate_ui.c</c>): the rules are
    /// <see cref="FateRules"/>; here are the window's texts and its gate, and the one consumer that
    /// lives in the world — the reaction forced at the start of a conversation. The others sit where
    /// the engine has them: the skill roll (<c>SkillActions.Invoke</c>), the attack
    /// (<c>CombatMath.ResolveAttack</c>), the spell stage and the resistance roll (<c>Casting</c>).
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {

        /// <summary><c>fate_ui_toggle</c>: not for a dead player.</summary>
        public bool MayOpenFate()
        {
            Critter pc = LocalCritter;
            return pc != null && !CombatStats.IsDead(pc);
        }

        // sub_4C1020 (reaction.c:336, retail 0x4C1073), once as a conversation begins: an NPC whose
        // stored opinion of the player is less than the best gets the best — if the fate is armed, which
        // uses it up. The 100 stays after the talk.
        private void ApplyFateToConversation(WorldObject npc)
        {
            if (!npc || !(npc.EnsureCritter() is NpcCharacter talker) || talker.Reaction >= 100) return;
            if (FateRules.Resolve(LocalCritter, Fate.ForceGoodReaction)) talker.Reaction = 100;
        }

    }
}
