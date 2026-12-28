using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The module's corrections of single objects (<see cref="ObjectPatch"/>). The original lays them over the
    /// objects of a map whenever it loads one: over the map's own with the changes of the save, and over
    /// whatever the party carries with it, since it looks an object up by its id wherever it is. Here a map's
    /// objects come sector by sector, so its records and the changes of the save are patched when the map is
    /// opened, and the party and its items when it has arrived.
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        private void PatchRecord(ObjectInstance record)
        {
            // Asked first: a prototype is read from its file, and few of a map's thousands have a line.
            ObjectPatch patch = _tables.ObjectPatch;
            if (patch == null || !patch.Has(ObjectInstance.OidKey(record.Oid))) return;
            patch.Apply(record, _protos.Get(record.PrototypeNumber), GetScript);
        }

        private void PatchSavedChanges()
        {
            if (_tables.ObjectPatch != null) _worldDeltas.Patch(_map.Folder, _tables.ObjectPatch, GetScript);
        }

        private void PatchParty()
        {
            if (_tables.ObjectPatch == null) return;
            PatchCarrier(_playerObject);
            if (_party == null) return;
            foreach (Character.Critter member in _party.Members)
                if (member.Body != _playerObject) PatchCarrier(member.Body);
        }

        private void PatchCarrier(WorldObject carrier)
        {
            if (!carrier) return;
            PatchObject(carrier);
            if (carrier.Inventory == null) return;
            foreach (WorldObject item in carrier.Inventory) PatchObject(item);
        }

        private void PatchObject(WorldObject obj)
        {
            if (obj) _tables.ObjectPatch?.Apply(obj.Oid, new LivePatchTarget(this, obj), GetScript);
        }

        private sealed class LivePatchTarget : IPatchTarget
        {
            private readonly ArcanumSectorDemo _world;
            private readonly WorldObject _object;

            public LivePatchTarget(ArcanumSectorDemo world, WorldObject obj)
            {
                _world = world;
                _object = obj;
            }

            private bool IsCritter => _object.Type == ObjectType.Pc || _object.Type == ObjectType.Npc;

            public void Set(PatchField field, long value)
            {
                int number = (int)value;
                switch (field)
                {
                    case PatchField.Name: _object.NameIndex = number; break;
                    case PatchField.Description:
                        _object.DescriptionIndex = number;
                        _object.DisplayName = _world._texts.Description(number) ?? _object.DisplayName;
                        break;
                    case PatchField.Alignment:
                        if (IsCritter) _object.SetBaseAlignment(number);
                        break;
                    case PatchField.Origin: _object.Origin = number; break;
                    case PatchField.NotifyNpc:
                        if (_object.Type == ObjectType.Portal || _object.Type == ObjectType.Container) _object.NotifyNpc = number;
                        break;
                    case PatchField.MagicHitAdjustment:
                        if (_object.WeaponData != null) _object.WeaponData.MagicHitAdjustment = number;
                        break;
                    case PatchField.Complexity:
                        _object.ItemComplexity = number;
                        if (_object.WeaponData != null) _object.WeaponData.MagicTechComplexity = number;
                        break;
                    case PatchField.StandpointDay: _object.StandpointDay = value; break;
                    case PatchField.StandpointNight: _object.StandpointNight = value; break;
                    case PatchField.LevelScheme: _object.AutoLevelScheme = number; break;
                    case PatchField.Faction: _object.Faction = number; break;
                }
            }

            public void ChangeFlags(PatchField field, uint mask, bool raise)
            {
                string name = field switch
                {
                    PatchField.ObjectFlags => "obj_f_flags",
                    PatchField.PortalFlags => "obj_f_portal_flags",
                    PatchField.ItemFlags => "obj_f_item_flags",
                    PatchField.CritterFlags => "obj_f_critter_flags",
                    _ => "obj_f_npc_flags",
                };
                uint flags = Character.Casting.GetObjectFlags(_object, name);
                _world.WriteSpellObjectFlags(_object, name, raise ? flags | mask : flags & ~mask);
            }

            public int? GetSkill(bool isTech, int skill)
            {
                if (!IsCritter) return null;
                _object.StoreCritterGrowth(); // what the living critter has now
                int[] skills = isTech ? _object.TechSkills : _object.BasicSkills;
                return skills != null && skill < skills.Length ? skills[skill] : 0;
            }

            public void SetSkill(bool isTech, int skill, int value)
            {
                int[] skills = isTech ? _object.TechSkills : _object.BasicSkills;
                if (skills == null || skill >= skills.Length) return;
                skills[skill] = value;
                if (isTech) _object.Critter?.Skills.LoadTech(skills);
                else _object.Critter?.Skills.LoadBasic(skills);
            }

            public void SetScript(int point, int number, uint flags, uint counters)
            {
                _object.SetScriptNumber((Sap)point, number);
                WorldObject.ScriptSlotState slot = _object.ScriptSlot(point);
                slot.Flags = flags;
                slot.Counters = counters;
            }
        }
    }
}
