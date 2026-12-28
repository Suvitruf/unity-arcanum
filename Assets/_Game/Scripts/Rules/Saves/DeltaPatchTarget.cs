using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;

namespace Arcanum.Runtime.Saves
{
    /// <summary>A patch over what a save has changed in an object. The object's own record is patched already,
    /// so a difference in a patched field is dropped; one that keeps other things as well — a word of flags, an
    /// array of numbers — takes the patched part.</summary>
    internal sealed class DeltaPatchTarget : IPatchTarget
    {
        private const int StatAlignment = 19;
        private const uint ObjectOff = 0x2, PortalLocked = 0x1;

        private readonly ObjectDelta _delta;

        public DeltaPatchTarget(ObjectDelta delta) => _delta = delta;

        public void Set(PatchField field, long value)
        {
            switch (field)
            {
                case PatchField.Alignment:
                    _delta.Alignment = null;
                    if (_delta.Growth?.StatBase?.Length > StatAlignment)
                    {
                        CritterGrowthRecord growth = OwnGrowth();
                        growth.StatBase[StatAlignment] = (int)value;
                    }
                    break;
                case PatchField.StandpointDay: _delta.StandpointDay = null; break;
                case PatchField.StandpointNight: _delta.StandpointNight = null; break;
                case PatchField.LevelScheme: _delta.AutoLevelScheme = null; break;
            }
        }

        public void ChangeFlags(PatchField field, uint mask, bool raise)
        {
            uint? Changed(uint? flags) => flags.HasValue ? raise ? flags | mask : flags & ~mask : null;
            switch (field)
            {
                case PatchField.ObjectFlags:
                    _delta.ObjectFlags = Changed(_delta.ObjectFlags);
                    if ((mask & ObjectOff) != 0 && _delta.Off.HasValue) _delta.Off = raise;
                    break;
                case PatchField.PortalFlags:
                    _delta.PortalFlags = Changed(_delta.PortalFlags);
                    if ((mask & PortalLocked) != 0 && _delta.Locked.HasValue) _delta.Locked = raise;
                    break;
                case PatchField.CritterFlags: _delta.CritterFlags = (int?)Changed((uint?)_delta.CritterFlags); break;
                case PatchField.NpcFlags: _delta.NpcFlags = (int?)Changed((uint?)_delta.NpcFlags); break;
            }
        }

        public int? GetSkill(bool isTech, int skill)
        {
            int[] skills = isTech ? _delta.Growth?.TechSkills : _delta.Growth?.BasicSkills;
            return skills != null && skill < skills.Length ? skills[skill] : (int?)null;
        }

        public void SetSkill(bool isTech, int skill, int value)
        {
            CritterGrowthRecord growth = OwnGrowth();
            (isTech ? growth.TechSkills : growth.BasicSkills)[skill] = value;
        }

        public void SetScript(int point, int number, uint flags, uint counters)
        {
            _delta.ScriptNumbers?.Remove(point);
            _delta.ScriptSlots?.Remove(point);
            if (_delta.ScriptNumbers?.Count == 0) _delta.ScriptNumbers = null;
            if (_delta.ScriptSlots?.Count == 0) _delta.ScriptSlots = null;
            if (point == (int)Sap.Heartbeat) _delta.HeartbeatRemoved = null;
        }

        // A stored difference is never written to: its copy shares nothing with it but this.
        private CritterGrowthRecord OwnGrowth() => _delta.Growth = _delta.Growth.Clone();
    }
}
