using Arcanum.Magick;

namespace Arcanum.Runtime.World
{
    // What the hotkeys ask of the world. What is public answers by itself.
    public sealed partial class ArcanumSectorDemo : IHotkeyWorld
    {
        private const int DuplicateHotkeyLine = 4000; // intgame.mes

        Spell IHotkeyWorld.FindSpell(int id) => _tables.FindSpell(id);

        Spell IHotkeyWorld.ItemSpellById(WorldObject item, int id) => ItemSpellById(item, id);

        bool IHotkeyWorld.MoveOwnItem(WorldObject item, int location) => _packs.SetLocation(item, _playerObject, location);

        void IHotkeyWorld.WieldFromHotkey(WorldObject item, int slot)
        {
            ItemRefusal refusal = _itemRules.CheckWield(_playerObject, item, slot);
            if (refusal != ItemRefusal.None) _packs.ItemError(_playerObject, refusal);
            else _packs.SetLocation(item, _playerObject, EquipmentSlots.LocOf(slot));
        }

        void IHotkeyWorld.TellHotkeyTaken() => _messages.Hint(_texts.Interface(DuplicateHotkeyLine));

        void IHotkeyWorld.ReturnToMainMode()
        {
            if (_windows != null) _windows.CloseAllWindows();
            _targeting.Cancel();
        }

        void IHotkeyWorld.BeginThrowTargeting(WorldObject item) => BeginThrowTargeting(item);

        void IHotkeyWorld.CastSpell(Spell spell, bool onSelf) => CastSpell(spell, onSelf);
    }
}
