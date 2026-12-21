using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private static readonly Sap[] AttachmentPoints = (Sap[])Enum.GetValues(typeof(Sap));

        private static void InitializeScriptAttachments(WorldObject obj, ObjectInstance instance, ObjectProtoInfo proto)
        {
            // obj_arrayfield_fetch inherits the entire array only when the instance has no override.
            List<ObjectScriptAttachment> slots = instance?.ScriptAttachments ?? proto?.ScriptAttachments;
            if (slots == null) return; // older callers construct the named script fields directly
            foreach (Sap sap in AttachmentPoints) obj.SetScriptNumber(sap, 0);
            foreach (ObjectScriptAttachment saved in slots)
            {
                obj.SetScriptNumber((Sap)saved.AttachmentPoint, saved.Number);
                WorldObject.ScriptSlotState state = obj.ScriptSlot(saved.AttachmentPoint);
                state.Flags = saved.Flags;
                state.Counters = saved.Counters;
            }
        }

        /// <summary>object_script_execute argument order: triggerer, attachee, extra, SAP.
        /// Veto-capable callers act only when this returns run_default.</summary>
        public bool RunAttachedScript(WorldObject triggerer, WorldObject attachee, Sap sap, WorldObject extra = null)
        {
            if (!attachee) return true;
            int number = attachee.ScriptNumber(sap);
            if (number <= 0) return true;
            ScriptFile file = GetScript(number);
            return file == null || RunScriptCore(file, triggerer, attachee, sap, number, 0, extra);
        }

        // The player has no authored WorldDeltas baseline. Store every attachment number, including
        // removed (zero) slots, and the independent local flags/counters in the session overlay.
        private static void CapturePlayerScripts(WorldObject player, Saves.WorldSaveData world)
        {
            if (!player || world == null) return;
            CaptureAttachedScriptState(player, out Dictionary<int, int> numbers, out Dictionary<int, long> slots);
            world.PlayerScriptNumbers = numbers;
            world.PlayerScriptSlots = slots;
            world.PlayerFollowerOids = player.FollowerOids != null ? new List<string>(player.FollowerOids) : null;
        }

        private static void RestorePlayerScripts(WorldObject player, Saves.WorldSaveData world)
        {
            if (!player || world == null) return;
            RestoreAttachedScriptState(player, world.PlayerScriptNumbers, world.PlayerScriptSlots);
            RestoreFollowerMembership(player, null, world.PlayerFollowerOids);
        }

        private static void CaptureFollowerScripts(WorldObject follower, Saves.FollowerRecord record)
        {
            if (!follower || record == null) return;
            CaptureAttachedScriptState(follower, out record.ScriptNumbers, out record.ScriptSlots);
            record.DialogNum = follower.DialogNum;
            record.FirstHeartbeatDone = follower.FirstHeartbeatDone;
            record.CombatMemory = follower.CombatMemory?.Clone() ?? new Saves.NpcCombatMemory();
            CaptureFollowerMembership(follower, out record.LeaderOid, out record.FollowerOids);
        }

        private static void RestoreFollowerScripts(WorldObject follower, Saves.FollowerRecord record)
        {
            if (!follower || record == null) return;
            if (record.ScriptNumbers == null) follower.DialogNum = record.DialogNum; // legacy follower overlay
            RestoreAttachedScriptState(follower, record.ScriptNumbers, record.ScriptSlots);
            if (record.CombatMemory != null) follower.CombatMemory = record.CombatMemory.Clone();
            RestoreFollowerMembership(follower, record.LeaderOid, record.FollowerOids);
            if (record.FirstHeartbeatDone.HasValue) follower.FirstHeartbeatDone = record.FirstHeartbeatDone.Value;
            if (follower.Critter is Character.NpcCharacter npc) npc.DialogNum = follower.DialogNum;
        }

        private static void CaptureAttachedScriptState(WorldObject obj, out Dictionary<int, int> numbers,
            out Dictionary<int, long> slots)
        {
            numbers = new Dictionary<int, int>();
            foreach (Sap sap in AttachmentPoints) numbers[(int)sap] = obj.ScriptNumber(sap);
            slots = new Dictionary<int, long>();
            if (obj.ScriptSlotsView != null)
                foreach (KeyValuePair<int, WorldObject.ScriptSlotState> entry in obj.ScriptSlotsView)
                    slots[entry.Key] = entry.Value.Flags | ((long)entry.Value.Counters << 32);
        }

        private static void RestoreAttachedScriptState(WorldObject obj, Dictionary<int, int> numbers,
            Dictionary<int, long> slots)
        {
            if (numbers != null)
            {
                foreach (Sap sap in AttachmentPoints) obj.SetScriptNumber(sap, 0);
                foreach (KeyValuePair<int, int> entry in numbers)
                    obj.SetScriptNumber((Sap)entry.Key, entry.Value);
            }
            if (slots != null)
            {
                if (obj.ScriptSlotsView != null)
                    foreach (WorldObject.ScriptSlotState slot in obj.ScriptSlotsView.Values)
                    { slot.Flags = 0; slot.Counters = 0; }
                foreach (KeyValuePair<int, long> entry in slots)
                {
                    WorldObject.ScriptSlotState slot = obj.ScriptSlot(entry.Key);
                    slot.Flags = unchecked((uint)entry.Value);
                    slot.Counters = unchecked((uint)(entry.Value >> 32));
                }
            }
        }
    }
}
