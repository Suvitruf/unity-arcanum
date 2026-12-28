using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Art;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>The pictures of a thing in the interface: in a pack and on the figure of whoever wears it. The thing keeps
    /// them.</summary>
    public sealed class ItemPictures
    {
        private readonly ObjectArt _pictures;
        private readonly ArtCache _art;

        public ItemPictures(ObjectArt pictures, ArtCache art)
        {
            _pictures = pictures;
            _art = art;
        }

        /// <summary>The picture in a pack. A thing on the ground can have another one, with another size. Null when there is
        /// none.</summary>
        public Sprite InPack(WorldObject item)
        {
            if (!item || item.Icon) return item ? item.Icon : null;
            string path = item.InventoryArtId is uint inPack && IsOfThing(inPack) ? Existing(inPack) : null;
            if (path == null && IsOfThing(item.ArtId))
                path = Existing(ArtId.WithItemDisposition(item.ArtId, ArtId.ItemDispositionInventory));
            path ??= Existing(item.ArtId);
            if (path != null) item.Icon = _art?.Icon(path);
            return item.Icon;
        }

        /// <summary>The picture on the figure (redraw_inven, inven_ui.c:3378): of a weapon
        /// <c>OBJ_F_WEAPON_PAPER_DOLL_AID</c>, of armour <c>OBJ_F_ARMOR_PAPER_DOLL_AID</c>. Of anything else, and when that one
        /// is missing, the picture in the pack.</summary>
        public Sprite OnFigure(WorldObject item)
        {
            if (!item) return null;
            if (item.DollIcon) return item.DollIcon;
            if ((item.Type == ObjectType.Weapon || item.Type == ObjectType.Armor) && item.PaperDollArtId is uint worn
                && IsOfThing(worn) && Existing(worn) is string path) item.DollIcon = _art?.Icon(path);
            return item.DollIcon ? item.DollIcon : InPack(item);
        }

        private static bool IsOfThing(uint art) => ArtId.Type(art) == ArtId.TypeItem;

        private string Existing(uint art) => _pictures.Find(art) is string path && _pictures.Has(path) ? path : null;
    }
}
