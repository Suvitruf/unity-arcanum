using System.Collections.Generic;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// A non-player critter. Adds NPC-specific state over <see cref="Critter"/>: the dialog number, the
    /// reaction toward the player, and per-NPC "local" dialog flags/counters. The engine stores those on the
    /// object's <c>SAP_DIALOG</c> script slot (<c>script_local_flag/counter(npc, SAP_DIALOG, …)</c>) — ours
    /// live on <see cref="WorldObject.ScriptSlot"/> for the same slot, so a dialog <c>lf</c>/<c>lc</c> and a
    /// script's <c>SCT_LOCAL_FLAG</c>/<c>SVT_COUNTER</c> on the dialog script see ONE store. Built lazily
    /// when something needs the NPC's stats/dialog state. Reaction starts neutral (50, the engine midpoint).
    /// </summary>
    public sealed class NpcCharacter : Critter
    {
        private const int SapDialog = 9; // ScriptAttachmentPoint SAP_DIALOG

        public int DialogNum;
        public int Reaction = 50;
        public bool Met;          // reaction_met_before — set true after a conversation; dialog `me` gate

        // Fallback store for bodiless test critters (a live NPC always has a WorldObject body).
        private Dictionary<int, int> _fallbackFlags, _fallbackCounters;

        public NpcCharacter(WorldObject body, CritterStats stats, int dialogNum) : base(body, stats)
        {
            DialogNum = dialogNum;
        }

        // The flags and counters belong to the SCRIPT in the dialog slot: with no script there the engine
        // reads 0 and drops every write (script_local_flag_get / _set, retail 0x444F35, 0x444FF5, 0x44504A).
        private bool HasDialogScript => Body.DialogNum != 0;

        /// <summary>Dialog-local flag (engine SAP_DIALOG slot flags, bit-packed; index 0–31).</summary>
        public int LocalFlag(int index)
        {
            if (!Body) return _fallbackFlags != null && _fallbackFlags.TryGetValue(index, out int v) ? v : 0;
            if (!HasDialogScript) return 0;
            return (int)((Body.ScriptSlot(SapDialog).Flags >> index) & 1u);
        }

        public void SetLocalFlag(int index, int value)
        {
            if (!Body) { (_fallbackFlags ??= new Dictionary<int, int>())[index] = value; return; }
            if (!HasDialogScript) return;
            WorldObject.ScriptSlotState s = Body.ScriptSlot(SapDialog);
            if (value != 0) s.Flags |= 1u << index;
            else s.Flags &= ~(1u << index);
        }

        /// <summary>Dialog-local counter (engine SAP_DIALOG slot counters — four 8-bit values; index 0–3).</summary>
        public int LocalCounter(int index)
        {
            if (!Body) return _fallbackCounters != null && _fallbackCounters.TryGetValue(index, out int v) ? v : 0;
            if (!HasDialogScript) return 0;
            return (int)((Body.ScriptSlot(SapDialog).Counters >> (8 * index)) & 0xFFu);
        }

        public void SetLocalCounter(int index, int value)
        {
            if (!Body) { (_fallbackCounters ??= new Dictionary<int, int>())[index] = value; return; }
            if (!HasDialogScript) return;
            WorldObject.ScriptSlotState s = Body.ScriptSlot(SapDialog);
            int shift = 8 * index;
            s.Counters = (s.Counters & ~(0xFFu << shift)) | (((uint)value & 0xFFu) << shift);
        }
    }
}
