using System;
using System.Collections.Generic;

namespace Arcanum.Formats.Objects
{
    /// <summary>A patch over the record of an object: a field the record leaves to its prototype becomes the
    /// record's own (obj_field_int32_set and the array setters, obj.c).</summary>
    internal sealed class RecordPatchTarget : IPatchTarget
    {
        private const int StatCount = 28, StatAlignment = 19;

        private readonly ObjectInstance _record;
        private readonly ObjectProtoInfo _prototype;

        public RecordPatchTarget(ObjectInstance record, ObjectProtoInfo prototype)
        {
            _record = record;
            _prototype = prototype;
        }

        private bool IsCritter => _record.Type == ObjectType.Pc || _record.Type == ObjectType.Npc;

        public void Set(PatchField field, long value)
        {
            int number = (int)value;
            switch (field)
            {
                case PatchField.Name: _record.NameIndex = number; break;
                case PatchField.Description: _record.Description = number; break;
                case PatchField.Alignment:
                    if (!IsCritter) return;
                    var stats = new int[StatCount];
                    int[] own = _record.StatBase ?? _prototype?.StatBase;
                    if (own != null) Array.Copy(own, stats, Math.Min(own.Length, stats.Length));
                    stats[StatAlignment] = number;
                    _record.StatBase = stats;
                    break;
                case PatchField.Origin: _record.Origin = number; break;
                case PatchField.NotifyNpc:
                    if (_record.Type == ObjectType.Portal || _record.Type == ObjectType.Container) _record.NotifyNpc = number;
                    break;
                case PatchField.MagicHitAdjustment: ObjectInstanceReader.SetMagicHitAdjustment(_record, number); break;
                case PatchField.Complexity: ObjectInstanceReader.SetComplexity(_record, number); break;
                case PatchField.StandpointDay: _record.StandpointDay = value; break;
                case PatchField.StandpointNight: _record.StandpointNight = value; break;
                case PatchField.LevelScheme: _record.AutoLevelScheme = number; break;
                case PatchField.Faction: _record.Faction = number; break;
            }
        }

        public void ChangeFlags(PatchField field, uint mask, bool raise)
        {
            int Changed(int? own, int? inherited)
            {
                int flags = own ?? inherited ?? 0;
                return raise ? flags | (int)mask : flags & ~(int)mask;
            }
            switch (field)
            {
                case PatchField.ObjectFlags: _record.Flags = Changed(_record.Flags, _prototype?.Flags); break;
                case PatchField.PortalFlags: _record.PortalFlags = Changed(_record.PortalFlags, _prototype?.PortalFlags); break;
                case PatchField.ItemFlags: _record.ItemFlags = Changed(_record.ItemFlags, _prototype?.ItemFlags); break;
                case PatchField.CritterFlags: _record.CritterFlags = Changed(_record.CritterFlags, _prototype?.CritterFlags); break;
                case PatchField.NpcFlags: _record.NpcFlags = Changed(_record.NpcFlags, _prototype?.NpcFlags); break;
            }
        }

        public int? GetSkill(bool isTech, int skill)
        {
            if (!IsCritter) return null;
            int[] skills = isTech ? _record.TechSkills ?? _prototype?.TechSkills : _record.BasicSkills ?? _prototype?.BasicSkills;
            return skills != null && skill < skills.Length ? skills[skill] : 0;
        }

        public void SetSkill(bool isTech, int skill, int value)
        {
            int[] own = isTech ? _record.TechSkills ?? _prototype?.TechSkills : _record.BasicSkills ?? _prototype?.BasicSkills;
            var skills = new int[Math.Max(own?.Length ?? 0, isTech ? 4 : 12)];
            if (own != null) Array.Copy(own, skills, own.Length);
            skills[skill] = value;
            if (isTech) _record.TechSkills = skills;
            else _record.BasicSkills = skills;
        }

        // The array of scripts is inherited whole or not at all: with one script of its own the record needs
        // a copy of the prototype's others.
        public void SetScript(int point, int number, uint flags, uint counters)
        {
            var slots = new List<ObjectScriptAttachment>();
            foreach (ObjectScriptAttachment slot in _record.ScriptAttachments ?? _prototype?.ScriptAttachments ?? slots)
                if (slot.AttachmentPoint != point) slots.Add(slot);
            slots.Add(new ObjectScriptAttachment { AttachmentPoint = point, Number = number, Flags = flags, Counters = counters });
            _record.ScriptAttachments = slots;
            _record.ScriptSlots = slots.ConvertAll(slot => new KeyValuePair<int, int>(slot.AttachmentPoint, slot.Number));
            ObjectInstanceReader.SetScriptNumber(_record, point, number);
        }
    }
}
