using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // What the interface asks the world of a creature and of the turn.
    public sealed partial class ArcanumSectorDemo
    {
        private static readonly int[] AlignmentArts = { 634, 390, 389, 388, 387, 386 };

        internal int RemainingExperience(Critter subject)
            => _tables.Levels?.Remaining(subject.Level, StatLevels.Of(subject.Body, 18), Gameplay.NoLevelLimit) ?? 0;

        /// <summary>Progress toward the next level, 0-1000, for the bottom bar's experience gauge.</summary>
        internal int ExperienceProgressPermille(Critter subject)
            => _tables.Levels?.ProgressPermille(subject.Level, StatLevels.Of(subject.Body, 18), Gameplay.NoLevelLimit) ?? 0;

        public int AlignmentArt(WorldObject obj)
        {
            if (!obj || !_playerObject || (_playerObject.SpellFlags & 0x80) == 0
                || (obj.Type != ObjectType.Pc && obj.Type != ObjectType.Npc)
                || (obj != _playerObject && CombatEngaged && !obj.IsDead)) return 0;
            return AlignmentArts[System.Math.Clamp((StatLevels.Of(obj, 19) + 1000) / (2000 / 6), 0, 5)];
        }

        public void HighlightMaintained(MaintainedSpell run)
        {
            if (!_hoverCtrl) return;
            WorldObject target = run?.TargetObject;
            if (!target && run != null) target = run.SummonedObjects.Find(obj => obj);
            _hoverCtrl.SpellHighlight = target ? target : run?.Parent;
        }

        /// <summary>Turn-based combat is on and the turn is not the local player's: the interface takes
        /// no key and no button (engine <c>intgame_process_event</c>, retail 0x54B647-0x54B69F).</summary>
        public bool IsOthersTurn => Combat != null && Combat.TurnBasedActive && !Combat.IsTurn(LocalCritter);

        /// <summary>Stops the world camera reacting to drag / wheel / pan keys while a map window, which
        /// uses the same input, is open.</summary>
        public void LockCameraInput(bool locked)
        {
            // Counted: one map window can open the other before it finishes closing.
            _cameraInputLocks = System.Math.Max(0, _cameraInputLocks + (locked ? 1 : -1));
            if (_camController) _camController.IsInputLocked = _cameraInputLocks > 0;
        }

        private int _cameraInputLocks;
        private bool _isViewHeldByWindow;

        // Under a big window — the book, the inventory, the sheet, the logbook, the reading screen —
        // and under the sleep menu the engine does not scroll the view (intgame_mode_scrolling,
        // intgame.c:724-746; main.c:412, :692), and the window's lens puts the view on the player as
        // it opens (intgame_pc_lens_do → sub_551A10, intgame.c:4421). The map scrolls itself.
        private void RefreshViewLock()
        {
            bool isHeld = UI.BigWindows.StopsScrolling(_windows) || RestMenuOpen;
            if (isHeld == _isViewHeldByWindow) return;
            _isViewHeldByWindow = isHeld;
            LockCameraInput(isHeld);
            if (isHeld && _camController) _camController.SnapToTarget();
        }

        /// <summary>What the message window says of an item (<see cref="ItemExamine"/>). The numbers are those of its
        /// wearer, or of the player when nobody wears it.</summary>
        internal UI.HudMessage DescribeItem(WorldObject item)
        {
            WorldObject wearer = EquipmentSlots.IsWornLoc(item.InvLocation) ? FindSpellObject(item.ParentOid) : null;
            if (!wearer) wearer = _playerObject;
            // object_examine: an unidentified item goes by another name.
            string name = Character.NpcItemServices.IsIdentified(item) || item.Type == ObjectType.Key ? item.DisplayName
                : _texts.Description(item.UnidentifiedDescription);
            return ItemExamine.Describe(item, wearer ? wearer.EnsureCritter() : null, new ItemExamine.Texts
            {
                Name = name,
                Effects = _texts.ItemEffects(item.EffectsLine),
                Interface = _texts.Interface,
                Ammunition = _texts.Item,
            });
        }

        /// <summary>What the message window says of a component of the book while the pointer is on it
        /// (schematic_ui.c:719-733 → tb_ui.c <c>sub_57CCF0</c>): the examine block of the PROTOTYPE object, as for an
        /// item under the pointer in the inventory.</summary>
        public UI.HudMessage DescribePrototype(int protoNum)
        {
            ObjectProtoInfo proto = ProtoInfo(protoNum);
            if (proto == null || !Interaction.IsItemType(proto.Type)) return null;
            if (!_examinedPrototype)
            {
                var holder = new GameObject("ExaminedPrototype");
                holder.transform.SetParent(transform, false);
                holder.SetActive(false);
                _examinedPrototype = holder.AddComponent<WorldObject>();
            }
            _examinedPrototype.Type = proto.Type;
            _examinedPrototype.ArtId = proto.CurrentArtId;
            _examinedPrototype.PrototypeNumber = protoNum;
            _examinedPrototype.InvLocation = -1;
            ObjectBuilder.FillItem(_examinedPrototype, null, proto);
            _examinedPrototype.DisplayName = _objects.NameOf(protoNum);
            _objects.NameKey(_examinedPrototype);
            return DescribeItem(_examinedPrototype);
        }

        private WorldObject _examinedPrototype; // stands in for the engine's prototype objects

        /// <summary>The NPC follows the player, straight or through another.</summary>
        public bool FollowsPlayer(WorldObject npc) => _playerObject && FollowerRules.PcLeader(npc, FindNpcLeader) == _playerObject;
    }
}
