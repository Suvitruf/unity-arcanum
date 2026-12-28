using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.Art;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.UI;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What crafting needs of the world: things go and others come.</summary>
    public interface ICraftingWorld
    {
        Vector2Int LiveTileOf(WorldObject obj);

        /// <summary>The thing is used up. Its script may keep it.</summary>
        void NotifyObjectConsumed(WorldObject item);

        /// <summary>Makes a thing on the tile and hands it over. A refused one stays on the ground and counts as made.</summary>
        bool TryCreateItemFor(int proto, WorldObject holder, Vector2Int tile, out WorldObject made);

        /// <summary>Windows and aims go (<c>intgame_mode_set</c>).</summary>
        void ReturnToMainMode();
    }

    /// <summary>Making things by the schematics (<c>schematic_ui.c</c>): whose book is open, what is found in the pack, and what
    /// comes of it. The window is <see cref="CraftingWindow"/>.</summary>
    public sealed class Crafting
    {
        private const int SchematicPicture = 3; // TIG_ART_ITEM_DISPOSITION_SCHEMATIC

        private readonly ICraftingWorld _world;
        private readonly WindowsManager _windows;
        private readonly ProtoLibrary _protos;
        private readonly ObjectArt _pictures;
        private readonly ArtCache _art;
        private readonly Packs _packs;

        public Crafting(ICraftingWorld world, WindowsManager windows, ProtoLibrary protos, ObjectArt pictures, ArtCache art, Packs packs)
        {
            _world = world;
            _windows = windows;
            _protos = protos;
            _pictures = pictures;
            _art = art;
            _packs = packs;
        }

        /// <summary>Opens or closes the book of somebody, with their degrees, expertise and pack
        /// (<c>schematic_ui_toggle</c>, retail 0x56D130). An open book closes before any test. The dead open none, without a
        /// word. Nothing else is asked, neither for a leader nor for a fight or points. The button and the key name the player
        /// twice, the dialogue action <c>su</c> the NPC spoken to and the player (dialog_ui.c:334-339).</summary>
        /// <param name="viewer">Hears the answers.</param>
        public void ToggleBook(WorldObject crafter, WorldObject viewer)
        {
            if (!_windows) return;
            if (_windows.TryGetOpenWindow(out CraftingWindow open))
            {
                open.Close();
                return;
            }

            if (!IsAlive(crafter) || !IsAlive(viewer)) return;
            _world.ReturnToMainMode();
            CraftingWindow window = _windows.OpenWindow<CraftingWindow>();
            if (window) window.BindCrafter(crafter.EnsureCritter());
        }

        private static bool IsAlive(WorldObject body)
            => body && !body.IsDead && body.EnsureCritter() is Critter critter && critter.Stats.Hp > 0;

        /// <summary>Finds a component in the crafter's pack. The alternatives come in the order of the schematic. A thing in the
        /// hotkey bar is taken only when the pack has none.</summary>
        /// <param name="matched">Which of the alternatives it is.</param>
        public WorldObject FindComponent(WorldObject crafter, int[] alternatives, out int matched)
        {
            matched = 0;
            if (!crafter || crafter.Inventory == null || alternatives == null) return null;
            for (int i = 0; i < alternatives.Length; i++)
            {
                int description = _protos.Get(alternatives[i])?.Description ?? 0;
                WorldObject inHotkeys = null;
                foreach (WorldObject item in crafter.Inventory)
                {
                    if (!item || (item.ObjectFlags & 1u) != 0 || item.PrototypeNumber != alternatives[i]
                        || EquipmentSlots.IsWornLoc(item.InvLocation)) continue;
                    // sub_462540 flags 0x7: a broken thing, or one with a name of its own, is no component (tig art.c:2230).
                    if (ObjectBreakage.IsItemArtDestroyed(item.ArtId) || item.DescriptionIndex != description) continue;
                    matched = i;
                    if (!Hotkeys.IsLocation(item.InvLocation)) return item;
                    inHotkeys = item;
                }

                if (inHotkeys) return inHotkeys;
            }

            matched = 0;
            return null;
        }

        /// <summary>Uses up the two components and makes what comes of them. False when a component is missing or the result
        /// could not be made.</summary>
        public bool Craft(SchematicInfo schematic, WorldObject crafter)
        {
            if (schematic == null || schematic.IsTitlePage || !crafter) return false;
            WorldObject first = FindComponent(crafter, schematic.Item1, out int firstMatch);
            WorldObject second = FindComponent(crafter, schematic.Item2, out int secondMatch);
            if (!first || !second || !(schematic.ProductFor(firstMatch, secondMatch) is int product)) return false;
            // schematic_ui_process (0x56E720) takes the place before the script of either component runs.
            Vector2Int tile = _world.LiveTileOf(crafter);
            UseUp(first, crafter);
            UseUp(second, crafter);
            for (int i = 0; i < schematic.Qty; i++)
                if (!_world.TryCreateItemFor(product, crafter, tile, out _)) return false;
            return true;
        }

        // schematic_ui_process (schematic_ui.c:1467-1487). Ammunition gives one round (item_ammo_transfer(crafter, NULL, 1, …),
        // item.c:3113-3167): a stack with none to give is left as it is, the last round takes the stack with it, and whoever
        // holds it is told of the change (sub_466D60). Anything else is destroyed.
        private void UseUp(WorldObject item, WorldObject crafter)
        {
            if (!item) return; // the script of the first component took the second
            if (item.Type != ObjectType.Ammo)
            {
                _world.NotifyObjectConsumed(item);
                return;
            }

            if (item.AmmoQuantity < 1) return;
            if (item.AmmoQuantity == 1) _world.NotifyObjectConsumed(item);
            else item.AmmoQuantity--;
            _packs.NoteChange(crafter);
        }

        /// <summary>The picture of a component in its place in the book (schematic_ui.c:1313-1334): a weapon or armour as it is
        /// worn (<c>OBJ_F_WEAPON_PAPER_DOLL_AID</c>, <c>OBJ_F_ARMOR_PAPER_DOLL_AID</c>), drawn for schematics, when there is
        /// such a picture, else as it lies in the pack.</summary>
        public Sprite PictureOf(int proto)
        {
            ObjectProtoInfo info = _protos.Get(proto);
            if (info == null) return null;
            string path = null;
            // Not the picture of the thing on the ground: prototype 8152 has two different ones.
            uint worn = info.PaperDollArtId ?? 0;
            if ((info.Type == ObjectType.Weapon || info.Type == ObjectType.Armor) && ArtId.Type(worn) == ArtId.TypeItem && worn != 0)
                path = _pictures.Find(ArtId.WithItemDisposition(worn, SchematicPicture));
            if (!_pictures.Has(path))
            {
                uint inPack = info.InvAid ?? 0;
                if (inPack == 0 && ArtId.Type(info.CurrentArtId) == ArtId.TypeItem)
                    inPack = ArtId.WithItemDisposition(info.CurrentArtId, ArtId.ItemDispositionInventory);
                path = inPack != 0 ? _pictures.Find(inPack) : null;
            }

            return _pictures.Has(path) && _art != null ? _art.Icon(path) : null;
        }
    }
}
