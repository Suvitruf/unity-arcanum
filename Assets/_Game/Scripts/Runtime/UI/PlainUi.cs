using System;
using Arcanum.Runtime.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// A small UGUI kit for interface built in code, with no art: a canvas, panels that lay their
    /// children out in a column or a row, labels, buttons, toggles, text fields and scrolled lists.
    /// For what cannot use, or does not deserve, the game's skinned interface — the test scenes (one
    /// script on one object in an otherwise empty scene), the developer panels and overlays, the name
    /// label at the cursor, and the data gate, which runs before any of the game's art can be read.
    /// Nothing here needs a prefab, a sprite or an event system placed by hand. Not for the game's own
    /// interface, which is generated prefabs (<c>Assets/Editor/*Builder.cs</c>).
    /// </summary>
    public static class PlainUi
    {
        public static readonly Color PanelColor = new Color(0.10f, 0.10f, 0.12f, 0.93f);
        public static readonly Color ControlColor = new Color(0.24f, 0.25f, 0.29f, 1f);
        public static readonly Color FieldColor = new Color(0.04f, 0.04f, 0.05f, 1f);
        public static readonly Color ListColor = new Color(0f, 0f, 0f, 0.35f);
        public static readonly Color AccentColor = new Color(0.6f, 1f, 0.6f, 1f);

        private const float TextSize = 14f, RowHeight = 24f;

        /// <summary>A screen-space canvas of its own, <paramref name="height"/> units tall whatever the
        /// screen (720 by default: a unit is 1.5 pixels at 1080p). An <paramref name="interactive"/>
        /// canvas takes clicks, and makes the event system the scene lacks; one that only shows things
        /// does neither, so it can be made before a scene's own event system exists.
        /// <paramref name="parent"/> may be null.</summary>
        public static Canvas Canvas(string name, Transform parent = null, int order = 0, float height = 720f, bool interactive = true)
        {
            var holder = new GameObject(name, typeof(Canvas), typeof(CanvasScaler));
            if (interactive)
            {
                EnsureEventSystem();
                holder.AddComponent<GraphicRaycaster>();
            }
            holder.transform.SetParent(parent, false);
            var canvas = holder.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = holder.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(height * 16f / 9f, height);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
            FitNow(scaler);
            return canvas;
        }

        /// <summary>Puts a scaler's settings into effect. It scales its canvas when it is switched on and in its Update,
        /// so one set up in code would show its first frame at the scale of another screen.</summary>
        public static void FitNow(CanvasScaler scaler)
        {
            scaler.enabled = false;
            scaler.enabled = true;
        }

        /// <summary>Makes an event system if the scene has none (a test scene, the data gate), on the
        /// Input System's UI module, set up the way the game's is (<see cref="UiInput"/>).</summary>
        public static void EnsureEventSystem()
        {
            if (EventSystem.current) return;
            var holder = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            UiInput.Configure(holder.GetComponent<EventSystem>());
        }

        public static RectTransform Rect(string name, Transform parent, params Type[] components)
        {
            var child = new GameObject(name, typeof(RectTransform));
            child.transform.SetParent(parent, false);
            foreach (Type component in components) child.AddComponent(component);
            return (RectTransform)child.transform;
        }

        public static void Stretch(RectTransform rect, float margin = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(margin, margin);
            rect.offsetMax = new Vector2(-margin, -margin);
        }

        /// <summary>A panel whose children stack top to bottom, each as wide as the panel.</summary>
        public static RectTransform Column(string name, Transform parent, bool filled = true, float spacing = 4f, int padding = 6)
        {
            RectTransform rect = Rect(name, parent, typeof(VerticalLayoutGroup));
            if (filled) rect.gameObject.AddComponent<Image>().color = PanelColor;
            var layout = rect.GetComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return rect;
        }

        /// <summary>A strip whose children sit left to right.</summary>
        public static RectTransform Row(string name, Transform parent, float spacing = 4f, int padding = 0)
        {
            RectTransform rect = Rect(name, parent, typeof(HorizontalLayoutGroup));
            var layout = rect.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = spacing;
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            return rect;
        }

        /// <summary>Fixes an element's size inside a column or a row; a negative value leaves that side
        /// to the layout, and a flexible share lets it take the room that is left.</summary>
        public static T Size<T>(T element, float width = -1f, float height = -1f, float flexibleWidth = -1f, float flexibleHeight = -1f)
            where T : Component
        {
            if (!element.TryGetComponent(out LayoutElement layout)) layout = element.gameObject.AddComponent<LayoutElement>();
            if (width >= 0f) layout.minWidth = layout.preferredWidth = width;
            if (height >= 0f) layout.minHeight = layout.preferredHeight = height;
            if (flexibleWidth >= 0f) layout.flexibleWidth = flexibleWidth;
            if (flexibleHeight >= 0f) layout.flexibleHeight = flexibleHeight;
            return element;
        }

        /// <summary>Text; rich-text tags work, long lines wrap.</summary>
        public static TMP_Text Label(Transform parent, string text, float size = TextSize, bool wrap = true)
        {
            RectTransform rect = Rect("Label", parent, typeof(TextMeshProUGUI));
            var label = rect.GetComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.richText = true;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            label.overflowMode = wrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
            label.color = Color.white;
            label.raycastTarget = false;
            return label;
        }

        public static Button Button(Transform parent, string caption, Action clicked, float width = -1f, float height = RowHeight)
        {
            RectTransform rect = Rect("Button", parent, typeof(Image), typeof(Button));
            var image = rect.GetComponent<Image>();
            image.color = ControlColor;
            var button = rect.GetComponent<Button>();
            button.targetGraphic = image;
            if (clicked != null) button.onClick.AddListener(() => clicked());
            TMP_Text label = Label(rect, caption, TextSize, wrap: false);
            label.alignment = TextAlignmentOptions.Center;
            // A margin at the sides only: a caption that does not fit its rectangle's HEIGHT is cut away
            // whole, which emptied every button lower than the default.
            Stretch(label.rectTransform);
            label.margin = new Vector4(3f, 0f, 3f, 0f);
            Size(button, width, height);
            return button;
        }

        /// <summary>A button for a sentence: left-aligned, as tall as its wrapped text.</summary>
        public static Button TextButton(Transform parent, string caption, Action clicked)
        {
            RectTransform rect = Rect("Button", parent, typeof(Image), typeof(Button), typeof(VerticalLayoutGroup));
            var image = rect.GetComponent<Image>();
            image.color = ControlColor;
            var layout = rect.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(6, 6, 4, 4);
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var button = rect.GetComponent<Button>();
            button.targetGraphic = image;
            if (clicked != null) button.onClick.AddListener(() => clicked());
            Label(rect, caption);
            return button;
        }

        /// <summary>The text on a button made by <see cref="Button"/>.</summary>
        public static TMP_Text Caption(Button button) => button.GetComponentInChildren<TMP_Text>(true);

        public static Toggle Toggle(Transform parent, string caption, bool value, Action<bool> changed)
        {
            RectTransform row = Row("Toggle", parent, 6f);
            row.gameObject.AddComponent<Image>().color = Color.clear; // the whole row takes the click
            RectTransform box = Rect("Box", row, typeof(Image));
            var boxImage = box.GetComponent<Image>();
            boxImage.color = ControlColor;
            Size(boxImage, 16f, 16f);
            RectTransform check = Rect("Check", box, typeof(Image));
            Stretch(check, 3f);
            var checkImage = check.GetComponent<Image>();
            checkImage.color = AccentColor;
            Label(row, caption);

            var toggle = row.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = boxImage;
            toggle.graphic = checkImage;
            toggle.isOn = value;
            if (changed != null) toggle.onValueChanged.AddListener(on => changed(on));
            Size(toggle, height: RowHeight);
            return toggle;
        }

        /// <summary>A one-line text field; <paramref name="edited"/> hears every change.</summary>
        public static TMP_InputField Field(Transform parent, string value, Action<string> edited, float width = 80f)
        {
            // Wired while switched off: the field makes its caret when it is enabled, and only if it
            // already has its text component — one added to a live object never gets a caret.
            RectTransform rect = Rect("Field", parent);
            rect.gameObject.SetActive(false);
            rect.gameObject.AddComponent<Image>().color = FieldColor;
            rect.gameObject.AddComponent<TMP_InputField>();
            RectTransform area = Rect("TextArea", rect, typeof(RectMask2D));
            Stretch(area, 4f);
            TMP_Text text = Label(area, "", TextSize, wrap: false);
            text.overflowMode = TextOverflowModes.Overflow;
            Stretch(text.rectTransform);

            var field = rect.GetComponent<TMP_InputField>();
            field.textViewport = area;
            field.textComponent = text;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.navigation = new Navigation { mode = Navigation.Mode.None };
            field.text = value;
            if (edited != null) field.onValueChanged.AddListener(now => edited(now));
            Size(field, width, RowHeight);
            rect.gameObject.SetActive(true);
            return field;
        }

        /// <summary>A list that scrolls up and down (wheel or drag); put its rows into
        /// <paramref name="content"/>, which stacks them like <see cref="Column"/>.</summary>
        public static ScrollRect Scroll(string name, Transform parent, out RectTransform content)
        {
            RectTransform view = Rect(name, parent, typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
            view.GetComponent<Image>().color = ListColor;
            content = Column("Content", view, filled: false, spacing: 2f, padding: 4);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = content.offsetMax = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = view.GetComponent<ScrollRect>();
            scroll.viewport = view;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 60f; // pixels per notch of the wheel (UiInput)
            return scroll;
        }

        /// <summary>Destroys everything in a container (a list about to be filled again).</summary>
        public static void Clear(Transform container)
        {
            for (int i = container.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(container.GetChild(i).gameObject);
        }
    }
}
