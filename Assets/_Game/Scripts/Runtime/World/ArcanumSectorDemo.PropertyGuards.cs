using Arcanum.Formats.Dialog;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;
using UnityEngine.Pool;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        // ai_notify_portal_container_guards. Perception, the script and any attack refer to the
        // actual offender. Only the relationship penalty is applied against that offender's PC.
        // The loudness is the engine's (ai.c:162: 2 silent, 8 normal, 15 loud): breaking in is loud, picking
        // a lock is silent.
        private void NotifyPropertyGuards(WorldObject offender, WorldObject property, bool damaged, int loud = LoudnessLoud)
        {
            if (!offender || _worldState == null) return;
            int notify = property.Type switch
            {
                ObjectType.Portal or ObjectType.Container => property.NotifyNpc,
                ObjectType.Scenery => -1,
                _ => 0
            };
            if (notify == 0) return;
            WorldObject pc = offender.Type == ObjectType.Pc ? offender : CombatPcLeader(offender);
            if (!pc) return;

            using (ListPool<Critter>.Get(out var witnesses))
            {
                _worldState.CollectTurnActors(property.Tile, 10, witnesses);
                foreach (Critter witness in witnesses)
                {
                    if (!offender || !property || !pc) break;
                    WorldObject guard = witness?.Body;
                    if (!guard || guard.Type != ObjectType.Npc || guard.IsDead || CombatStats.IsDead(witness)
                        || (guard.ObjectFlags & 1u) != 0 || (guard.SpellFlags & FollowerRules.MindControlled) != 0
                        || guard.NameIndex != notify && guard.SocialClass != AiKos.SocialClassGuard
                        || !AiKos.Perceives(guard, offender, this, loud)) continue;
                    if (!RunAttachedScript(offender, guard, Sap.CatchingThiefPc, property)
                        || !guard || !offender || !pc || (guard.ObjectFlags & 1u) != 0) continue;
                    if (!damaged || (guard.CritterFlags & OcfSleeping) != 0)
                    {
                        RespondToAttack(offender, guard, loud);
                        continue;
                    }
                    AdjustReaction(guard, pc, -20);
                    if (GetReaction(guard, pc) <= AiParamsFor(guard).KosReactionBelow) RespondToAttack(offender, guard, loud);
                    if (!guard || !offender || !CombatStats.CanAct(witness) || AiCanSpeak(guard, true) != SpeakOk) continue;
                    string warning = PropertyWarning(guard, offender);
                    if (!string.IsNullOrEmpty(warning))
                        UI.FloatingText.Spawn(guard.transform.position + Vector3.up * FloatTextHeight, warning, Color.white);
                }
            }
        }

        // dialog_copy_npc_warning_msg.
        private string PropertyWarning(WorldObject speaker, WorldObject listener) => BarkLine(speaker, listener, 4000, 4099);

        /// <summary>A line an NPC says outside a conversation — one generic bark
        /// (<c>dialog_copy_npc_generic_msg</c>, retail 0x418780): the speaker's own override dialog is
        /// asked first and its line used as it stands; otherwise the <c>gd_npc</c> table for the speaker's
        /// gender and the LISTENER's, with the name codes put in — <c>@pcname@</c> is the listener,
        /// <c>@npcname@</c> the speaker (<c>sub_416B00</c>, retail 0x416B00).</summary>
        private string BarkLine(WorldObject speaker, WorldObject listener, int start, int end)
        {
            if (!speaker) return null;
            bool male = NpcIsMaleForDialog(listener);
            string text = NpcOverrideLine(speaker, GeneratedDialog.GenericOverrideLine(start), male);
            if (text != null) return text;
            if (_vfs == null && _generatedDialog == null) return null;
            var speakers = new DialogSpeakers(male, NpcIsMaleForDialog(speaker));
            text = ((IDialogHost)this).GeneratedDialog.NpcGeneric(speakers, start, end);
            return DialogText.Expand(text, listener ? listener.DisplayName : "", speaker.DisplayName);
        }
    }
}
