using System;
using System.Collections;
using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.UI;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What making a character needs of the world: a body to work on, and things for it.</summary>
    public interface ICreationWorld
    {
        /// <summary>Throws the character that is being made away, with all it holds, and makes a new one.</summary>
        void MakeNewPlayer();

        /// <summary>The title comes back in place of the game.</summary>
        void LeaveForTitle();

        /// <summary>Raises the attributes and skills by a scheme of <c>mes/gamelevel.mes</c>, up to the character's level.</summary>
        void ApplyScheme(PlayerCharacter hero, int scheme);

        /// <summary>All that somebody holds or wears is gone.</summary>
        void TakeEverything(WorldObject holder);

        void EnsurePurse(Critter hero);
        void NotifyObjectConsumed(WorldObject item);

        /// <summary>Makes a thing by its basic prototype and puts it into the player's pack. Null when it found no
        /// room.</summary>
        WorldObject GiveNewItem(int basicPrototype, bool isIdentified);

        /// <summary>Puts on the best of the pack for a slot (<see cref="EquipmentSlots"/>).</summary>
        void WieldBest(WorldObject holder, int slot);

        bool IsWorn(WorldObject holder, int slot);
        bool CanWield(WorldObject holder, WorldObject item, int slot);

        /// <summary>Draws from the stock that <c>rules/InvenSource.mes</c> has for the holder. Coins and all.</summary>
        void DrawFromStock(WorldObject holder);

        /// <summary>Fills a shop or a merchant as on the map.</summary>
        void GenerateInventory(WorldObject holder);

        /// <summary>A thing or person of a map that is not loaded, for the time of a window. It is on no map and in no
        /// save.</summary>
        WorldObject Borrow(ObjectInstance source);

        void GiveBack(WorldObject borrowed);
    }

    /// <summary>Making a character for a new game: the choice between a new one and the finished ones, name and race, points,
    /// and the shop (<c>mainmenu_ui.c</c>). A component beside the world, for it runs over many frames.</summary>
    public sealed class CharacterCreation : MonoBehaviour
    {
        private enum Stage { Picker, Preview, Identity, Allocation, Shop, Done }

        private const int FirstPregen = 16066;  // basic prototype of the generic player, the finished ones follow it
        private const int FirstFemalePregen = 9; // among them
        private const int PregensWithWomen = 12, PregensWithoutWomen = 8;
        private const int FirstPregenFlagLine = 550; // mes/mainmenu.mes: the global flag of each

        // Basic prototypes from item_generate_inventory (0x460FF0) and descriptions.h.
        private const int Lockpicks = 15178, Bandages = 15179;

        [Inject] private ICreationWorld _world;
        [Inject] private DatVirtualFileSystem _vfs;
        [Inject] private WindowsManager _windows;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private ScreenFader _fader;
        [Inject] private Controls.GameInput _input;
        [Inject] private Controls.InputMap _keys;
        [Inject] private Cutscenes _cutscenes;
        [Inject] private GameTexts _texts;
        [Inject] private GameTables _tables;
        [Inject] private ProtoLibrary _protos;
        [Inject] private ObjectArt _pictures;
        [Inject] private GameState _state;
        [Inject] private Hotkeys _hotkeys;
        [Inject] private LocalPlayer _player;
        [Inject] private HeroIdentity _hero;

        private bool? _answer; // the way the player wants to go from this page: on or back

        /// <summary>One of its pages is up.</summary>
        public bool IsOn => _windows && _windows.InCharacterCreation;

        /// <summary>How many finished characters this install has.</summary>
        public int PregenCount { get; private set; }

        /// <summary>The finished character that is shown, from 1. 0 when none is.</summary>
        public int PregenIndex { get; private set; }

        /// <summary>The install has pictures of women.</summary>
        public bool CanChooseGender => PregenCount == PregensWithWomen;

        /// <summary>The page is done with, or the one before is wanted. Only the first word counts.</summary>
        public void Navigate(bool isForward)
        {
            if (IsOn && !_answer.HasValue) _answer = isForward;
        }

        /// <summary>Goes through the pages until there is a character, or back to the title.</summary>
        public IEnumerator Run()
        {
            if (!_windows || !_windows.HasWindow<CharacterCreationWindow>())
                throw new InvalidOperationException("The character creation window is missing.");
            if (!_windows.HasWindow<MainMenuWindow>())
                throw new InvalidOperationException("The character picker is missing.");
            _windows.InCharacterCreation = true;
            PregenCount = CountPregens();
            AdvancementSnapshot opening = null;
            var stage = Stage.Picker;
            while (stage != Stage.Done)
            {
                _answer = null;
                bool isFinishedOne = false;
                BaseWindow window = OpenPage(stage, ref opening, value => isFinishedOne = value);
                if (!window)
                {
                    // A missing page cannot begin a game.
                    stage = stage == Stage.Shop ? Stage.Allocation : Stage.Picker;
                    yield return null;
                    continue;
                }

                window.HasMenuNavigation = true;
                GameObject bar = stage is Stage.Allocation or Stage.Shop
                    ? CreationBar.Make(window.transform, _sprites, () => Navigate(false), () => Navigate(true)) : null;
                yield return WaitForAnswer(window, stage);
                bool isForward = _answer == true && window.IsShown;
                if (isForward && _cutscenes.BeginsWithIntro && stage is Stage.Preview or Stage.Shop) yield return _cutscenes.FadeOut();
                if (bar) Destroy(bar);
                if (window.IsShown) window.Close();
                window.HasMenuNavigation = false;
                if (stage == Stage.Picker && !isForward)
                {
                    _world.LeaveForTitle();
                    yield break;
                }

                if (stage == Stage.Preview && !(isForward && StartPregen()))
                {
                    MakeAnew();
                    _fader.SetClear();
                    isForward = false;
                }
                else if (stage == Stage.Identity && !isForward)
                {
                    MakeAnew();
                }
                else if (stage == Stage.Allocation && !isForward)
                {
                    // NEW_CHAR makes a new character. The menu keeps what was typed for a name.
                    string name = _hero.Name;
                    MakeAnew();
                    _hero.SetName(name);
                    opening = null;
                }

                stage = After(stage, isForward, isFinishedOne);
            }

            WorldObject hero = _player.Character.Body;
            if (!_world.IsWorn(hero, EquipmentSlots.Weapon)) _world.WieldBest(hero, EquipmentSlots.Weapon);
            if (!_world.IsWorn(hero, EquipmentSlots.Armor)) _world.WieldBest(hero, EquipmentSlots.Armor);
            _windows.InCharacterCreation = false;
            _answer = null;
        }

        private static Stage After(Stage stage, bool isForward, bool isFinishedOne) => stage switch
        {
            Stage.Picker => isFinishedOne ? Stage.Preview : Stage.Identity,
            Stage.Preview => isForward ? Stage.Done : Stage.Picker,
            Stage.Identity => isForward ? Stage.Allocation : Stage.Picker,
            Stage.Allocation => isForward ? Stage.Shop : Stage.Identity,
            _ => isForward ? Stage.Done : Stage.Allocation,
        };

        private BaseWindow OpenPage(Stage stage, ref AdvancementSnapshot opening, Action<bool> pickFinished)
        {
            switch (stage)
            {
                case Stage.Picker:
                    return _windows.OpenWindow<MainMenuWindow>(menu => menu.CharacterPicker = index =>
                    {
                        if (_answer.HasValue) return;
                        pickFinished(index == 0);
                        Navigate(index is 0 or 1);
                    });
                case Stage.Preview:
                case Stage.Identity:
                    return _windows.OpenWindow<CharacterCreationWindow>(page => page.Preview = stage == Stage.Preview);
                case Stage.Allocation:
                {
                    CharacterSheetMode mode = opening == null ? CharacterSheetMode.Create : CharacterSheetMode.Revisit;
                    opening ??= new AdvancementSnapshot(_player.Character);
                    return CharacterSheetWindow.Open(_windows, _player.Character, mode, opening);
                }
                default:
                    try
                    {
                        return OpenShop();
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[ChargenShop] failed to open: {e.Message}", this);
                        return null;
                    }
            }
        }

        private IEnumerator WaitForAnswer(BaseWindow window, Stage stage)
        {
            bool isCancelHeld = false; // a press that began on the page before does not count
            KeyCode cancel = _keys.BindingOf(Controls.GameAction.Cancel);
            while (window.IsShown && !_answer.HasValue)
            {
                yield return null;
                if (window is InventoryWindow inventory && inventory.QuantityOwnsInput)
                {
                    isCancelHeld = false;
                    continue;
                }

                if (_input.KeyDown(cancel)) isCancelHeld = true;
                if (isCancelHeld && _input.KeyUp(cancel)) Navigate(false);
                else if (stage != Stage.Identity && stage != Stage.Picker && _input.KeyDown(KeyCode.Return)) Navigate(true);
            }
        }

        private void MakeAnew()
        {
            PregenIndex = 0;
            for (int slot = 0; slot < Hotkeys.SlotCount; slot++) _hotkeys.Clear(slot);
            _hero.Forget();
            _world.MakeNewPlayer();
        }

        // ── the finished characters ──────────────────────────────────────────────────────────────────

        // mainmenu_ui.c sub_549A80 looks for the first woman among them and for her picture.
        private int CountPregens()
        {
            ObjectProtoInfo woman = _protos.Get(PregenPrototype(FirstFemalePregen));
            return woman != null && _pictures.FindClip(woman.CurrentArtId) != null ? PregensWithWomen : PregensWithoutWomen;
        }

        private static int PregenPrototype(int index) => FirstPregen + index + ArcanumSectorDemo.BasicPrototypeOffset;

        /// <summary>Makes the character a finished one, to be looked at. False when there is none of this number.</summary>
        public bool ShowPregen(int index)
        {
            PregenIndex = 0;
            if (!IsOn || index < 1 || index > PregenCount) return false;
            int number = PregenPrototype(index);
            ObjectProtoInfo proto = _protos.Get(number);
            if (proto == null || proto.Type != ObjectType.Pc || proto.StatBase == null || proto.StatBase.Length < 28
                || string.IsNullOrEmpty(proto.PlayerName) || _player.Character == null) return false;
            PlayerCharacter hero = _player.Character;
            PregenIndex = index;
            _hero.SetRaceAndGender((Race)proto.StatBase[27], isFemale: proto.StatBase[26] == 0);
            _hero.SetName(proto.PlayerName);
            _hero.Portrait = proto.Portrait ?? -1;
            _hero.SetBackground(_tables.Backgrounds?.Find(proto.Background ?? 0));
            hero.Body.PrototypeNumber = number;
            hero.Body.AutoLevelScheme = proto.AutoLevelScheme ?? 0;
            hero.BaseAge = proto.StatBase[25];
            hero.Story.Alignment = proto.StatBase[19];
            for (int i = 0; i < CritterStats.BasicCount; i++) hero.Stats.SetBase((Stat)i, proto.StatBase[i]);
            hero.UnspentPoints = proto.StatBase[21];
            hero.RecomputeDerived();
            return true;
        }

        private bool StartPregen()
        {
            if (PregenIndex <= 0 || _player.Character == null) return false;
            PlayerCharacter hero = _player.Character;
            ObjectProtoInfo proto = _protos.Get(hero.Body.PrototypeNumber);
            if (proto == null) return false;

            // level_set(1) puts the attributes back to where everybody begins before the scheme of the prototype is applied.
            CritterStats defaults = CritterStats.Default();
            for (int i = 0; i < CritterStats.BasicCount; i++) hero.Stats.SetBase((Stat)i, defaults.Base((Stat)i));
            hero.Level = 1;
            hero.Xp = 0;
            hero.UnspentPoints = 5;
            hero.RecomputeDerived();
            if (hero.Body.AutoLevelScheme != 0) _world.ApplyScheme(hero, hero.Body.AutoLevelScheme);
            hero.Stats.HpDamage = hero.Stats.FatigueDamage = 0;
            hero.Body.InventorySource = proto.InventorySource ?? 0;
            _world.DrawFromStock(hero.Body);
            hero.Body.InventorySource = 0;
            if (hero.Gold > 0) _world.EnsurePurse(hero);

            for (int i = 1; i <= PregenCount; i++)
                if (int.TryParse(_texts.Menu(FirstPregenFlagLine + i), out int flag) && flag >= 0)
                    _state.SetGlobalFlag(flag, i == PregenIndex ? 1 : 0);
            for (int slot = 0; slot <= EquipmentSlots.Boots; slot++) _world.WieldBest(hero.Body, slot);
            return true;
        }

        // ── the shop ─────────────────────────────────────────────────────────────────────────────────

        // The map for shopping holds one merchant and the chest it trades out of (object_list_rect, the first of the list).
        private InventoryWindow OpenShop()
        {
            if (!_windows.HasWindow<InventoryWindow>() || _tables.Maps == null) return null;
            GiveStartingThings();
            string folder = ShopFolder();
            if (folder == null) return null;
            List<ObjectInstance> things = ReadThings(folder);
            ObjectInstance keeper = things.Find(thing => thing.Type == ObjectType.Npc);
            if (keeper == null)
            {
                Debug.LogWarning($"[ChargenShop] no keeper NPC on '{folder}'.", this);
                return null;
            }

            WorldObject merchant = null, store = null;
            InventoryWindow window = null;
            bool isOpen = false;

            void Leave()
            {
                _world.GiveBack(store);
                _world.GiveBack(merchant);
                store = merchant = null;
            }

            try
            {
                merchant = _world.Borrow(keeper);
                string storeId = merchant.SubstituteInventoryOid;
                ObjectInstance chest = storeId == null ? null
                    : things.Find(thing => thing.Type == ObjectType.Container && ObjectInstance.OidKey(thing.Oid) == storeId);
                if (chest != null) store = _world.Borrow(chest);
                _world.GenerateInventory(merchant);
                if (store) _world.GenerateInventory(store);
                window = _windows.OpenWindow<InventoryWindow>();
                if (!window) return null;
                window.OpenBarter(merchant, Leave);
                isOpen = true;
                return window;
            }
            finally
            {
                if (!isOpen)
                {
                    if (window && window.IsShown) window.Close();
                    Leave();
                }
            }
        }

        private string ShopFolder()
        {
            foreach (MapListEntry map in _tables.Maps.Entries)
                if (map.Type == MapType.ShoppingMap) return ("maps/" + map.Name).ToLowerInvariant();
            return null;
        }

        private List<ObjectInstance> ReadThings(string folder)
        {
            var things = new List<ObjectInstance>();
            foreach (string path in _vfs.EnumerateFiles(folder + "/"))
            {
                if (!path.EndsWith(".mob")) continue;
                try
                {
                    int offset = 0;
                    things.Add(ObjectInstanceReader.Read(_vfs.ReadAllBytes(path), ref offset));
                }
                catch (Exception e)
                {
                    ArcanumSectorDemo.ReportUnreadable(path, e);
                }
            }

            return things;
        }

        // Every visit throws away what there was, things that cannot be lost too, and takes off what was put on in the shop.
        private void GiveStartingThings()
        {
            PlayerCharacter hero = _player.Character;
            _world.TakeEverything(hero.Body);
            hero.Gold = _hero.Background?.Gold ?? 0;
            if (hero.Gold > 0) _world.EnsurePurse(hero);
            if (_hero.Background != null)
                foreach (int basicPrototype in _hero.Background.Items) _world.GiveNewItem(basicPrototype, isIdentified: true);

            if (!hero.Body.Inventory.Exists(item => item && EquipmentSlots.CanWear(item, EquipmentSlots.Armor)))
            {
                int size = RaceArt.ArmorSize((int)hero.Race);
                WorldObject clothes = _world.GiveNewItem(Clothing(size, _hero.IsFemale), isIdentified: false);
                if (clothes && !_world.CanWield(hero.Body, clothes, EquipmentSlots.Armor))
                {
                    _world.NotifyObjectConsumed(clothes);
                    _world.GiveNewItem(OtherClothing(size), isIdentified: false);
                }
            }

            if (hero.Skills.Tech(TechSkill.PickLocks) > 0) _world.GiveNewItem(Lockpicks, isIdentified: false);
            if (hero.Skills.Basic(BasicSkill.Heal) > 0) _world.GiveNewItem(Bandages, isIdentified: false);
        }

        // By the size of armour that fits.
        private static int Clothing(int size, bool isFemale) => size switch
        {
            1 => isFemale ? 8134 : 8065,
            4 => isFemale ? 8135 : 8069,
            _ => isFemale ? 8133 : 8049,
        };

        private static int OtherClothing(int size) => size switch { 1 => 8118, 4 => 8126, _ => 8110 };
    }
}
