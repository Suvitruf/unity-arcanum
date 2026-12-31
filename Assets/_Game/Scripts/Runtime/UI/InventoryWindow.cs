using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Controls;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The dual-panel inventory window. Items sit at their exact cells (from <c>InvLocation</c>), occupy
    /// the cells their icon needs (32px each), and are dragged to move within a grid, to the paperdoll, or
    /// between the PC and a container/NPC. Loot routes through here (replacing the IMGUI loot), and barter
    /// too: in barter mode a drop across the divide is an immediate purchase/sale at the engine's
    /// <c>item_cost</c> price (see <see cref="Character.BarterPricing"/>), like the original inven_ui.
    /// </summary>
    public sealed class InventoryWindow : BaseWindow
    {
        private const int Columns = 10;     // engine loose grid is 10 wide; location = col + 10*row

        private enum Mode { Inventory, Loot, Barter, Member, Inspect, NpcIdentify, NpcRepair, Steal }

        [Tooltip("The left half's picture: the art of the mode (223 the doll, 234 loot, 235 barter, 825 a follower).")]
        [SerializeField] private Image _leftBackground;
        [Tooltip("The scroll bar of the other side's pack.")]
        [SerializeField] private Scrollbar _otherScroll;
        [SerializeField] private GameObject _dollPanel;        // the paperdoll's worn slots (LEFT)
        [SerializeField] private InventoryGridView _pcGrid;    // PC loose grid, in its own panel (RIGHT)
        [SerializeField] private Image[] _equipSlots;          // 9 paperdoll slots, HELMET..BOOTS (loc 1000..1008)
        [Tooltip("The other side's doll: art 349 at (0,134) in the loot picture, 337 at (0,157) in the barter one.")]
        [SerializeField] private Image _targetDoll;
        [Tooltip("The nine worn slots of the other side's doll, HELMET..BOOTS, two thirds the size of the player's.")]
        [SerializeField] private Image[] _targetSlots;
        [Tooltip("The picture of what the window is open on, at (183,33): a portrait or the icon of its kind.")]
        [SerializeField] private Image _targetPortrait;
        [Tooltip("The NPC's picture in its identify and repair services, 32x32 at (141,36).")]
        [SerializeField] private Image _servicePortrait;
        [Tooltip("The player's doll over the pack, outside the plain inventory: art 341 at (358,0).")]
        [SerializeField] private Image _pcDoll;
        [Tooltip("The nine worn slots of the player's doll over the pack, HELMET..BOOTS.")]
        [SerializeField] private Image[] _pcDollSlots;
        [Tooltip("The load's three lines on the player's doll over the pack.")]
        [SerializeField] private TMP_Text _pcDollSummary;
        [SerializeField] private GameObject _otherPanel;       // chest/NPC grid (LEFT in loot, replaces the doll)
        [SerializeField] private InventoryGridView _otherGrid;
        [SerializeField] private DraggableItem _itemTemplate;  // inactive; cloned per item
        [SerializeField] private RectTransform _dragLayer;     // dragged items reparent here (render on top)
        [SerializeField] private Button _takeAllBtn;
        [SerializeField] private Button _arrangeBtn;
        [SerializeField] private Button PreviousFollower, NextFollower, LensClose;
        [SerializeField] private LocalMapView LensView;
        [Tooltip("Attack and defence on the plain, player and target dolls, in pairs.")]
        [SerializeField] private TMP_Text[] Ratings;
        [Tooltip("The engine's use box: an item dropped on it is used (a lockpick is then aimed at a target).")]
        [SerializeField] private Image UseBox;
        [Tooltip("The engine's drop box: an item of the player's dropped on it is put down where the player stands.")]
        [SerializeField] private Image DropBox;
        [SerializeField] private Image GambleBox;
        private const int GambleIdle = 345, GambleAllowed = 344, GambleRefused = 346;
        private int _gambleArt = GambleIdle;
        [SerializeField] private TMP_Text _summaryText;   // total carried weight + worth of the PC's items
        [SerializeField] private TMP_Text _barterInfoText;    // barter: merchant name + gold (left panel)
        [SerializeField] private TMP_Text _barterStatusText;  // barter: the merchant's buy/sell/refuse line
        [SerializeField] private TMP_Text _pcGoldText;         // the PC's gold: the first counter of the right column
        [Tooltip("The four ammunition counters under the gold: arrows, bullets, power cells, fuel.")]
        [SerializeField] private TMP_Text[] _ammoTexts;
        [SerializeField] private TMP_Text _serviceText;        // NPC identify/repair: the NPC's quote (doll panel)

        [Inject] private Character.LocalPlayer _localPlayer;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private IInventoryWorld _world;
        [Inject] private ItemRules _rules;
        [Inject] private ItemPictures _pictures;
        [Inject] private Packs _packs;
        [Inject] private Trade _trade;
        [Inject] private Character.GameState _state;
        [Inject] private GameTexts _texts;
        [Inject] private InterfaceHud _hud;
        [Inject] private GameEvents _events;       // pickup/drop item sounds
        [Inject] private GameInput _input;
        [Inject] private Targeting _targeting;
        [Inject] private PortraitGallery _gallery;

        private WorldObject _pc, _other;
        private Mode _mode;
        private bool _memberShowWorn;              // Member mode: LEFT shows worn items (else the backpack)
        private GameObject _memberBar;             // the "Inventory / Worn Items" toggle bar (runtime-built)
        private Button _memberInvBtn, _memberWornBtn;
        private WorldObject _npcBody;              // barter: the merchant NPC (markup + reaction live here)
        private Character.NpcCharacter _npc;       // barter: the merchant's critter (gold + reaction)
        private bool _freeTrade;                   // barter with a party follower: items move freely, no gold
        private System.Action _barterClosed;       // hands control back to the dialog when barter ends
        private NpcBarterLines _chatter;           // the merchant's gd_npc/override lines (null = plain English)
        private IDialogContext _chatterCtx;        // expands @pcname@/@npcname@ codes in chatter lines
        private Character.DialogContextAdapter _serviceCtx; // NPC identify/repair: the NPC's generated lines
        private DraggableItem _serviceHover;                // NPC identify/repair: the item under the cursor
        private readonly List<GameObject> _spawned = new List<GameObject>();

        private bool IsService => _mode == Mode.NpcIdentify || _mode == Mode.NpcRepair;

        // A creature on the other side — a companion, a body, a merchant, the one whose pockets are
        // picked — shows its pack or what it wears, by the two buttons over the left panel
        // (inven_ui.c:891: the pair exists when the target is not a container). A chest has only a pack.
        private bool HasMemberPanel => _mode != Mode.Inventory && !IsService
            && TargetDollHolder && TargetDollHolder.Type != ObjectType.Container;

        // The player's own pack / doll pair: in every mode that has another side.
        private bool HasPcPair => _mode != Mode.Inventory && !IsService;
        private bool _pcShowWorn;
        private GameObject _pcBar;
        private Button _pcPackBtn, _pcWornBtn;

        private void EnsurePcToggle()
        {
            if (_pcBar == null)
            {
                if (!HasPcPair) return;
                _pcBar = new GameObject("PcToggle", typeof(RectTransform));
                var bar = (RectTransform)_pcBar.transform;
                bar.SetParent(transform, false);
                bar.SetAsLastSibling();
                TopLeft(bar, 0f, 0f, 800f, 400f);
                _pcWornBtn = MakeToggleButton("Doll", bar, DollButtonArt, () => SetPcView(true));
                _pcPackBtn = MakeToggleButton("Pack", bar, PackButtonArt, () => SetPcView(false));
                TopLeft((RectTransform)_pcWornBtn.transform, 713f, 37f, 28f, 27f);
                TopLeft((RectTransform)_pcPackBtn.transform, 751f, 37f, 28f, 27f);
            }

            _pcBar.SetActive(HasPcPair);
            Color on = Color.white, off = new Color(0.6f, 0.6f, 0.6f);
            _pcPackBtn.image.color = _pcShowWorn ? off : on;
            _pcWornBtn.image.color = _pcShowWorn ? on : off;
        }

        private void SetPcView(bool worn)
        {
            _pcShowWorn = worn;
            Refresh();
        }

        // Whose worn things the left doll shows: the merchant's own, not its store's.
        private WorldObject TargetDollHolder => _mode == Mode.Barter ? _npcBody : _other;

        // The interface art of the left half by mode (sub_5782D0, inven_ui.c:3773), and where the other
        // side's pack sits: 8 rows from y 136, or 7 from y 168 in the barter picture.
        private const int DollArt = 223, LootArt = 234, BarterArt = 235, FollowerArt = 825;
        private int _leftArt, _targetDollArt;

        // inven_ui_loot_npc / _barter_npc paperdoll slot rects (inven_ui.c:126, :139 — one table):
        // window coordinates of HELMET, RING1, RING2, MEDALLION, WEAPON, SHIELD, ARMOR, GAUNTLET, BOOTS.
        private static readonly RectInt[] TargetSlotRects =
        {
            new RectInt(157, 182, 42, 42), new RectInt(220, 182, 21, 21), new RectInt(241, 182, 21, 21),
            new RectInt(220, 203, 42, 21), new RectInt(73, 223, 63, 85), new RectInt(220, 224, 63, 85),
            new RectInt(136, 224, 84, 106), new RectInt(94, 182, 42, 42), new RectInt(156, 330, 42, 42),
        };

        private bool BarterPicture => _mode == Mode.Barter || _mode == Mode.Member;

        private bool PricedTrade => _mode == Mode.Barter && !_freeTrade;
        private bool FollowerTrade => _mode == Mode.Member || (_mode == Mode.Barter && _freeTrade);

        private void CycleFollower(bool next)
        {
            if (!FollowerTrade || !HasWorld || !TargetDollHolder || _dragged || IsAskingQuantity) return;
            Character.Critter current = TargetDollHolder.EnsureCritter();
            Character.Critter other = _world.AdjacentFollower(current, next);
            while (other != null && other != current && !_world.CanOpenInventoryOf(other.Body))
                other = _world.AdjacentFollower(other, next);
            if (other == null || other == current) return;
            ClearHover();
            _arrangeVertical = false;
            if (_mode == Mode.Member) OpenMemberInventory(other.Body);
            else
            {
                System.Action closed = _barterClosed;
                _barterClosed = null;
                OpenBarter(other.Body, closed);
            }
        }

        private void ApplyModeLayout()
        {
            if (GambleBox) GambleBox.gameObject.SetActive(BarterPicture);
            bool cycle = FollowerTrade && HasWorld && TargetDollHolder && _world.AdjacentFollower(TargetDollHolder.EnsureCritter(), true) != null;
            if (PreviousFollower) PreviousFollower.gameObject.SetActive(cycle);
            if (NextFollower) NextFollower.gameObject.SetActive(cycle);
            bool plain = _mode == Mode.Inventory || IsService;
            if (LensView && LensClose)
            {
                Vector2 pos = plain ? new Vector2(11, -9) : new Vector2(16, -17);
                LensView.Focus = _pc ? _pc.transform : null;
                LensView.Target.rectTransform.anchoredPosition = pos;
                LensClose.image.rectTransform.anchoredPosition = pos;
                if (_sprites != null) LensClose.image.sprite = _sprites.GetInterfaceSprite(plain ? 233 : BarterPicture ? 231 : 232);
            }
            int art = plain ? DollArt : cycle ? FollowerArt : BarterPicture ? BarterArt : LootArt;
            if (_leftBackground && _sprites != null && art != _leftArt)
            {
                Sprite sprite = _sprites.GetInterfaceSprite(art);
                if (sprite)
                {
                    _leftArt = art;
                    _leftBackground.sprite = sprite;
                }
            }

            if (_targetDoll && _sprites != null)
            {
                // Art 337 (358x243) at (0,157) in the barter picture, 349 (358x266) at (0,134) in the loot one.
                int dollArt = BarterPicture ? 337 : 349;
                if (dollArt != _targetDollArt)
                {
                    Sprite doll = _sprites.GetInterfaceSprite(dollArt);
                    if (doll)
                    {
                        _targetDollArt = dollArt;
                        _targetDoll.sprite = doll;
                        _targetDoll.rectTransform.anchoredPosition = new Vector2(0, BarterPicture ? -157 : -134);
                        _targetDoll.rectTransform.sizeDelta = new Vector2(358, BarterPicture ? 243 : 266);
                        // The slots keep their window coordinates whichever picture is under them.
                        int shift = BarterPicture ? 157 : 134;
                        for (int i = 0; _targetSlots != null && i < _targetSlots.Length; i++)
                            if (_targetSlots[i])
                                _targetSlots[i].rectTransform.anchoredPosition =
                                    new Vector2(TargetSlotRects[i].x, -(TargetSlotRects[i].y - shift));
                    }
                }
            }

            if (!_otherGrid) return;
            int top = BarterPicture ? 168 : 136, rows = BarterPicture ? 7 : 8;
            _otherGrid.Rect.anchoredPosition = new Vector2(8, -top);
            _otherGrid.SetVisibleRows(rows);
            int hidden = Mathf.Max(0, InventorySpace.RowsOf(_other) - rows);
            if (_otherGrid.RowOffset > hidden) _otherGrid.RowOffset = hidden;
            if (!_otherScroll) return;
            var bar = (RectTransform)_otherScroll.transform;
            bar.anchoredPosition = new Vector2(330, -top);
            bar.sizeDelta = new Vector2(17, rows * InventoryGridView.CellSize);
            _scrollRows = hidden;
            _otherScroll.gameObject.SetActive(_other && !(HasMemberPanel && _memberShowWorn));
            _otherScroll.size = (float)rows / (rows + hidden);
            _otherScroll.numberOfSteps = hidden + 1;
            _otherScroll.SetValueWithoutNotify(hidden > 0 ? (float)_otherGrid.RowOffset / hidden : 0f);
        }

        // The scroll bar's range in rows (inven_ui.c dword_681510): 4 or 5 for a creature, 88 or 89 for a
        // container.
        private int _scrollRows;

        private void OnOtherScrolled(float value)
        {
            if (!_otherGrid) return;
            int row = Mathf.RoundToInt(value * _scrollRows);
            if (row == _otherGrid.RowOffset) return;
            _otherGrid.RowOffset = row;
            Refresh();
        }

        // The use box (inven_ui.c:1496): art 342 at rest; while an item is dragged over it, 343 if the item
        // can be used from here and 347 if not.
        private const int UseBoxIdleArt = 342, UseBoxUsableArt = 343, UseBoxRefusedArt = 347;
        private const int OifCanUseBox = 0x80, OifUseIsThrow = 0x10000;
        private DraggableItem _dragged;
        private int _useBoxArt = UseBoxIdleArt;

        // What waits for an item of this window, as it is shown: Repair from the skill bar, or a spell cast at a carried
        // thing (inven_ui.c:1551-1575, retail 0x5740AE). Meanwhile nothing is dragged, and a press on an item is the pick.
        private AimMode _shownAim;
        private int _itemUsedFrame = -1;
        private static readonly Color BrokenItemTint = new Color(1f, 0.35f, 0.35f);

        /// <summary>Whether Repair can be aimed into the window as it stands: the plain inventory, or a
        /// container or a body being looted — there the things on the other side can be mended in place
        /// (inven_ui.c:2669). Any other mode is replaced by the plain inventory.</summary>
        public bool TakesRepairAim => IsShown && (_mode == Mode.Inventory || _mode == Mode.Loot);

        /// <summary>Whether a spell aimed at a carried item is aimed into the window as it stands
        /// (spell_ui.c:176): any mode but barter and steal, which are shut for it.</summary>
        public bool TakesSpellAim => IsShown && _mode != Mode.Barter && _mode != Mode.Steal && _mode != Mode.Member;

        // The secondary button anywhere but on an item gives the aim up. When nothing is aimed into the window any more,
        // whatever ended it — an item was picked for Repair, the button, a press of another skill — the inventory closes
        // with the aim (retail 0x551A80 leaves two modes at once). It stays when one aim takes the other's place.
        private void FollowAim()
        {
            AimMode aim = _targeting.IsAtPack ? _targeting.Mode : AimMode.None;
            if (aim != AimMode.None && _itemUsedFrame != Time.frameCount && _input.Up(PointerButton.Secondary))
            {
                _targeting.Cancel();
                aim = AimMode.None;
            }

            if (aim == _shownAim) return;
            bool closes = aim == AimMode.None;
            _shownAim = aim;
            if (closes) Close();
            else Refresh();
        }

        private void ConfigureForAim(DraggableItem d)
        {
            if (_shownAim == AimMode.None) return;
            d.CanDrag = false;
            d.Clicked = picked =>
            {
                WorldObject item = picked ? picked.Item : null;
                if (_shownAim == AimMode.Repair) PickForRepair(item);
                else CastAimedSpellAt(item);
            };
        }

        /// <summary>The press on an item of the window while a spell waits for a carried item. False when
        /// no such spell waits or the window does not show the item.</summary>
        public bool CastAimedSpellAt(WorldObject item)
        {
            if (!item || !HasWorld || !_targeting.IsSpellAtPack) return false;
            _world.ResolveSpellAt(item);
            if (IsShown) Refresh();
            return true;
        }

        // Plain inventory: paperdoll (worn items) on the LEFT, PC loose grid on the RIGHT.
        public void OpenInventory()
        {
            EndBarter();
            _mode = Mode.Inventory;
            _pc = _localPlayer != null && _localPlayer.Character != null ? _localPlayer.Character.Body : null; _other = null;
            if (_dollPanel != null) _dollPanel.SetActive(true);
            if (_otherPanel != null) _otherPanel.SetActive(false);
            Refresh();
        }

        /// <summary>Free exchange with a companion, from the portrait menu.</summary>
        public void OpenMemberInventory(WorldObject member)
        {
            EndBarter();
            _mode = Mode.Member;
            _barterStatus = "";
            _pc = _localPlayer != null && _localPlayer.Character != null ? _localPlayer.Character.Body : null;
            _other = member;
            _freeTrade = true;
            SetTradePartner(member);
            ResetOtherView();
            if (_dollPanel != null) _dollPanel.SetActive(false);
            if (_otherPanel != null) _otherPanel.SetActive(true);
            Refresh();
        }

        /// <summary>The steal window (engine <c>INVEN_UI_MODE_STEAL</c>, opened by Pick Pocket on a living
        /// creature): the creature's own things on the LEFT — its pack, or what it wears, by the two
        /// buttons — and the player's on the RIGHT. Nothing changes hands in the window: dragging an item
        /// across, or a secondary click on it, sends the player to try, and the window closes
        /// (inven_ui.c:1924, retail 0x575100 / 0x575180). Moving things about on one side is free.</summary>
        public void OpenSteal(WorldObject target)
        {
            EndBarter();
            _mode = Mode.Steal;
            _pc = _localPlayer != null && _localPlayer.Character != null ? _localPlayer.Character.Body : null;
            _other = target;
            ResetOtherView();
            if (_dollPanel != null) _dollPanel.SetActive(false);
            if (_otherPanel != null) _otherPanel.SetActive(true);
            Refresh();
        }

        // A window opened on something shows its pack from the top (inven_ui.c:1094: the scroll is 0 and
        // the pack, not the doll, is up), and in order.
        private void ResetOtherView()
        {
            _memberShowWorn = false;
            _pcShowWorn = false;
            if (_otherGrid) _otherGrid.RowOffset = 0;
            ArrangeOtherSide();
        }

        /// <summary>Whether the window shows a creature's pockets, and whose.</summary>
        public WorldObject StealTarget => IsShown && _mode == Mode.Steal ? _other : null;

        /// <summary>Reaches for an item in the steal window: the creature's to take it, the player's to
        /// leave it with the creature. False when the window is not the steal window, the item is on
        /// neither side, or the player cannot try now; else the window closes and the player goes.</summary>
        public bool AttemptTheft(WorldObject item)
        {
            if (_mode != Mode.Steal || !item || !HasWorld || !_pc || !_other) return false;
            bool plant = item.ParentOid == _pc.Oid;
            if (!plant && item.ParentOid != _other.Oid) return false;
            WorldObject target = _other;
            if (!_world.BeginTheft(target, item, plant)) return false;
            Close();
            return true;
        }

        // Loot: the chest/NPC grid takes the LEFT (in place of the doll); PC loose grid stays on the RIGHT.
        public void OpenLoot(WorldObject container)
        {
            EndBarter();
            _mode = Mode.Loot;
            _pc = _localPlayer != null && _localPlayer.Character != null ? _localPlayer.Character.Body : null; _other = container;
            ResetOtherView();
            if (_dollPanel != null) _dollPanel.SetActive(false);
            if (_otherPanel != null) _otherPanel.SetActive(true);
            Refresh();
        }

        /// <summary>See Contents uses the normal inventory view with transfer/use disabled.</summary>
        public void OpenInspect(WorldObject container)
        {
            EndBarter();
            _mode = Mode.Inspect;
            _pc = _localPlayer?.Character?.Body;
            _other = container;
            ResetOtherView();
            if (_dollPanel) _dollPanel.SetActive(false);
            if (_otherPanel) _otherPanel.SetActive(true);
            Refresh();
        }

        /// <summary>Barter with an NPC (engine <c>inven_ui_open(pc, npc, BARTER)</c>): the merchant's goods on
        /// the LEFT — from its substitute-inventory store chest when it has one — and the PC on the RIGHT.
        /// Dropping an item across the divide buys/sells it on the spot. A party follower trades for free.
        /// <paramref name="onClosed"/> fires when the window closes. (A conversation that led here has
        /// ended, as in retail: nothing of it resumes.)</summary>
        public void OpenBarter(WorldObject npc, System.Action onClosed = null)
        {
            EndBarter();
            _mode = Mode.Barter;
            _pc = _localPlayer != null && _localPlayer.Character != null ? _localPlayer.Character.Body : null;
            SetTradePartner(npc);
            _freeTrade = npc && npc.IsFollower;
            _barterClosed = onClosed;

            WorldObject store = HasWorld ? _world.SubstituteInventoryOf(npc) : null;
            _other = store != null ? store : npc;
            ResetOtherView();
            // inven_ui_create (inven_ui.c:1082): looking into a stock arms its restock — the store's when
            // the NPC trades out of one, else the NPC's own.
            if (HasWorld) _world.ArmRestock(_other);
            // A keeper knows what it sells: its goods and its store's are identified (inven_ui.c:686).
            if (HasWorld && npc != null && !npc.IsFollower)
            {
                World.Trade.IdentifyAll(npc);
                if (store != null) World.Trade.IdentifyAll(store);
            }
            // Engine sub_572640: the store's gold is pulled onto the NPC before trading — our critters keep
            // gold as a plain counter, so any gold-pile items collapse into it (and can't be sold as goods).
            AbsorbGoldPiles(_other, _npc);
            AbsorbGoldPiles(_npcBody, _npc);
            SetBarterStatus("");

            if (_dollPanel != null) _dollPanel.SetActive(false);
            if (_otherPanel != null) _otherPanel.SetActive(true);
            Refresh();
        }

        /// <summary>
        /// An NPC works on the PC's items for coin — the dialog <c>ii</c> (identify) and <c>ri</c> (repair)
        /// effects (engine <c>inven_ui_open(pc, npc, INVEN_UI_MODE_NPC_IDENTIFY / _NPC_REPAIR)</c>). The
        /// screen is the plain inventory — paperdoll and backpack, the NPC's own goods are never shown —
        /// with nothing draggable or usable: hovering an item makes the NPC quote a price (or say why
        /// not) and a click on it buys the service. Worn items count too. Closing returns to the game,
        /// not to the conversation.
        /// </summary>
        public void OpenNpcService(WorldObject npc, bool repair)
        {
            EndBarter();
            _mode = repair ? Mode.NpcRepair : Mode.NpcIdentify;
            Character.PlayerCharacter pcChar = _localPlayer != null ? _localPlayer.Character : null;
            _pc = pcChar != null ? pcChar.Body : null;
            _other = null;
            _npcBody = npc;
            _npc = npc != null ? npc.EnsureCritter() as Character.NpcCharacter : null;
            _serviceCtx = pcChar != null && _npc != null
                ? new Character.DialogContextAdapter(pcChar, _npc, _state, _world) : null;
            _serviceHover = null;
            SetServiceStatus("");
            if (_dollPanel != null) _dollPanel.SetActive(true);
            if (_otherPanel != null) _otherPanel.SetActive(false);
            Refresh();
        }

        private Character.ItemServiceQuote ServiceQuote(WorldObject item)
            => _mode == Mode.NpcRepair
                ? Character.NpcItemServices.RepairQuote(item, _localPlayer?.Character, _npc)
                : Character.NpcItemServices.IdentifyQuote(item);

        // inven_ui.c sub_5786C0 / sub_578760: the NPC's answer for the hovered item, in its own words (a
        // generated line; the price lines are printf formats).
        private void OnServiceHovered(DraggableItem d, bool entered)
        {
            if (!IsService || d == null) return;
            if (!entered)
            {
                if (_serviceHover == d) { _serviceHover = null; SetServiceStatus(""); }
                return;
            }

            _serviceHover = d;
            if (d.Item) SetServiceStatus(ServiceQuoteText(d.Item));
        }

        private void OnServiceClicked(DraggableItem d)
        {
            if (d == null || !BuyService(d.Item)) return;
            _serviceHover = null;
            Refresh();
        }

        /// <summary>Whether the window is in an NPC identify / repair mode.</summary>
        public bool IsNpcService => IsService;

        /// <summary>What the NPC says about working on an item (the hover quote); "" outside a service mode.</summary>
        public string ServiceQuoteText(WorldObject item)
        {
            if (!IsService || !item) return "";
            Character.ItemServiceQuote quote = ServiceQuote(item);
            int line = quote.LineStart(_mode == Mode.NpcRepair);
            string text = _serviceCtx?.GeneratedNpcLine(line, line + 99)?.Text;
            if (quote.Answer == Character.ItemServiceAnswer.Price) text = NpcBarterLines.FormatPrices(text, quote.Cost);
            return DialogText.ForDisplay(text ?? "");
        }

        /// <summary>
        /// Buys the service for an item (inven_ui.c:1829/1838 — a click on it). False when the NPC will not
        /// work on it or the PC cannot pay. The engine keeps the last quoted price while the cursor slides
        /// onto an item it will not work on, and writes its "not enough money" reply into a buffer it
        /// clears before drawing; both are fixed here (see documentation_unity/gameplay-options.md): the price is
        /// always the clicked item's, and the reply is shown.
        /// </summary>
        public bool BuyService(WorldObject item)
        {
            if (!IsService || !item || !HasWorld || _npc == null) return false;
            Character.ItemServiceQuote quote = ServiceQuote(item);
            if (quote.Answer != Character.ItemServiceAnswer.Price || quote.Cost <= 0) return false;

            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (pc == null) return false;
            if (pc.Gold < quote.Cost)
            {
                SetServiceStatus(DialogText.ForDisplay(_serviceCtx?.GeneratedNpcClassLine(2000)?.Text ?? ""));
                return false;
            }

            if (_mode == Mode.NpcRepair) _trade.Repair(_npcBody, item, quote.Cost);
            else _trade.Identify(_npcBody, item, quote.Cost);
            SetServiceStatus("");
            return true;
        }

        private void SetServiceStatus(string text)
        {
            if (_serviceText != null) _serviceText.text = text ?? "";
            // No label = the prefab predates the service modes (re-run Arcanum/UI/Create Inventory Window
            // Prefab); don't let the NPC's answers be silent meanwhile.
            else if (!string.IsNullOrEmpty(text)) Debug.Log($"[Service] {text}");
        }

        protected override void OnInit()
        {
            if (Ratings != null)
            {
                for (int i = 0; i < Ratings.Length; i++)
                {
                    TMP_Text number = Ratings[i];
                    BindRating(number.transform, i);
                    if (i < 4) BindRating(number.transform.parent.Find(number.name + "Icon"), i);
                }
            }
            if (_takeAllBtn != null) _takeAllBtn.onClick.AddListener(TakeAll);
            if (_otherScroll) _otherScroll.onValueChanged.AddListener(OnOtherScrolled);
            if (_arrangeBtn) _arrangeBtn.onClick.AddListener(Arrange);
            if (PreviousFollower) PreviousFollower.onClick.AddListener(() => CycleFollower(false));
            if (NextFollower) NextFollower.onClick.AddListener(() => CycleFollower(true));
            if (LensClose) LensClose.onClick.AddListener(() => Close());
        }

        protected override void OnShow()
        {
            if (_sprites != null)
            {
                UiSpriteBinder.BindAll(gameObject, _sprites);
                // BindAll puts every baked picture back — the left half to the doll's 223, the target's
                // figure to 349 — over the one the mode had chosen. Forget what is painted, so the mode
                // picks its art again (sub_5782D0, inven_ui.c:3773); the window outlives its showing.
                _leftArt = _targetDollArt = 0;
            }
            SizeButton(_takeAllBtn);
            SizeButton(_arrangeBtn);
            SizeButton(PreviousFollower);
            SizeButton(NextFollower);
            _arrangeVertical = false; // inven_ui.c:1100
            if (HasWorld)
            {
                _world.NoticePickedPocket();
                _packs.Changed -= OnInventoryChanged;
                _packs.Changed += OnInventoryChanged;
            }
        }


        // The arrange button (inven_ui.c:1343): the player's pack is put in order — by rows on the first
        // press, by columns on the next, and so on by turns — and a companion's with it.
        private bool _arrangeVertical;

        private void Arrange()
        {
            if (!HasWorld || !_pc) return;
            _packs.Arrange(_pc, _arrangeVertical);
            if (_other && (_mode == Mode.Member || (_mode == Mode.Barter && _freeTrade))) _packs.Arrange(_other, _arrangeVertical);
            _arrangeVertical = !_arrangeVertical;
            Refresh();
        }

        // inven_ui_create (inven_ui.c:1042): the pack of whatever the window is opened on — a chest, a
        // body, a merchant; not a companion — is put in order first, by rows.
        private void ArrangeOtherSide()
        {
            if (HasWorld && _other && _other.Type != ObjectType.Pc && _mode != Mode.Member && !(_mode == Mode.Barter && _freeTrade))
                _packs.Arrange(_other, false);
        }

        // inven_ui_update (inven_ui.c:2769): a change in either side's inventory from outside the
        // window — a script, a spell, decay — is drawn on the next frame.
        private bool _isStale;

        private void OnInventoryChanged(WorldObject holder)
        {
            if (IsShown && holder && (holder == _pc || holder == _other || holder == _npcBody)) _isStale = true;
        }

        protected override void OnHide()
        {
            _dragged = null;
            SetGambleArt(GambleIdle);
            // A chest that was being looted shuts (its art and its sound).
            if (_mode == Mode.Loot && HasWorld && _other) _world.ContainerClosed(_other);
            Clear();
            EndBarter();
            if (HasWorld) _packs.Changed -= OnInventoryChanged;
            if (IsAskingQuantity) _hud.Quantity.Cancel();
            ClearHover();
            // Closing the inventory leaves the skill mode (inven_ui_destroy, inven_ui.c:1140) — and a
            // spell that was being aimed at an item in it.
            _shownAim = AimMode.None;
            if (_targeting.IsAtPack) _targeting.Cancel();
        }

        // Ends a barter session (window closed or re-opened in another mode): resets the merchant state and
        // hands control back to whoever opened us (the dialog resumes at the barter option's target line).
        private void EndBarter()
        {
            if (IsService)
            {
                _mode = Mode.Inventory;
                _npcBody = null;
                _npc = null;
                _serviceCtx = null;
                _serviceHover = null;
                return;
            }

            if (!BarterPicture) return;
            _mode = Mode.Inventory;
            _quotedPrice = -1;
            _quotedItem = null;
            _npcBody = null;
            _npc = null;
            _freeTrade = false;
            _chatter = null;
            _chatterCtx = null;
            System.Action closed = _barterClosed;
            _barterClosed = null;
            closed?.Invoke();
        }

        public void Refresh()
        {
            _isStale = false;
            Clear();
            ResetEquipSilhouettes();
            ApplyModeLayout();
            // The player's side turns between the pack and the doll wherever another side is open
            // (inven_ui.c:860-890: the pair of buttons 338 / 339 at (713,37) / (751,37)).
            bool pcDollUp = HasPcPair && _pcShowWorn;
            EnsurePcToggle();
            if (_pcDoll) _pcDoll.gameObject.SetActive(pcDollUp);
            if (_pcGrid) _pcGrid.gameObject.SetActive(!pcDollUp);
            if (pcDollUp) LayoutEquipDoll(_pc);
            else LayoutGrid(_pcGrid, _pc);
            if (HasMemberPanel)
            {
                // LEFT switches between the creature's pack and what it wears.
                EnsureMemberToggle();
                HighlightMemberToggle();
                if (_dollPanel != null) _dollPanel.SetActive(false);
                if (_targetDoll) _targetDoll.gameObject.SetActive(_memberShowWorn);
                if (_otherGrid) _otherGrid.gameObject.SetActive(!_memberShowWorn);
                if (_memberShowWorn) LayoutEquipDoll(TargetDollHolder);
                else if (_other != null) LayoutGrid(_otherGrid, _other);
            }
            else
            {
                if (_targetDoll) _targetDoll.gameObject.SetActive(false);
                if (_otherGrid) _otherGrid.gameObject.SetActive(true);
                if (_other != null) LayoutGrid(_otherGrid, _other);
            }

            if (_takeAllBtn != null) _takeAllBtn.gameObject.SetActive(_mode == Mode.Loot); // loot-only
            if (_memberBar != null) _memberBar.SetActive(HasMemberPanel);
            UpdateSummary();
            UpdateRatings();
            UpdateBarterTexts();
            UpdatePortraits();
            ApplyPlayerEquipmentArt();
        }

        // Whom the player trades with, or what is looked into (redraw_inven, inven_ui.c:2943-3075): the
        // portrait at its own size at (183,33) — or, for one who has none, the icon of its kind — and in
        // the NPC's services at half size at (141,36).
        private void UpdatePortraits()
        {
            WorldObject subject = _mode == Mode.Inventory ? null : _mode == Mode.Barter || IsService ? _npcBody : _other;
            Image shown = IsService ? _servicePortrait : _targetPortrait;
            Image hidden = IsService ? _targetPortrait : _servicePortrait;
            if (hidden) hidden.gameObject.SetActive(false);
            if (!shown) return;
            int iconArt = 0;
            Sprite picture = subject && HasWorld ? _gallery.Examine(subject, _world.FollowsPlayer(subject), out iconArt) : null;
            bool isPortrait = picture;
            if (!picture && iconArt > 0 && _sprites != null) picture = _sprites.GetInterfaceSprite(iconArt);
            shown.gameObject.SetActive(picture);
            if (!picture) return;
            shown.sprite = picture;
            // An icon is drawn as a square of its width (the engine's source rect is width by width).
            Vector2 size = isPortrait ? picture.rect.size : new Vector2(picture.rect.width, picture.rect.width);
            shown.rectTransform.sizeDelta = IsService ? (isPortrait ? new Vector2(32f, 32f) : size / 2f) : size;
        }

        // Reflect the PC's worn weapon/armour/shield on the avatar sprite (the player's GameObject carries the
        // PlayerController). Runs on every refresh so an equip/unequip/transfer updates the character at once.
        private void ApplyPlayerEquipmentArt()
        {
            if (_pc && _pc.TryGetComponent(out PlayerController hero)) hero.Body.Wear(_pc);
        }

        // Empty paperdoll slots show their cvr_*.art silhouette; SpawnEquipItem hides the ones it fills.
        private void ResetEquipSilhouettes()
        {
            if (_targetSlots != null)
                foreach (Image slot in _targetSlots)
                    if (slot != null) slot.enabled = slot.sprite != null;
            if (_pcDollSlots != null)
                foreach (Image slot in _pcDollSlots)
                    if (slot != null) slot.enabled = slot.sprite != null;
            if (_equipSlots == null) return;
            foreach (Image slot in _equipSlots)
                if (slot != null) slot.enabled = slot.sprite != null; // avoid a white box if the art didn't resolve
        }

        // Barter chrome: merchant name + purse on the left, the PC's gold on the right. Hidden outside barter.
        private void UpdateBarterTexts()
        {
            bool barter = BarterPicture;
            if (_barterInfoText != null)
            {
                _barterInfoText.gameObject.SetActive(barter);
                if (barter)
                    _barterInfoText.text = _mode == Mode.Member && _other ? _other.DisplayName : MerchantName; // the engine never prints the merchant's purse
            }
            if (_barterStatusText)
            {
                _barterStatusText.gameObject.SetActive(barter);
                if (barter) SetBarterStatus(_barterStatus);
            }
            if (_serviceText != null) _serviceText.gameObject.SetActive(IsService);
            // The five counters of the right column, in every mode (inven_ui.c:3218): the player's gold,
            // then arrows, bullets, power cells and fuel (item_ammo_quantity_get, types 0-3).
            if (_pcGoldText != null)
                _pcGoldText.text = (_localPlayer?.Character != null ? _localPlayer.Character.Gold : 0).ToString();
            if (_ammoTexts != null)
                for (int type = 0; type < _ammoTexts.Length; type++)
                    if (_ammoTexts[type]) _ammoTexts[type].text = (_pc ? Combat.Ammunition.Quantity(_pc, type) : 0).ToString();
        }

        private string _barterStatus = "";

        /// <summary>For the developer's probe: whether the trade screen is up, and on whom.</summary>
        public WorldObject BarterNpc => _mode == Mode.Barter ? _npcBody : null;

        /// <summary>For the developer's probe: the merchant's stock as the screen shows it.</summary>
        public WorldObject BarterStock => _mode == Mode.Barter ? _other : null;

        /// <summary>For the developer's probe: the merchant's quote for an item of either side, as
        /// pointing at it gives — its price (0 a refusal) and what the merchant says.</summary>
        public string BarterQuote(WorldObject item)
        {
            if (_mode != Mode.Barter || !item) return "no trade";
            Quote(item, _pc && item.ParentOid == _pc.Oid);
            return $"price={_quotedPrice} said='{_barterStatus}'";
        }

        /// <summary>For the developer's probe: an item of either side dropped across the divide.</summary>
        public bool BarterTrade(WorldObject item)
        {
            if (_mode != Mode.Barter || !item || !_pc || !_other) return false;
            bool selling = item.ParentOid == _pc.Oid;
            WorldObject from = selling ? _pc : item.ParentOid == _other.Oid ? _other : _npcBody;
            bool done = MoveAcross(item, from, selling ? _other : _pc, -1);
            Refresh();
            return done;
        }

        private void SetTradePartner(WorldObject partner)
        {
            _npcBody = partner;
            _npc = partner ? partner.EnsureCritter() as Character.NpcCharacter : null;
            _chatter = HasWorld && partner ? _world.BarterLinesFor(partner) : null;
            Character.PlayerCharacter player = _localPlayer?.Character;
            _chatterCtx = player != null && _npc != null ? new Character.DialogContextAdapter(player, _npc, null, _world) : null;
        }

        private void SetGambleArt(int art)
        {
            if (_gambleArt == art || !GambleBox || _sprites == null) return;
            _gambleArt = art;
            GambleBox.sprite = _sprites.GetInterfaceSprite(art);
        }

        private string GamblingLine(int line, int cost = 0)
        {
            string template = _chatter?.GenericLine(line, line + 99) ?? _chatterCtx?.GeneratedNpcLine(line, line + 99)?.Text;
            return NpcBarterLines.FormatPrices(DialogText.ForDisplay(template ?? ""), cost);
        }

        // sub_579840: hover speaks, release repeats the checks without rolling a second line.
        private bool OfferWager(WorldObject item, WorldObject from, bool speak)
        {
            if (!BarterPicture || !_npcBody || !HasWorld || _npc == null || !_pc || !StillHeld(item, from)
                || (from != _pc && from != _other && from != _npcBody)) return false;
            int cost = from == _pc ? 0 : _trade.WagerPrice(item, _npcBody);
            int line = Character.BarterPricing.WagerLine(_localPlayer.Character, _npc, item, cost);
            if (speak)
            {
                string preface = line == 3900 && Character.BarterPricing.NormallyNotForSale(item)
                    ? GamblingLine(3800) + " " : "";
                SetBarterStatus(preface + GamblingLine(line, cost));
            }
            return line == 3900;
        }

        // Retail 0x579C05 uses 0x09 on a win (receive for free) and 0x11 on a loss
        // (pay, leave the goods). The saved roll is spent before the quantity prompt.
        private void Gamble(WorldObject item, WorldObject from)
        {
            if (!OfferWager(item, from, false) || from == _pc) return;
            WorldObject partner = _npcBody;
            Character.SkillActionResult result = _trade.Gamble(partner, item);
            if (!result.Processed) return;
            _quotedItem = null;
            _quotedPrice = -1;
            _hovered = null;
            int size = ItemRules.StackSize(item);
            if (size == 1) Settle(1);
            else if (_hud && size > 1) _hud.AskQuantity(size, item.Icon, Settle);

            void Settle(int count)
            {
                if (count <= 0 || !IsShown || !BarterPicture || !HasWorld || !partner || partner != _npcBody
                    || !Combat.CombatStats.IsActive(partner.EnsureCritter()) || Interaction.IsAsleep(partner)
                    || !StillHeld(item, from) || count > ItemRules.StackSize(item)) return;
                long total = (long)_trade.WagerPrice(item, partner) * count;
                if (total > _localPlayer.Character.Gold)
                {
                    SetBarterStatus(GamblingLine(3500, (int)System.Math.Min(total, int.MaxValue)));
                    return;
                }

                int cost = (int)total;
                int worth = Character.BarterPricing.Worth(item) * count;
                if (result.Success)
                {
                    bool delivered = _packs.DeliverWinnings(item, _pc, count);
                    if (!partner || partner != _npcBody) return;
                    SetBarterStatus(delivered ? GamblingLine(3100) : "");
                    if (delivered) _trade.NoteDeal(partner, -worth);
                }
                else
                {
                    if (!_trade.PayWager(_npc, cost) || !partner || partner != _npcBody) return;
                    if (cost > 0 && cost >= worth) _trade.NoteDeal(partner, cost - worth);
                    SetBarterStatus(GamblingLine(3200, cost));
                }
                if (IsShown && size > 1) Refresh();
            }
        }

        private void SetBarterStatus(string text)
        {
            _barterStatus = text ?? "";
            if (_barterStatusText)
                _barterStatusText.text = FollowerTrade && TargetDollHolder && HasWorld && _barterStatus.Length == 0
                    ? _world.LoadSummary(TargetDollHolder, "\n", showSpeed: false) : _barterStatus;
            // No status label = the prefab predates barter (re-run Arcanum/UI/Create Inventory Window
            // Prefab); don't let refusals be silent meanwhile.
            else if (!string.IsNullOrEmpty(text)) Debug.Log($"[Barter] {text}");
        }

        private string MerchantName => _npcBody != null && !string.IsNullOrEmpty(_npcBody.DisplayName)
            ? _npcBody.DisplayName : "The merchant";

        // Engine sub_572640: gold piles on the merchant's side become purse gold before trading (our
        // critters keep gold as a plain counter), so coins never sit in the goods grid. Consumed piles are
        // reported to the save system so they don't rematerialize from map data (the purse gold IS saved).
        private void AbsorbGoldPiles(WorldObject holder, Character.Critter into)
        {
            if (holder == null || holder.Inventory == null || into == null) return;
            if (HasWorld) { _packs.AbsorbGold(holder, into); return; }
            for (int i = holder.Inventory.Count - 1; i >= 0; i--)
            {
                WorldObject it = holder.Inventory[i];
                if (!it || it.IsGoldPurse || it.Type != ObjectType.Gold) continue;
                into.Gold += it.GoldQuantity > 0 ? it.GoldQuantity : 1;
                holder.Inventory.RemoveAt(i);
                Destroy(it.gameObject);
            }
        }

        // The price the merchant last named (inven_ui.c dword_681440): -1 none, 0 a refusal.
        private int _quotedPrice = -1;
        private WorldObject _quotedItem;

        // A cross-side drop in barter is a live transaction (engine sub_575200 buy / sub_575360 sell): the
        // price is the one quoted for this item — asked for now if it was not — and a price of 0 is the
        // merchant's refusal. Follower trades are free.
        private bool TryTrade(WorldObject item, bool pcIsBuying)
        {
            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (item == null || pc == null || _npc == null)
            {
                Debug.LogWarning($"[Barter] Trade refused — broken state (item={(item != null)} pc={(pc != null)} npc={(_npc != null)}).");
                return false;
            }
            if (_freeTrade) return true;

            if (_quotedPrice == -1 || item != _quotedItem) Quote(item, !pcIsBuying);
            int price = _quotedPrice;
            _quotedPrice = -1;
            _quotedItem = null;
            if (price == 0 || !item) return false;

            if (pcIsBuying)
            {
                if (pc.Gold < price)
                {
                    SetBarterStatus(NotEnoughMoneyLine());
                    return false;
                }

                pc.Gold -= price;
                _npc.Gold += price;
                // sub_578EA0 (inven_ui.c:4268): what the merchant made over the item's worth.
                if (HasWorld) _trade.NoteDeal(_npcBody, price - Character.BarterPricing.Worth(item));
            }
            else
            {
                // The script behind the quote can consume or move the offered item. Pay only while this
                // sale still owns it; InventoryTransactions rechecks the same invariant before insertion.
                if ((item.ObjectFlags & 1u) != 0 || !_pc || item.ParentOid != _pc.Oid
                    || _pc.Inventory == null || !_pc.Inventory.Contains(item)) return false;
                // A merchant short of coin still takes the item, for what is left in its purse
                // (sub_575360, inven_ui.c:2370).
                price = Mathf.Min(price, _npc.Gold);
                _npc.Gold -= price;
                pc.Gold += price;
                if (HasWorld) _trade.NoteDeal(_npcBody, Character.BarterPricing.Worth(item) - price);
                // What a merchant has bought it knows (sub_578EA0, inven_ui.c:4319).
                item.ItemFlags |= 0x1; // OIF_IDENTIFIED
            }

            return true;
        }

        // sub_578330 (inven_ui.c:3791, retail 0x578330): the merchant names its price for an item, or
        // refuses it, on the status line. The price is kept for the drop that may follow.
        private void Quote(WorldObject item, bool pcOwns)
        {
            _quotedItem = item;
            _quotedPrice = 0;
            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (_freeTrade || !item || pc == null || _npc == null || !HasWorld) return;

            if (pcOwns) // offering a sale — the merchant quotes what it would pay
            {
                bool stolen = (item.ItemFlags & Character.BarterPricing.OifStolen) != 0;
                _quotedPrice = _trade.SellPrice(item, _npcBody);
                if (_quotedPrice == 0)
                {
                    SetBarterStatus(stolen
                        ? Chatter(_chatter?.WontBuyStolenMsg(), $"{MerchantName} won't buy stolen goods.")
                        : Chatter(_chatter?.WontBuyMsg(), $"{MerchantName} won't buy that."));
                    return;
                }

                // An Expert haggler is quoted for goods the NPC's script objects to — with a word on it.
                string preface = _world.RunBuyObjectScript(item, _npcBody, _pc)
                    ? "" : Chatter(_chatter?.NormallyWontBuyMsg(), "I don't usually buy such things. ");
                SetBarterStatus(preface + (_quotedPrice > _npc.Gold
                    ? Chatter(_chatter?.BuyForLessMsg(), "I'd pay %d for that, but I only have %d coins.", _quotedPrice, _npc.Gold)
                    : Chatter(_chatter?.BuyMsg(), "I'll give you %d coins for that.", _quotedPrice)));
            }
            else // eyeing the merchant's goods — it quotes its price
            {
                _quotedPrice = _trade.BuyPrice(item, _npcBody);
                if (_quotedPrice == 0)
                {
                    SetBarterStatus(Chatter(_chatter?.WontSellMsg(), $"{MerchantName} won't sell that."));
                    return;
                }

                // Only a Master haggler gets here for goods the NPC keeps or wears.
                string text = Character.BarterPricing.NormallyNotForSale(item)
                    ? Chatter(_chatter?.NormallyWontSellMsg(), "I wouldn't normally sell this. ") : "";
                text += Chatter(_chatter?.SellMsg(), "That will cost you %d coins.", _quotedPrice);
                if (Character.BarterPricing.HaggleTraining(pc) >= Character.SkillTraining.Apprentice)
                    text += $"({Character.BarterPricing.MarkupPercent(item, _quotedPrice)}%)";
                SetBarterStatus(text);
            }
        }

        // Every line of the merchant's is spoken only if it can speak (ai_can_speak, dialog.c:3214).
        private bool HasWorld => _world != null; // none in the test of a layout

        private bool CanSpeak => HasWorld && _npc != null && _world.CanNpcSpeak(_npc, false);

        private void OnItemDragStarted(DraggableItem d)
        {
            _dragged = d;
            if (d != null && d.Item != null) _events?.Items.RaiseMoved(d.Item, d.Holder, ItemMove.PickUp);
        }

        // The pointer rests on an item with nothing in hand (inven_ui.c:1400-1432, retail 0x573C80): its
        // SAP_EXAMINE script, then its description in the message window; in barter the merchant's
        // quote for it, in the NPC's services the NPC's. Off the item the lines are cleared.
        private WorldObject _hovered;

        private void OnItemHovered(DraggableItem d, bool entered)
        {
            if (d == null || _dragged) return;
            if (IsService) OnServiceHovered(d, entered);
            if (!entered)
            {
                if (_hovered == d.Item) ClearHover();
                return;
            }

            if (!d.Item || d.Item == _hovered) return;
            _hovered = d.Item;
            ShowItemDescription(d.Item);
            if (_mode == Mode.Barter && !_freeTrade && d.Item) Quote(d.Item, d.Holder == _pc);
        }

        // inven_ui.c always shows the description, unlike the world pointer's sub_551910, which lets the
        // script's run_default suppress it (ExamineUnderPointer). The rollover goes up first so a script's
        // own kept message (PRINT_LINE/FLOAT_LINE) — which persists over the rollover by design, see
        // InterfaceHud.DrawKept — is what's left showing, not immediately drawn over by it.
        private void ShowItemDescription(WorldObject item)
        {
            if (_hud) _hud.SetPanelRolloverObject(item);
            if (HasWorld) _world.ExamineItem(item);
        }

        private void ClearHover()
        {
            if (!_hovered) { _hovered = null; return; }
            _hovered = null;
            if (_hud) _hud.SetPanelRolloverObject(null);
            if (_mode != Mode.Barter) return;
            SetBarterStatus("");
            _quotedPrice = -1;
            _quotedItem = null;
        }

        /// <summary>For the developer's probe: the pointer comes to rest on an item of either side.</summary>
        public string Hover(WorldObject item, WorldObject holder)
        {
            ClearHover();
            if (!item) return "nothing";
            _hovered = item;
            ShowItemDescription(item);
            if (_mode == Mode.Barter && !_freeTrade) Quote(item, holder == _pc);
            return $"price={_quotedPrice} said='{_barterStatus}'";
        }

        // A chatter line ready for the status label: @name@ codes expanded, %d placeholders filled with
        // the prices. Falls back to plain English when the gd_npc tables aren't loaded.
        private string Chatter(string template, string fallback, params int[] prices)
        {
            if (!CanSpeak) return "";
            string s = DialogText.ForDisplay(template ?? fallback);
            return NpcBarterLines.FormatPrices(s, prices);
        }

        private void BindRating(Transform hit, int index)
        {
            if (!hit) return;
            hit.GetComponent<UiHover>().Changed += entered =>
            {
                if (entered) ShowRating(index, false);
            };
            hit.GetComponent<Button>().onClick.AddListener(() => ShowRating(index, true));
        }

        private void UpdateRatings()
        {
            if (Ratings == null || Ratings.Length != 6) return;
            if (!HasPcPair || _pcShowWorn) SetRatings(HasPcPair ? 2 : 0, _pc);
            if (!HasMemberPanel || !_memberShowWorn) return;
            for (int i = 4; i < 6; i++)
                Ratings[i].rectTransform.anchoredPosition = new Vector2(i == 4 ? 105 : 227, (BarterPicture ? 157 : 134) - 354);
            SetRatings(4, TargetDollHolder);
        }

        private void SetRatings(int index, WorldObject holder)
        {
            Character.Critter actor = holder ? holder.EnsureCritter() : null;
            if (actor == null) return;
            Combat.Weapon weapon = Combat.WeaponResolver.For(holder, Combat.Weapon.Unarmed());
            Ratings[index].text = Combat.CombatStats.TotalAttack(actor, weapon).ToString();
            Ratings[index + 1].text = Combat.CombatStats.TotalDefence(actor).ToString();
        }

        // intgame_message_window_display_attack / defense. The HUD has three rows under the title.
        private void ShowRating(int index, bool pressed)
        {
            WorldObject holder = index < 4 ? _pc : TargetDollHolder;
            if (!holder || !HasWorld || !_hud || _dragged || IsAskingQuantity) return;
            Character.Critter actor = holder.EnsureCritter();
            if (actor == null) return;
            string Line(int key) => _texts.Interface(key);
            string Resist(int type)
            {
                int value = Combat.CombatStats.Resistance(actor, type, true);
                return value == 0 ? "0" : value + "%";
            }
            string body;
            bool attack = index % 2 == 0;
            if (attack)
            {
                Combat.Weapon weapon = Combat.WeaponResolver.For(holder, Combat.Weapon.Unarmed());
                int bonus = Combat.CombatStats.DamageBonus(actor);
                string Damage(int type)
                {
                    Combat.CombatStats.WeaponDamageRange(actor, weapon, type, bonus, out int min, out int max);
                    return max == 0 ? "0" : $"{min}-{max}";
                }
                body = $"{Line(69)}: {Combat.CombatMath.ToHitEffectiveness(actor, weapon)}%<pos=145>{Line(58)}: {Damage(0)}\n"
                    + $"{Line(59)}: {Damage(4)}<pos=145>{Line(60)}: {Damage(2)}\n"
                    + $"{Line(61)}: {Damage(3)}<pos=145>{Line(62)}: {Damage(1)}";
            }
            else
            {
                body = $"{Line(70)}: {Combat.CombatStats.ArmorClass(actor, true)}<pos=145>{Line(64)}: {Resist(0)}\n"
                    + $"{Line(65)}: {Resist(4)}<pos=145>{Line(66)}: {Resist(2)}\n"
                    + $"{Line(67)}: {Resist(1)}<pos=145>{Line(68)}: {Resist(3)}";
            }
            string header = $"{Line(attack ? 57 : 63)}: {Ratings[index].text}";
            _hud.ShowInventoryRating(HudMessage.Titled(UiMessageKind.Stat, header, body, attack ? 675 : 674), pressed);
        }

        private void UpdateSummary()
        {
            if (_summaryText == null) return;
            _summaryText.text = HasWorld ? _world.LoadSummary(_pc, "\n") : "";
            if (_pcDollSummary) _pcDollSummary.text = _summaryText.text;
        }

        // The items of a pack at their cells (redraw_inven, inven_ui.c:3336 and :3596). Worn things are
        // on a doll and hotkey items on the bar; what is switched off or marked not to be shown is left
        // out. Every item has a cell: the pack is the engine's, and nothing is placed here.
        private void LayoutGrid(InventoryGridView grid, WorldObject holder)
        {
            if (grid == null || holder == null || holder.Inventory == null) return;
            if (HasWorld)
            {
                // Money is an object of the pack, on a cell like anything else (inven_ui.c:3336, :3603).
                _packs.ShowMoney(holder);
                _rules.EnsureCells(holder);
            }

            bool pockets = _mode == Mode.Steal && holder == _other;
            int rows = InventorySpace.RowsOf(holder);
            foreach (WorldObject item in holder.Inventory)
            {
                if (!item || !InventorySpace.IsCell(item.InvLocation, rows)) continue;
                if (pockets ? !ItemRules.IsShownToThief(item) : !ItemRules.IsShownInPack(item)) continue;
                Vector2Int fp = Footprint(item);
                Vector2Int cell = CellOf(item.InvLocation);
                if (grid.Shows(cell.y, fp.y)) SpawnItemAt(grid, item, holder, cell, fp);
            }

            // The player's worn things are on the doll of the plain inventory and of the NPC's services.
            if (holder == _pc && !HasPcPair) LayoutEquipDoll(_pc);
        }

        private void SpawnItemAt(InventoryGridView grid, WorldObject item, WorldObject holder, Vector2Int cell, Vector2Int fp)
        {
            if (_itemTemplate == null) return;
            DraggableItem d = Instantiate(_itemTemplate, grid.Rect);
            d.gameObject.SetActive(true);

            Vector2 iconSize = item.Icon != null
                ? new Vector2(item.Icon.rect.width, item.Icon.rect.height)
                : new Vector2(fp.x * InventoryGridView.CellSize, fp.y * InventoryGridView.CellSize);
            grid.Place((RectTransform)d.transform, cell.x, cell.y, fp.x, fp.y, iconSize);

            Image img = d.GetComponent<Image>();
            if (img != null) { img.sprite = item.Icon; img.enabled = item.Icon != null; }

            ShowBroken(img, item);

            d.Configure(item, holder, fp, _dragLayer, OnItemDropped, OnItemDragStarted, OnItemUsed, grid);
            d.Hovered = OnItemHovered;
            d.CanDrag = _mode != Mode.Inspect;
            ConfigureForService(d);
            ConfigureForAim(d);
            _spawned.Add(d.gameObject);
        }

        // The secondary button on an item (inven_ui.c:2046, retail 0x5742A4): in the plain inventory, an
        // item that is usable, not worn and not a thing to wear is used on the player itself —
        // item_use_on_obj(pc, item, pc). Nothing else: an item that is not usable is not thrown by it.
        private void OnItemUsed(DraggableItem d)
        {
            _itemUsedFrame = Time.frameCount;
            if (_mode == Mode.Inspect || IsService || d == null || d.Item == null) return;
            // Even the quick theft path checks the receiving pack before starting a roll.
            if (_mode == Mode.Steal || _mode == Mode.Loot || _mode == Mode.Barter || _mode == Mode.Member) { SendAcross(d); return; }
            if (_mode != Mode.Inventory || _pc == null || d.Holder != _pc || !HasWorld) return;
            WorldObject item = d.Item;
            if (EquipmentSlots.IsWornLoc(item.InvLocation) || EquipmentSlots.NaturalSlot(item) >= 0) return;
            if (!ItemRules.IsUsable(item)) return;
            UseOwnItem(item, onSelf: true);
        }

        // The dispatcher has had the item: it may have gone into a mode that needs the world (an item or
        // a spell waiting for its target closes the inventory), or changed what the window shows.
        private void UseOwnItem(WorldObject item, bool onSelf)
        {
            _world.UseOwnItem(item, onSelf);
            if (!IsShown) return;
            // A spell that is cast at a carried item is aimed here, in the window (item_ui.c:96).
            if (_targeting.IsOn && !_targeting.IsAtPack) Close();
            else Refresh();
        }

        private bool OverUseBox(Vector2 screenPoint, Camera cam) => OverBox(UseBox, screenPoint, cam);

        private static bool OverBox(Image box, Vector2 screenPoint, Camera cam)
            => box && box.gameObject.activeInHierarchy
               && RectTransformUtility.RectangleContainsScreenPoint(box.rectTransform, screenPoint, cam);

        // The drop box (inven_ui.c:1438): art 224 at rest; while an item is dragged over it, 225 when it
        // can be put down and 348 when it comes from the other side in loot, steal or a priced barter.
        private const int DropBoxIdleArt = 224, DropBoxAllowedArt = 225, DropBoxRefusedArt = 348;
        private int _dropBoxArt = DropBoxIdleArt;

        private bool CanDropFromBox(DraggableItem d)
        {
            if (!d.Item || IsService || _mode == Mode.Inspect) return false;
            if (d.Holder == _pc) return true;
            return _mode == Mode.Member || (_mode == Mode.Barter && _freeTrade);
        }

        // The drop box takes a stack by the count too (sub_5788C0 with the drop flag).
        private bool DropAtFeet(WorldObject item)
        {
            int size = ItemRules.StackSize(item);
            if (IsStack(item) && size != 1)
            {
                WorldObject from = item.ParentOid == _pc.Oid ? _pc : TargetDollHolder;
                if (_hud) _hud.AskQuantity(size, item.Icon, count =>
                {
                    if (!IsShown) return;
                    if (count > 0 && StillHeld(item, from) && HasWorld) _packs.DropQuantityAtFeet(item, count);
                    Refresh();
                });
                return false;
            }
            return _packs.DropAtFeet(item);
        }

        /// <summary>For the developer's probe: an item dropped on the drop box.</summary>
        public bool DropFromBox(WorldObject item, WorldObject holder)
        {
            if (!item || !HasWorld || !DropBox || IsService || _mode == Mode.Inspect) return false;
            if (holder != _pc && _mode != Mode.Member && !(_mode == Mode.Barter && _freeTrade)) return false;
            bool dropped = DropAtFeet(item);
            Refresh();
            return dropped;
        }

        // inven_ui.c:1503: the item must be marked as usable from the box, and be the player's own — not
        // one dragged across from a merchant, a chest or a companion.
        private bool CanUseFromBox(DraggableItem d)
            => d.Item && HasWorld && _pc != null && d.Holder == _pc && !IsService && _mode != Mode.Inspect
               && (d.Item.ItemFlags & OifCanUseBox) != 0;

        // inven_ui.c:1640 / :1883: a throwable goes to throw targeting (plain inventory only); anything
        // else to item_use_on_obj — with no target, so that an item that needs one is aimed and the
        // window closes, or, with Shift, with the player as the target.
        private void UseFromBox(WorldObject item)
        {
            bool shift = _input.KeyHeld(KeyCode.LeftShift) || _input.KeyHeld(KeyCode.RightShift);
            if ((item.ItemFlags & OifUseIsThrow) != 0 && _mode == Mode.Inventory)
            {
                if (_world.BeginThrowTargeting(item)) Close();
                else Refresh();
            }
            else UseOwnItem(item, shift);
        }

        // The use box shows what a drop on it would do while something is dragged over it.
        private void LateUpdate()
        {
            if (!IsShown) return;
            // inven_ui.c:2214: the barter is over when the merchant falls asleep or is not active — dead,
            // gone, unconscious, stunned, paralysed, turned to stone — unless an item is in hand.
            if (BarterPicture && !_dragged && !IsAskingQuantity && HasWorld
                && (!TargetDollHolder || Interaction.IsAsleep(TargetDollHolder) || !Combat.CombatStats.IsActive(TargetDollHolder.EnsureCritter())))
            {
                Close();
                return;
            }

            // inven_ui_notify_object_destroyed (inven_ui.c:1153): the window does not outlive what it
            // was opened on.
            if (_mode != Mode.Inventory && !IsService && (!_other || (_other.ObjectFlags & 1u) != 0))
            {
                Close();
                return;
            }

            if (_isStale && !_dragged)
            {
                _isStale = false;
                Refresh();
            }

            FollowAim();
            if (!IsShown) return;
            if (GambleBox && BarterPicture)
            {
                bool over = _dragged && OverBox(GambleBox, _input.PointerPosition, null);
                if (!over) SetGambleArt(GambleIdle);
                else if (_gambleArt == GambleIdle)
                    SetGambleArt(OfferWager(_dragged.Item, _dragged.Holder, true) ? GambleAllowed : GambleRefused);
            }
            if (!UseBox) return;
            bool shown = !IsService && _mode != Mode.Inspect;
            if (UseBox.gameObject.activeSelf != shown) UseBox.gameObject.SetActive(shown);
            int art = UseBoxIdleArt;
            if (shown && _dragged && OverUseBox(_input.PointerPosition, null))
                art = CanUseFromBox(_dragged) ? UseBoxUsableArt : UseBoxRefusedArt;
            if (art != _useBoxArt && _sprites != null)
            {
                Sprite sprite = _sprites.GetInterfaceSprite(art);
                if (sprite)
                {
                    _useBoxArt = art;
                    UseBox.sprite = sprite;
                }
            }

            if (!DropBox) return;
            if (DropBox.gameObject.activeSelf != shown) DropBox.gameObject.SetActive(shown);
            int dropArt = DropBoxIdleArt;
            if (shown && _dragged && OverBox(DropBox, _input.PointerPosition, null))
                dropArt = CanDropFromBox(_dragged) ? DropBoxAllowedArt : DropBoxRefusedArt;
            if (dropArt == _dropBoxArt || _sprites == null) return;
            Sprite dropSprite = _sprites.GetInterfaceSprite(dropArt);
            if (!dropSprite) return;
            _dropBoxArt = dropArt;
            DropBox.sprite = dropSprite;
        }

        // The secondary button on an item with another side open (inven_ui.c:2063, retail 0x5742DE): the
        // item goes across — taken, given, bought or sold — by the same road as a drag. The insert test
        // comes first, and a refusal is told to the one who holds the item.
        private void SendAcross(DraggableItem d) => SendAcross(d.Item, d.Holder);

        /// <summary>An item of either side sent to the other, as the secondary button on it does. False
        /// when it stayed where it was.</summary>
        public bool SendAcross(WorldObject item, WorldObject from)
        {
            if (!HasWorld || !_pc || !_other || !item || !from) return false;
            if (_mode != Mode.Loot && _mode != Mode.Barter && _mode != Mode.Member && _mode != Mode.Steal) return false;
            WorldObject to = from == _pc ? _other : _pc;
            ItemRefusal reason = _rules.CheckInsert(item, to, out int location);
            if (reason != ItemRefusal.None)
            {
                _packs.ItemError(from, reason);
                return false;
            }

            if (_mode == Mode.Steal) return AttemptTheft(item);
            _events?.Items.RaiseMoved(item, from, ItemMove.PickUp);
            bool moved = MoveAcross(item, from, to, location);
            if (moved && item) _events?.Items.RaiseMoved(item, to, ItemMove.Drop);
            Refresh();
            return moved;
        }

        private static bool StillHeld(WorldObject item, WorldObject from)
            => item && from && (item.ObjectFlags & 1u) == 0 && item.ParentOid == from.Oid && from.Inventory?.Contains(item) == true;

        private static bool IsStack(WorldObject item)
            => item && (item.Type == ObjectType.Gold || item.Type == ObjectType.Ammo);

        // An item goes to the other side (sub_5788C0, inven_ui.c:3987, retail 0x578AC2). Gold and
        // ammunition go by the count: "how many" is asked — unless the stack is of one, or it is looted
        // to the player, which takes the lot — and in a priced barter each piece costs the price quoted.
        // Returns whether the item has moved already; a count that is being asked has moved nothing yet.
        private bool MoveAcross(WorldObject item, WorldObject from, WorldObject to, int location)
        {
            if (!StillHeld(item, from) || (from != _pc && from != _other && from != TargetDollHolder)) return false;
            if (PricedTrade && from != _pc && to != _pc) return false;
            int size = ItemRules.StackSize(item);
            if (!HasWorld || !IsStack(item) || size == 1 || (_mode == Mode.Loot && to == _pc))
                return TransferItem(item, from, to, location, _mode == Mode.Barter ? () => TryTrade(item, to == _pc) : null);

            int unit = 0;
            if (_mode == Mode.Barter && !_freeTrade)
            {
                if (_quotedPrice == -1 || item != _quotedItem) Quote(item, from == _pc);
                unit = _quotedPrice;
                _quotedPrice = -1;
                _quotedItem = null;
                if (unit <= 0 || !StillHeld(item, from)) return false;
                if (to == _pc && _localPlayer.Character.Gold < unit)
                {
                    SetBarterStatus(NotEnoughMoneyLine());
                    return false;
                }
                if (from == _pc) unit = Mathf.Min(unit, _npc.Gold);
            }

            WorldObject merchant = _npcBody;
            Mode mode = _mode;
            if (_hud) _hud.AskQuantity(size, item.Icon, count =>
            {
                if (mode == _mode && merchant == _npcBody && (to == _pc || to == _other)
                    && (from == _pc || from == _other || from == TargetDollHolder) && StillHeld(item, from))
                    SplitAcross(item, to, count, unit);
            });
            return false;
        }

        // sub_578B80 (inven_ui.c:4130): the count has been given. Nothing for none; in a priced barter
        // the count times the price changes hands with the goods, and without the coin for it — the
        // player's or the merchant's — nothing moves.
        private void SplitAcross(WorldObject item, WorldObject to, int count, int unit)
        {
            if (count <= 0 || !item || !HasWorld || !IsShown || !to) return;
            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            bool buying = to == _pc;
            if (count > ItemRules.StackSize(item) || (long)unit * count > int.MaxValue) return;
            int total = unit * count;
            if (PricedTrade)
            {
                if (pc == null || _npc == null || !_npcBody || !Combat.CombatStats.IsActive(_npcBody.EnsureCritter())
                    || Interaction.IsAsleep(_npcBody)) return;
                if (buying && pc.Gold < total)
                {
                    SetBarterStatus(NotEnoughMoneyLine());
                    return;
                }

                if (!buying && _npc.Gold < total) return;
            }

            int proto = item.PrototypeNumber;
            int worth = Character.BarterPricing.Worth(item) * count;
            if (_packs.TransferQuantity(item, to, count) && PricedTrade)
            {
                pc.Gold += buying ? -total : total;
                _npc.Gold += buying ? total : -total;
                if (!buying && to.Inventory != null)
                {
                    WorldObject sold = to.Inventory.Find(o => o && o.PrototypeNumber == proto);
                    if (sold) sold.ItemFlags |= 1;
                }
                _trade.NoteDeal(_npcBody, buying ? total - worth : worth - total);
            }

            Refresh();
        }

        // dialog_copy_npc_not_enough_money_msg (dialog.c:712): the NPC's class line 2000.
        private string NotEnoughMoneyLine()
            => CanSpeak ? DialogText.ForDisplay(_chatterCtx?.GeneratedNpcClassLine(2000)?.Text ?? "") : "";

        /// <summary>For the developer's probe: whether "how many" is being asked.</summary>
        internal bool QuantityOwnsInput => _hud && _hud.Quantity && _hud.Quantity.OwnsInput;
        public bool IsAskingQuantity => _hud && _hud.Quantity && _hud.Quantity.IsOpen;

        /// <summary>For the developer's probe: answers "how many" with a count, or with Cancel for −1.</summary>
        public void AnswerQuantity(int count)
        {
            if (!IsAskingQuantity) return;
            if (count < 0) _hud.Quantity.Cancel();
            else
            {
                _hud.Quantity.Set(count);
                _hud.Quantity.Confirm();
            }
        }

        /// <summary>For the developer's probe: the picture of the other side, and how many of the
        /// player's worn weapons and armour have the art made for a doll.</summary>
        public string DescribeArt()
        {
            Image portrait = IsService ? _servicePortrait : _targetPortrait;
            string picture = portrait && portrait.gameObject.activeInHierarchy && portrait.sprite
                ? $"{portrait.rectTransform.sizeDelta.x:0}x{portrait.rectTransform.sizeDelta.y:0}" : "none";
            int worn = 0, withDollArt = 0;
            if (_pc && _pc.Inventory != null)
                foreach (WorldObject item in _pc.Inventory)
                {
                    if (!item || !EquipmentSlots.IsWornLoc(item.InvLocation)) continue;
                    if (item.Type != ObjectType.Weapon && item.Type != ObjectType.Armor) continue;
                    worn++;
                    if (HasWorld && _pictures.OnFigure(item) && item.DollIcon) withDollArt++;
                }

            return $"portrait={picture} wornarms={worn} dollart={withDollArt} msr={TooHeavyMark()}";
        }

        /// <summary>For the developer's probe: what the window is open on, and as what.</summary>
        public string DescribeMode() => $"{_mode}{(_other ? " on " + _other.DisplayName : "")}";

        /// <summary>For the developer's probe: the other side, or null.</summary>
        public WorldObject OtherSide => IsShown ? _other : null;

        /// <summary>The Take All button.</summary>
        public void TakeEverything() => TakeAll();

        /// <summary>The arrange button.</summary>
        public void PressArrange() => Arrange();

        /// <summary>An item of the player's let go over the world, from the plain inventory: it is taken
        /// in hand to be thrown and the window closes. False when it stayed in the pack.</summary>
        public bool ReleaseOverWorld(WorldObject item)
        {
            if (_mode != Mode.Inventory || !HasWorld || !item) return false;
            int size = ItemRules.StackSize(item);
            if (size <= 0 || !StillHeld(item, _pc)) return false;
            if (size > 1)
            {
                if (_hud) _hud.AskQuantity(size, item.Icon, count =>
                {
                    if (count > 0 && IsShown && _mode == Mode.Inventory && StillHeld(item, _pc)
                        && HasWorld && _world.BeginThrowTargeting(item, count)) Close();
                });
                return false;
            }
            if (!_world.BeginThrowTargeting(item, 1)) return false;
            Close();
            return true;
        }

        /// <summary>The player's pair of buttons: the doll over the pack, or the pack.</summary>
        public void ShowPlayerDoll(bool worn)
        {
            if (HasPcPair) SetPcView(worn);
        }

        /// <summary>For the developer's probe: whether the player's doll is up over the pack.</summary>
        public bool IsPlayerDollUp => HasPcPair && _pcShowWorn;

        // The pair of buttons that turns the left half between the creature's pack and what it wears
        // (inven_ui.c:891-923): art 338 the doll, 339 the pack, at (8,123) / (46,123) in the barter
        // picture and (23,108) / (74,108) in the loot one.
        private const int DollButtonArt = 338, PackButtonArt = 339;

        private void EnsureMemberToggle()
        {
            if (_memberBar == null)
            {
                _memberBar = new GameObject("TargetToggle", typeof(RectTransform));
                var bar = (RectTransform)_memberBar.transform;
                bar.SetParent(transform, false);   // window root, so it stays up when the LEFT half swaps
                bar.SetAsLastSibling();
                TopLeft(bar, 0f, 0f, 358f, 400f);
                _memberWornBtn = MakeToggleButton("Doll", bar, DollButtonArt, () => SetMemberView(true));
                _memberInvBtn = MakeToggleButton("Pack", bar, PackButtonArt, () => SetMemberView(false));
            }

            bool barter = BarterPicture;
            TopLeft((RectTransform)_memberWornBtn.transform, barter ? 8f : 23f, barter ? 123f : 108f, 28f, 27f);
            TopLeft((RectTransform)_memberInvBtn.transform, barter ? 46f : 74f, barter ? 123f : 108f, 28f, 27f);
        }

        private void SetMemberView(bool worn)
        {
            _memberShowWorn = worn;
            Refresh();
        }

        private void HighlightMemberToggle()
        {
            Color on = Color.white, off = new Color(0.6f, 0.6f, 0.6f);
            if (_memberInvBtn != null) _memberInvBtn.image.color = _memberShowWorn ? off : on;
            if (_memberWornBtn != null) _memberWornBtn.image.color = _memberShowWorn ? on : off;
        }

        private Button MakeToggleButton(string label, RectTransform parent, int art, System.Action onClick)
        {
            var go = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = _sprites != null ? _sprites.GetInterfaceSprite(art) : null;
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick());
            return button;
        }

        // Top-left anchored placement (matches the builder's Place convention: x right, y down from the panel top).
        private static void TopLeft(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        // Drop resolution: find the grid under the cursor and place there if the footprint fits (transfer
        // holders if it's the other panel). Either way Refresh rebuilds — an invalid drop snaps back.
        private void OnItemDropped(DraggableItem d, PointerEventData e)
        {
            _dragged = null;
            if (LensClose && OverBox(LensClose.image, e.position, e.pressEventCamera))
            {
                if (_mode != Mode.Inventory) Close();
                else if (!d || d.Holder != _pc || !ReleaseOverWorld(d.Item)) Refresh();
                return;
            }
            if (_mode == Mode.Inspect) { Refresh(); return; }
            if (!d || !StillHeld(d.Item, d.Holder)) { Refresh(); return; }
            _events?.Items.RaiseMoved(d.Item, d.Holder, ItemMove.Drop);
            Camera cam = e.pressEventCamera;

            if (BarterPicture && OverBox(GambleBox, e.position, cam))
            {
                SetGambleArt(GambleIdle);
                Gamble(d.Item, d.Holder);
                if (IsShown) Refresh();
                return;
            }

            // Dropped on the use box → used (inven_ui.c:1640); an item that cannot be goes back.
            if (OverUseBox(e.position, cam))
            {
                if (d != null && CanUseFromBox(d)) UseFromBox(d.Item);
                else Refresh();
                return;
            }

            // Dropped on the drop box (inven_ui.c:1858): the player's own item — in a companion's window
            // the companion's too — is put down where its holder stands; anyone else's goes back.
            if (OverBox(DropBox, e.position, cam))
            {
                if (d != null && CanDropFromBox(d) && HasWorld) DropAtFeet(d.Item);
                Refresh();
                return;
            }

            // Dropped on a paperdoll slot → equip it there if the item type fits (else it snaps back).
            int slot = SlotAt(e.position, cam, out WorldObject slotOwner);
            if (slot >= 0 && _mode == Mode.Steal && (slotOwner != _pc || d.Holder != _pc))
            {
                // Both dolls use the same cross-holder rule (inven_ui.c:1924-1992).
                // An empty compatible slot requests theft into the pack, never a direct equip.
                if (d.Holder == slotOwner || !slotOwner || !HasWorld) { Refresh(); return; }
                ItemRefusal reason = _rules.CheckWield(slotOwner, d.Item, slot);
                if (reason != ItemRefusal.None) _packs.ItemError(slotOwner, reason);
                else if (!EquipmentSlots.WornItem(slotOwner, slot) && AttemptTheft(d.Item)) return;
                Refresh();
                return;
            }

            if (slot >= 0) { TryEquip(d, slot, slotOwner); Refresh(); return; }

            // Only a visible pack is a grid hit. A portrait, margin or hidden grid never trades.
            InventoryGridView target =
                _pcGrid && _pcGrid.isActiveAndEnabled && _pcGrid.Contains(e.position, cam) ? _pcGrid :
                _other && _otherGrid && _otherGrid.isActiveAndEnabled && _otherGrid.Contains(e.position, cam) ? _otherGrid : null;

            if (target != null)
            {
                WorldObject newHolder = target == _pcGrid ? _pc : _other;
                if (PricedTrade && newHolder != _pc && d.Holder != _pc) { Refresh(); return; }
                bool crossHolder = d.Holder != newHolder && d.Holder != null
                    && d.Holder.Inventory != null && newHolder != null;
                if (crossHolder && _mode == Mode.Steal)
                {
                    if (!AttemptTheft(d.Item)) Refresh();
                    return;
                }

                // The cell under the pointer (sub_575CB0); off the pack's cells it is "anywhere".
                Vector2Int cell = target.CellAt(e.position, cam) - d.GrabCell;
                int location = cell.x >= 0 && cell.x < Columns && cell.y >= 0 && cell.y < InventorySpace.RowsOf(newHolder)
                    ? cell.x + Columns * cell.y : -1;
                // Across: the cell asked for when the item fits there, else the first free block, else
                // "no room" (item_transfer, item.c:660). Within one pack the cell is exact: an occupied
                // one sends the item back.
                if (crossHolder) MoveAcross(d.Item, d.Holder, newHolder, location);
                else if (location >= 0 && HasWorld)
                {
                    if ((d.Item.ItemFlags & 0x20) != 0) _packs.ItemError(newHolder, ItemRefusal.NotDroppable);
                    else _packs.SetLocation(d.Item, newHolder, location);
                }
            }
            // Released over the world from the plain inventory — ours for the engine's lens, which shows
            // the world in a window that covers it (inven_ui.c:1800, :4221): the item is taken in hand,
            // the window closes, and the next click in the world throws the selected quantity.
            else if (d.Holder == _pc && !e.pointerCurrentRaycast.gameObject && ReleaseOverWorld(d.Item)) return;
            Refresh();
        }

        // Move an item between holders, reparenting its GameObject so sector streaming can't destroy an
        // item the player now owns (the same trick PickUpItem uses when lifting items off the ground).
        private bool TransferItem(WorldObject item, WorldObject from, WorldObject to, int invLocation,
            System.Func<bool> approve = null)
        {
            if (HasWorld) return _packs.Transfer(item, to, invLocation, approve);
            if (approve != null && !approve()) return false;
            from.Inventory.Remove(item);
            to.EnsureInventory().Add(item);
            item.transform.SetParent(to.transform, false);
            item.ParentOid = to.Oid;
            item.InvLocation = invLocation;
            return true;
        }

        // Take All (sub_579770, inven_ui.c:4365, retail 0x579770): the other side's list in its order,
        // worn things too, without what is switched off or not shown; each item that passes the insert
        // test goes to the cell found for it, and one that does not is left where it is, and nothing is
        // said.
        private void TakeAll()
        {
            if (_other == null || _pc == null || _other.Inventory == null || _mode != Mode.Loot) return;
            foreach (WorldObject item in new List<WorldObject>(_other.Inventory))
            {
                if (!item || !ItemRules.IsShownInPack(item)) continue;
                if (!HasWorld) { TransferItem(item, _other, _pc, -1); continue; }
                if (_rules.CheckInsert(item, _pc, out int location) != ItemRefusal.None) continue;
                TransferItem(item, _other, _pc, location);
            }

            Refresh();
        }

        private static Vector2Int CellOf(int loc) => loc < 0 ? new Vector2Int(-1, -1) : new Vector2Int(loc % Columns, loc / Columns);

        private Vector2Int Footprint(WorldObject item)
        {
            if (HasWorld) return _rules.SizeOf(item);
            if (item == null || item.Icon == null) return Vector2Int.one;
            int w = Mathf.Max(1, Mathf.CeilToInt(item.Icon.rect.width / InventoryGridView.CellSize));
            int h = Mathf.Max(1, Mathf.CeilToInt(item.Icon.rect.height / InventoryGridView.CellSize));
            return new Vector2Int(w, h);
        }


        // Lay a holder's worn items into the paperdoll slots (the companion's "Worn Items" view / the PC's doll).
        private void LayoutEquipDoll(WorldObject holder)
        {
            if (holder?.Inventory == null) return;
            bool pockets = _mode == Mode.Steal && holder == _other;
            foreach (WorldObject item in holder.Inventory)
            {
                if (pockets ? !ItemRules.IsShownToThief(item) : !ItemRules.IsShownInPack(item)) continue;
                if (EquipmentSlots.IsWornLoc(item.InvLocation)) SpawnEquipItem(item, holder);
            }
        }

        // A worn item renders as a draggable icon centred on its paperdoll slot, so it can be dragged off
        // (to the grid = unequip) or onto another slot. The slot Image itself is just a position anchor.
        private void SpawnEquipItem(WorldObject item, WorldObject holder)
        {
            int idx = EquipmentSlots.IndexOf(item.InvLocation);
            Image[] slots = holder != _pc ? _targetSlots : HasPcPair ? _pcDollSlots : _equipSlots;
            if (_itemTemplate == null || slots == null || idx < 0 || idx >= slots.Length) return;
            Image slot = slots[idx];
            if (slot == null) return;
            slot.enabled = false; // hide the empty-slot silhouette behind the worn item
            var slotRt = (RectTransform)slot.transform;

            DraggableItem d = Instantiate(_itemTemplate, slotRt);
            d.gameObject.SetActive(true);
            var rt = (RectTransform)d.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            // The art made for the doll, at its own size and centred in the slot; on the other side's
            // small doll at two thirds of it (redraw_inven, inven_ui.c:3378-3403, :3635-3656).
            Sprite worn = HasWorld ? _pictures.OnFigure(item) : item.Icon;
            float scale = slots == _targetSlots ? 2f / 3f : 1f;
            rt.sizeDelta = worn ? worn.rect.size * scale : slotRt.rect.size;

            Image img = d.GetComponent<Image>();
            if (img != null) { img.sprite = worn; img.enabled = worn; }
            if (idx == EquipmentSlots.Weapon) MarkTooHeavy(slotRt, item, holder);

            ShowBroken(img, item);

            d.Configure(item, holder, Footprint(item), _dragLayer, OnItemDropped, OnItemDragStarted, OnItemUsed);
            d.Hovered = OnItemHovered;
            ConfigureForService(d);
            ConfigureForAim(d);
            _spawned.Add(d.gameObject);
        }

        // A weapon that asks more strength than its wearer has (redraw_inven, inven_ui.c:3366, :3405,
        // :3623): the slot is backed in dark red and "MSR: N" — inven_ui.mes 8 and the strength asked —
        // is written along its foot.
        private const int MinStrengthLine = 8;
        private static readonly Color TooHeavyTint = new Color(64f / 255f, 0f, 0f, 1f);

        private void MarkTooHeavy(RectTransform slot, WorldObject weapon, WorldObject holder)
        {
            Character.Critter wearer = holder ? holder.EnsureCritter() : null;
            if (wearer == null) return;
            int asked = Combat.WeaponResolver.MinStrength(weapon, holder);
            if (wearer.Stats.Effective(Character.Stat.Strength) >= asked) return;

            var backing = new GameObject("TooHeavy", typeof(RectTransform), typeof(Image));
            var backRt = (RectTransform)backing.transform;
            backRt.SetParent(slot, false);
            backRt.SetAsFirstSibling(); // under the weapon's picture
            backRt.anchorMin = Vector2.zero;
            backRt.anchorMax = Vector2.one;
            backRt.offsetMin = backRt.offsetMax = Vector2.zero;
            var tint = backing.GetComponent<Image>();
            tint.color = TooHeavyTint;
            tint.raycastTarget = false;
            _spawned.Add(backing);

            var label = new GameObject("MinStrength", typeof(RectTransform));
            var labelRt = (RectTransform)label.transform;
            labelRt.SetParent(slot, false);
            labelRt.anchorMin = new Vector2(0f, 0f);
            labelRt.anchorMax = new Vector2(1f, 0f);
            labelRt.pivot = new Vector2(0.5f, 0f);
            labelRt.anchoredPosition = Vector2.zero;
            labelRt.sizeDelta = new Vector2(0f, 14f);
            var text = label.AddComponent<TextMeshProUGUI>();
            text.text = $"{_texts.Inventory(MinStrengthLine)}: {asked}";
            text.fontSize = 11f;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.raycastTarget = false;
            _spawned.Add(label);
        }

        /// <summary>For the developer's probe: the strength the player's worn weapon asks, or 0 when it
        /// is not marked as too heavy.</summary>
        public int TooHeavyMark()
        {
            WorldObject weapon = _pc ? EquipmentSlots.WornItem(_pc, EquipmentSlots.Weapon) : null;
            Character.Critter wearer = _pc ? _pc.EnsureCritter() : null;
            if (!weapon || wearer == null) return 0;
            int asked = Combat.WeaponResolver.MinStrength(weapon, _pc);
            return wearer.Stats.Effective(Character.Stat.Strength) < asked ? asked : 0;
        }

        // NPC identify/repair: items stay where they are (inven_ui.c ignores the button-down entirely);
        // hover quotes, click buys.
        private void ConfigureForService(DraggableItem d)
        {
            if (!IsService) return;
            d.CanDrag = false;
            d.Clicked = OnServiceClicked;
        }

        /// <summary>The click on an item of the window while Repair is aimed. False when the window shows
        /// no such item or nothing is aimed. The aim ends, and the window closes with it.</summary>
        public bool PickForRepair(WorldObject item)
        {
            if (!item || !HasWorld || _shownAim != AimMode.Repair || _targeting.Mode != AimMode.Repair) return false;
            bool shown = false;
            for (int i = 0; i < _spawned.Count && !shown; i++)
                shown = _spawned[i] && _spawned[i].TryGetComponent(out DraggableItem d) && d.Item == item;
            if (!shown) return false;
            _world.ApplyRepairTo(item);
            return true;
        }

        // A broken item is drawn through a red palette (inven_ui.c:3453, :3691).
        private static void ShowBroken(Image image, WorldObject item)
        {
            if (image) image.color = ObjectBreakage.IsItemArtDestroyed(item.ArtId) ? BrokenItemTint : Color.white;
        }

        // The paperdoll slot under the cursor, or -1. Manual hit-test (slot Images don't block raycasts).
        // The worn slot under a point, and whose doll it is on: the player's in the plain inventory,
        // the other side's small one, or the player's over the pack. Slots take drops only while their
        // doll is on screen.
        private int SlotAt(Vector2 screen, Camera cam, out WorldObject owner)
        {
            owner = null;
            (Image[] slots, GameObject doll, WorldObject holder)[] dolls =
            {
                (_equipSlots, _dollPanel, _pc),
                (_targetSlots, _targetDoll ? _targetDoll.gameObject : null, TargetDollHolder),
                (_pcDollSlots, _pcDoll ? _pcDoll.gameObject : null, _pc),
            };
            foreach ((Image[] slots, GameObject doll, WorldObject holder) in dolls)
            {
                if (slots == null || !doll || !doll.activeInHierarchy) continue;
                for (int i = 0; i < slots.Length; i++)
                {
                    Image s = slots[i];
                    if (s == null || !RectTransformUtility.RectangleContainsScreenPoint((RectTransform)s.transform, screen, cam)) continue;
                    owner = holder;
                    return i;
                }
            }

            return -1;
        }

        // Equip the dropped item into a slot: only if its type fits (engine item_location_get), bringing it
        // onto the PC if it came from a container/NPC, and bumping whatever was worn there back to the grid.
        private void TryEquip(DraggableItem d, int slotIndex, WorldObject owner)
        {
            if (!owner || d == null || !d.Item || !HasWorld) return;
            bool fromOtherSide = d.Holder != owner && d.Holder?.Inventory != null;
            // A merchant's doll takes nothing of its own stock (inven_ui.c:1924, retail 0x574B76).
            if (_mode == Mode.Barter && !_freeTrade && d.Holder != _pc && owner != _pc) return;
            // sub_464D20: the slot's own test; the reason is told on the player's doll only.
            ItemRefusal reason = _rules.CheckWield(owner, d.Item, slotIndex);
            if (reason != ItemRefusal.None)
            {
                _packs.ItemError(owner, reason);
                return;
            }

            WorldObject worn = EquipmentSlots.WornItem(owner, slotIndex);
            if (worn && worn != d.Item)
            {
                // An occupied slot changes its item on the player's doll only, and in barter not for an
                // item of the other side (inven_ui.c:1936-1975).
                if (owner != _pc) return;
                if (BarterPicture && fromOtherSide) return;
            }

            int location = EquipmentSlots.LocOf(slotIndex);
            if (fromOtherSide)
                TransferItem(d.Item, d.Holder, owner, location,
                    _mode == Mode.Barter ? () => TryTrade(d.Item, pcIsBuying: owner == _pc) : null);
            else _packs.SetLocation(d.Item, owner, location);
        }

        private void Clear()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) Destroy(_spawned[i]);
            _spawned.Clear();
        }

        private static void SizeButton(Button b)
        {
            if (b == null) return;
            Image img = b.GetComponent<Image>();
            if (img != null && img.sprite != null) img.SetNativeSize();
        }
    }
}
