using ApanasikDI;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>Presentation of the Modern HUD. Each row moves as a unit. The hotkey model, inventory
    /// locations and input handlers stay attached to the same ten cells across all layouts.</summary>
    public sealed class FoundryHud : MonoBehaviour
    {
        public const int GroupWidth = 306, GroupHeight = 74, Gap = 6;
        private const int HeroWidth = 90, Margin = 12;
        private const string PanelsKey = "ui.foundry.panels";
        private const string RowsKey = "ui.foundry.rows.";

        public RectTransform Dock, Hero, Menu, Column, Party, Maintain, Turn, Touch;
        public FollowerPanel Followers;
        public RectTransform[] Groups;
        public Button ToggleMenu, Page, Fewer, More, History, OpenCharacter;
        public Button[] RowButtons;
        public TMP_Text PanelCount;
        public TMP_Text[] RowLabels;
        public Button[] Commands;
        public Image Portrait, Health, Fatigue, MenuLamp;
        public Image[] News;
        public Sprite Healthy, Poisoned;
        public HudMessageWindow Messages;
        public GameObject Skills, Spells, Speech, TurnPanel;
        public RectTransform Replies;

        [Inject] private ArcanumSectorDemo _demo;
        [Inject] private PortraitGallery _gallery;
        private InterfaceHud _hud;
        private RectTransform _root;
        private int _portraitId = int.MinValue;
        private readonly int[] _rows = new int[4];
        private readonly int[] _visibleRows = new int[4];
        private readonly int[] _rowLimits = new int[4];
        private int _panels;
        private int _partyCount;
        private bool _secondPage;
        private Vector2 _size;
        private Rect _safe;
        private bool _window, _turn, _quantity, _dialog;
        private float _density;

        private void Awake()
        {
            _root = (RectTransform)transform;
            _hud = GetComponent<InterfaceHud>();
            _panels = Mathf.Clamp(PlayerPrefs.GetInt(PanelsKey, 3), 1, Groups.Length);
            for (int i = 0; i < _rows.Length; i++)
            {
                int index = i;
                _rows[i] = Mathf.Clamp(PlayerPrefs.GetInt(RowsKey + i, 1), 1, 3);
                RowButtons[i].onClick.AddListener(() => CycleRows(index));
            }
            Fewer.onClick.AddListener(() => ChangePanels(-1));
            More.onClick.AddListener(() => ChangePanels(1));
            ToggleMenu.onClick.AddListener(() => Menu.gameObject.SetActive(!Menu.gameObject.activeSelf));
            History.onClick.AddListener(_hud.ShowOlderMessage);
            OpenCharacter.onClick.AddListener(() => _hud.OnButton(HudAction.Character));
            foreach (Button command in Commands) command.onClick.AddListener(CloseMenu);
            Page.onClick.AddListener(() =>
            {
                _secondPage = !_secondPage;
                Layout();
            });
            _density = DisplayDensity();
        }

        private static float DisplayDensity()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var resources = activity.Call<AndroidJavaObject>("getResources");
            using var metrics = resources.Call<AndroidJavaObject>("getDisplayMetrics");
            return metrics.Get<float>("density");
#else
            return 1f;
#endif
        }

        private void ChangePanels(int delta)
        {
            _panels = Mathf.Clamp(_panels + delta, 1, Groups.Length);
            PlayerPrefs.SetInt(PanelsKey, _panels);
            _secondPage = false;
            Layout();
        }

        private void CycleRows(int index)
        {
            _rows[index] = _visibleRows[index] % _rowLimits[index] + 1;
            PlayerPrefs.SetInt(RowsKey + index, _rows[index]);
            _secondPage = false;
            Layout();
        }

        private void CloseMenu()
        {
            if (Menu.gameObject.activeSelf) Menu.gameObject.SetActive(false);
        }

        private void LateUpdate()
        {
            bool playing = _demo && !_demo.AtTitle && !_demo.IsCreatingCharacter;
            bool window = _demo && _demo.HasOpenWindows;
            bool turn = TurnPanel.activeSelf;
            bool dock = playing && !_hud.IsDialogOpen;
            if (Dock.gameObject.activeSelf != dock) Dock.gameObject.SetActive(dock);
            if (!playing || window || _hud.IsDialogOpen || _hud.IsActionMenuOpen || _demo.RestMenuOpen) CloseMenu();
            if (_size != _root.rect.size || _safe != Screen.safeArea || _window != window || _turn != turn
                || _quantity != _hud.Quantity.IsOpen || _dialog != _hud.IsDialogOpen || _partyCount != Followers.VisibleCount)
            {
                _size = _root.rect.size;
                _safe = Screen.safeArea;
                _window = window;
                _turn = turn;
                _quantity = _hud.Quantity.IsOpen;
                _dialog = _hud.IsDialogOpen;
                _partyCount = Followers.VisibleCount;
                Layout();
            }

            // The history survives a blank panel. Only a visible message should intercept a world click.
            bool message = !Messages.IsEmpty && !Skills.activeSelf && !Spells.activeSelf && !Speech.activeSelf
                && !_hud.Quantity.IsOpen && (playing || window);
            if (Messages.gameObject.activeSelf != message) Messages.gameObject.SetActive(message);
            if (!playing) return;
            bool news = false;
            foreach (Image lamp in News) news |= lamp.enabled && !lamp.gameObject.activeInHierarchy;
            MenuLamp.enabled = news;
            Character.Critter pc = _demo.LocalCritter;
            if (pc == null) return;
            int id = _gallery.NumberOf(pc);
            if (_portraitId != id)
            {
                _portraitId = id;
                Portrait.sprite = _gallery.Find(id, isLarge: true);
                Portrait.enabled = Portrait.sprite;
            }
            Character.CritterStats stats = pc.Stats;
            Health.sprite = stats.PoisonLevel > 0 ? Poisoned : Healthy;
            Health.fillAmount = (float)stats.Hp / Mathf.Max(1, stats.MaxHp);
            Fatigue.fillAmount = (float)stats.Fatigue / Mathf.Max(1, stats.MaxFatigue);
        }

        // All offsets are measured from the lower left of the usable rectangle. Desktop uses the
        // skin reference size. On a phone a 58-unit slot should receive a touch at least 48 dp wide.
        private void Layout()
        {
            if (_size.y <= 0 || _safe.width <= 0 || _safe.height <= 0) return;
            float unit = _size.y / Screen.height;
            float width = _safe.width * unit;
            float height = _safe.height * unit;
            float scale = Mathf.Max(1f, 48f * _density * unit / 58f);
            scale = Mathf.Min(scale, width / 628f, height / 384f);
            float usable = width / scale;
            Dock.localScale = Vector3.one * scale;
            Dock.sizeDelta = new Vector2(usable, height / scale);
            Dock.anchoredPosition = _safe.min * unit;
            float touchScale = Mathf.Min(Mathf.Max(1.7f, 48f * _density * unit / 44f), width / 344f);
            Touch.anchoredPosition = _safe.center * unit;
            Touch.sizeDelta = new Vector2(width, height) / touchScale;
            Touch.localScale = Vector3.one * touchScale;
            int capacity = Mathf.Clamp(Mathf.FloorToInt((usable - 260f) / (GroupWidth + Gap)), 1, 4);
            if (_safe.height / _density < 480 || _safe.width / _density < 840) capacity = 1;
            else if (_safe.width / _density < 1200 || _safe.height / _density < 640) capacity = Mathf.Min(capacity, 2);
            int panels = Mathf.Min(capacity, _panels);
            int heightLimit = _window ? 1 : Dock.rect.height < 580 ? 2 : 3;
            ConfigureRows(panels, heightLimit);
            bool paging = panels == 1 && _visibleRows[0] == 1;
            Page.gameObject.SetActive(paging);
            ToggleMenu.gameObject.SetActive(!_window);
            PanelCount.text = panels == _panels ? _panels.ToString() : $"{panels}/{_panels}";
            Fewer.interactable = _panels > 1;
            More.interactable = _panels < 4;

            float span = panels * (GroupWidth + Gap) + HeroWidth + (paging ? 64 : 0);
            float left = (usable - span) * 0.5f;
            float heroX = left + GroupWidth + Gap;
            Hero.anchoredPosition = new Vector2(heroX, Margin);
            ((RectTransform)Page.transform).anchoredPosition = new Vector2(heroX + HeroWidth + Gap, Margin + 8);

            // Allocate the bottom row first. Additional rows use the remaining real command groups.
            int next = 0;
            float high = Margin + GroupHeight;
            for (int row = 0; row < heightLimit; row++)
            {
                for (int col = 0; col < panels && next < Groups.Length; col++)
                {
                    if (row >= _visibleRows[col]) continue;
                    float x = left + col * (GroupWidth + Gap) + (col > 0 ? HeroWidth + Gap : 0);
                    float y = Margin + row * (GroupHeight + Gap);
                    if (paging)
                    {
                        Groups[0].gameObject.SetActive(!_secondPage);
                        Groups[1].gameObject.SetActive(_secondPage);
                        Place(Groups[0], Dock, x, y);
                        Place(Groups[1], Dock, x, y);
                        next = 2;
                    }
                    else
                    {
                        Groups[next].gameObject.SetActive(true);
                        Place(Groups[next++], Dock, x, y);
                    }
                    high = Mathf.Max(high, y + GroupHeight);
                }
            }

            // Keep the remaining commands accessible in Menu, even at the smallest phone width.
            for (int i = next; i < Groups.Length; i++)
                Place(Groups[i], Menu, 15, 204 + (i - next) * (GroupHeight + Gap));
            Menu.sizeDelta = new Vector2(336, 212 + (Groups.Length - next) * (GroupHeight + Gap));
            Menu.localScale = Vector3.one * scale;
            Menu.anchoredPosition = new Vector2((_safe.xMax - Screen.width) * unit - 86 * scale, Dock.anchoredPosition.y + Margin * scale);

            float partyWidth = Party.rect.width * Party.localScale.x * Mathf.Max(1, _partyCount) / FollowerPanel.SlotCount;
            float partyY = left < partyWidth + Margin * 2 ? high + Gap : Margin;
            Party.anchoredPosition = new Vector2(Margin, partyY);
            Maintain.anchoredPosition = new Vector2(-Margin, high + Gap);
            float above = Mathf.Max(high, Margin + Hero.rect.height) + Gap;
            Turn.anchoredPosition = new Vector2(0, above);
            if (_turn) above += 62;

            // Classic windows leave 159/600 of the canvas below them. Fit the rotating tray and
            // the ten drop targets into that opening, including when a stack is split during creation.
            float bottom = Dock.anchoredPosition.y + (_window ? high + 2 : above) * scale;
            float trayScale = Mathf.Min(Mathf.Max(1.7f, scale * 1.65f), width / 422f);
            if (_dialog || _quantity) bottom = Dock.anchoredPosition.y;
            if (_window)
            {
                float room = _size.y * 159f / 600f - bottom;
                trayScale = Mathf.Min(trayScale, Mathf.Max(0.5f, room / 110f));
            }
            else trayScale = Mathf.Min(trayScale, (_safe.yMax * unit - bottom) / (_dialog ? 225f : 176f));
            Column.anchoredPosition = new Vector2(Dock.anchoredPosition.x + width / 2f, bottom);
            Column.localScale = Vector3.one * trayScale;
            float replyWidth = Mathf.Min(_dialog ? Replies.rect.width : 600f, width / trayScale - 20f);
            ((RectTransform)Replies.parent).SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Min(800, width / trayScale - 20f));
            Replies.sizeDelta = new Vector2(replyWidth, Replies.sizeDelta.y);
        }

        private void ConfigureRows(int panels, int heightLimit)
        {
            // A taller panel needs another real group. Never offer an empty row or manufacture
            // inventory locations. Retain the requested heights for the next wider viewport.
            int spare = Groups.Length - panels;
            for (int i = 0; i < panels; i++)
            {
                _visibleRows[i] = Mathf.Min(Mathf.Min(heightLimit, _rows[i]), spare + 1);
                spare -= _visibleRows[i] - 1;
            }
            for (int i = 0; i < _rows.Length; i++)
            {
                RowButtons[i].gameObject.SetActive(i < panels);
                if (i >= panels) continue;
                _rowLimits[i] = Mathf.Min(heightLimit, _visibleRows[i] + spare);
                RowButtons[i].interactable = _rowLimits[i] > 1;
                RowLabels[i].text = _visibleRows[i].ToString();
            }
        }

        private static void Place(RectTransform group, RectTransform parent, float x, float y)
        {
            if (group.parent != parent) group.SetParent(parent, false);
            group.anchoredPosition = new Vector2(x, y);
        }
    }
}
