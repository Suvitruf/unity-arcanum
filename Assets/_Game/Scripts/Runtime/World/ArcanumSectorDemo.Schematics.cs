using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.UI;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        /// <summary>SAT_START_SCHEMATIC_UI (script.c:2706-2719): the operand supplies the crafter, a PC
        /// for itself and anybody else for its PC leader. NOT retail behaviour: in retail the action
        /// reaches a callback slot nothing ever fills (<c>sub_460B50</c> calls slot +0x110, and
        /// <c>tb_ui_init</c> 0x57C6E0 writes +0x10C and +0x114 only), and none of the 2399 shipped scripts
        /// uses it. Supported for custom modules —
        /// documentation_unity/gameplay-options.md. A follower's book opens in the shipped game from the dialog
        /// action <c>su</c>, which calls <see cref="ToggleSchematicUi"/> itself.</summary>
        public void StartSchematicUi(object crafter)
        {
            if (!(crafter is WorldObject body) || !body) return;
            WorldObject owner = SchematicOwner(body);
            if (!owner || owner != _playerObject) return;
            ToggleSchematicUi(body, owner);
        }

        /// <summary>Engine <c>schematic_ui_toggle(primary, secondary)</c> (retail 0x56D130): the book
        /// of <paramref name="crafter"/> — its degrees, its expertise, its pack — shown to
        /// <paramref name="viewer"/>, who hears the answers. A book that is up closes, before any test;
        /// a dead crafter or viewer opens nothing, without a word; nothing else is asked — no leader,
        /// no combat, no action points. The HUD button and the key pass the player twice, the dialog
        /// action <c>su</c> the NPC spoken to and the player (dialog_ui.c:334-339).</summary>
        public void ToggleSchematicUi(WorldObject crafter, WorldObject viewer)
        {
            if (!_windows) return;
            if (_windows.TryGetOpenWindow(out CraftingWindow current)) { current.Close(); return; }
            if (!crafter || !viewer) return;
            Critter actor = crafter.EnsureCritter();
            Critter player = viewer.EnsureCritter();
            if (actor == null || player == null || crafter.IsDead || viewer.IsDead || actor.Stats.Hp <= 0 || player.Stats.Hp <= 0) return;
            ReturnToMainMode(); // intgame_mode_set(MAIN): windows and aims go
            CraftingWindow window = _windows.OpenWindow<CraftingWindow>();
            if (window) window.BindCrafter(actor);
        }

        private WorldObject SchematicOwner(WorldObject body)
        {
            var seen = new HashSet<WorldObject>();
            while (body && seen.Add(body))
            {
                if (body.Type == ObjectType.Pc) return body;
                if (body.Type != ObjectType.Npc) return null;
                WorldObject leader = !string.IsNullOrEmpty(body.LeaderOid) ? FindSpellObject(body.LeaderOid) : null;
                if (!leader) leader = body.GetComponent<FollowerController>()?.Leader;
                if (!leader && body.IsFollower && _party != null && _party.Contains(body.Critter)) leader = _playerObject;
                body = leader;
            }
            return null;
        }

        /// <summary>Find a component in the selected crafter's pack, preserving the authored alternative
        /// priority. Hotkey inventory slots are a fallback after ordinary backpack locations.</summary>
        public WorldObject FindCraftComponent(WorldObject crafter, int[] alternatives, out int matchedAlt)
        {
            matchedAlt = 0;
            if (!crafter || crafter.Inventory == null || alternatives == null) return null;
            for (int a = 0; a < alternatives.Length; a++)
            {
                int description = ProtoInfo(alternatives[a])?.Description ?? 0;
                WorldObject hotkey = null;
                foreach (WorldObject item in crafter.Inventory)
                {
                    if (!item || (item.ObjectFlags & 1u) != 0 || item.PrototypeNumber != alternatives[a] ||
                        EquipmentSlots.IsWornLoc(item.InvLocation)) continue;
                    // sub_462540 flags 0x7: broken art and descriptions overridden from the prototype
                    // cannot be consumed as schematic components (tig art.c:2230).
                    if (ObjectBreakage.IsItemArtDestroyed(item.ArtId) ||
                        item.DescriptionIndex != description) continue;
                    if (IsHotkeyLocation(item.InvLocation)) { hotkey = item; continue; }
                    matchedAlt = a;
                    return item;
                }
                if (hotkey) { matchedAlt = a; return hotkey; }
            }
            return null;
        }

        public bool CraftSchematic(SchematicInfo schematic, WorldObject crafter)
        {
            if (schematic == null || schematic.IsTitlePage || !crafter) return false;
            WorldObject first = FindCraftComponent(crafter, schematic.Item1, out int alt1);
            WorldObject second = FindCraftComponent(crafter, schematic.Item2, out int alt2);
            if (!first || !second) return false;
            if (!(schematic.ProductFor(alt1, alt2) is int product)) return false;
            // schematic_ui_process (0x56E720) takes the location before either DESTROY script runs.
            UnityEngine.Vector2Int tile = LiveTileOf(crafter);
            ConsumeCraftComponent(first, crafter);
            ConsumeCraftComponent(second, crafter);
            for (int i = 0; i < schematic.Qty; i++)
                if (!TryCreateItemFor(product, crafter, tile, out _)) return false;
            return true;
        }

        /// <summary>Creates an item at <paramref name="holder"/>'s feet and hands it over (engine
        /// <c>object_create</c> at the holder's location + <c>item_transfer</c>): the GET script may veto,
        /// in which case the item stays on the ground. Null when the prototype is not a usable item.</summary>
        public WorldObject CreateItemFor(int protoNum, WorldObject holder)
        {
            if (!holder) return null;
            TryCreateItemFor(protoNum, holder, LiveTileOf(holder), out WorldObject made);
            return made;
        }

        // Only creation can fail the combine. A refused transfer leaves the item on the ground,
        // and a successful stack merge can destroy the new instance before transfer returns.
        private bool TryCreateItemFor(int protoNum, WorldObject holder, UnityEngine.Vector2Int tile, out WorldObject made)
        {
            made = CreateItemFromProto(protoNum, -1,
                oid: $"CRAFT_{protoNum}_{System.Guid.NewGuid():N}", parent: holder.transform);
            if (!made) return false;
            // object_create places the item loose before item_transfer runs GET. A veto leaves it there;
            // a callback may instead destroy or move it, so never drop it again afterward.
            NotifyItemDropped(made, tile);
            TryTransferItem(made, holder);
            return true;
        }

        private SchematicTable _schematicTable;
        private Formats.Text.MesFile _schematicTextMes;

        /// <summary>The crafting registry (<c>rules/schematic.mes</c> + <c>mes/schematic_text.mes</c>),
        /// read once.</summary>
        public SchematicTable Schematics
        {
            get
            {
                if (_schematicTable == null && _vfs != null)
                    _schematicTable = SchematicTable.Read(ReadMes("rules/schematic.mes"), SchematicText);
                return _schematicTable;
            }
        }

        /// <summary><c>mes/schematic_text.mes</c>: names, descriptions and the book's messages (0 missing
        /// items / 1 no expertise / 2 combined / 3–5 button rollovers).</summary>
        public Formats.Text.MesFile SchematicText
            => _schematicTextMes ?? (_schematicTextMes = ReadMes("mes/schematic_text.mes"));

        private Formats.Text.MesFile ReadMes(string path)
            => _vfs != null && _vfs.Exists(path) ? Formats.Text.MesReader.Read(_vfs.ReadAllBytes(path)) : null;

        /// <summary>A schematic's name as the engine's <c>schematic_ui_product_name</c> gives it
        /// (schematic_ui.c:1532-1542, retail 0x56E9D0): the NAME line of its record —
        /// <c>schematic_text.mes[schematic.mes[id + 0]]</c> — and not the name of the thing it makes,
        /// which differs for 12 of the 62 found schematics ("Illuminated Decoy", "Bullets", …). An id
        /// with no record reads line 0 of the text file, as <c>atoi</c> of a missing line does.</summary>
        public string SchematicName(int schematicId)
        {
            SchematicInfo schematic = Schematics?.Get(schematicId);
            if (schematic != null) return schematic.Name ?? "";
            return SchematicText != null && SchematicText.TryGet(0, out string first) ? first : "";
        }

        /// <summary>What the message window says of a component of the book while the pointer is on
        /// it (schematic_ui.c:719-733 → tb_ui.c <c>sub_57CCF0</c>: the examine block of the PROTOTYPE
        /// object, as for an item under the pointer in the inventory): its name, the units of an
        /// ammunition prototype, its weight.</summary>
        public string BuildProtoRollover(int protoNum)
        {
            ObjectProtoInfo proto = ProtoInfo(protoNum);
            if (proto == null) return null;
            var text = new System.Text.StringBuilder(ProtoDisplayName(protoNum) ?? "");
            int quantity = proto.Type == ObjectType.Gold ? proto.GoldQuantity ?? 0
                : proto.Type == ObjectType.Ammo ? proto.AmmoQuantity ?? 0 : 0;
            if (quantity > 0) text.Append($"\nQuantity: {quantity}");
            if (proto.Weight > 0) text.Append($"\nWeight: {proto.Weight} stone");
            return text.ToString();
        }

        /// <summary>The art a component slot shows for a prototype (schematic_ui.c:1313-1334): a weapon's
        /// or armour's PAPER-DOLL art in SCHEMATIC disposition when that art exists, else its inventory
        /// icon.</summary>
        public UnityEngine.Sprite ProtoSchematicIcon(int protoNum)
        {
            const int ItemDispositionSchematic = 3; // TIG_ART_ITEM_DISPOSITION_SCHEMATIC
            ObjectProtoInfo proto = ProtoInfo(protoNum);
            if (proto == null || _vfs == null) return null;
            uint artId = proto.CurrentArtId;
            string path = null;
            // OBJ_F_WEAPON_PAPER_DOLL_AID / OBJ_F_ARMOR_PAPER_DOLL_AID, not the art the item lies on
            // the ground with: prototype 8152 has two different ones.
            uint dollArt = proto.PaperDollArtId ?? 0;
            if ((proto.Type == ObjectType.Weapon || proto.Type == ObjectType.Armor) && dollArt != 0
                && Formats.Art.ArtId.Type(dollArt) == Formats.Art.ArtId.TypeItem)
            {
                string p = ResolveObjectArt(Formats.Art.ArtId.WithItemDisposition(dollArt, ItemDispositionSchematic));
                if (p != null && _vfs.Exists(p)) path = p;
            }
            if (path == null)
            {
                uint? invAid = proto.InvAid;
                if ((!invAid.HasValue || invAid.Value == 0) && Formats.Art.ArtId.Type(artId) == Formats.Art.ArtId.TypeItem)
                    invAid = Formats.Art.ArtId.WithItemDisposition(artId, Formats.Art.ArtId.ItemDispositionInventory);
                if (invAid.HasValue && invAid.Value != 0)
                {
                    string p = ResolveObjectArt(invAid.Value);
                    if (p != null && _vfs.Exists(p)) path = p;
                }
            }
            return path != null ? GetSprite(path, new UnityEngine.Vector2(0.5f, 0.5f)) : null;
        }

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

        // schematic_ui_process (schematic_ui.c:1467-1487). An ammunition component gives one unit
        // (item_ammo_transfer(crafter, NULL, 1, …), item.c:3113-3167): a stack with none to give is left
        // as it is, the last unit takes the object with it, and the holder's inventory is told of the
        // change either way (sub_466D60). Anything else is destroyed.
        private void ConsumeCraftComponent(WorldObject item, WorldObject crafter)
        {
            if (!item) return;
            if (item.Type != ObjectType.Ammo)
            {
                NotifyObjectConsumed(item);
                return;
            }

            if (item.AmmoQuantity < 1) return;
            if (item.AmmoQuantity == 1) NotifyObjectConsumed(item);
            else item.AmmoQuantity--;
            InventoryChanged?.Invoke(crafter);
        }
    }
}
