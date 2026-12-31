using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The drawing side of the interface's message window (engine <c>intgame_message_draw</c> 0x5529C0,
    /// <c>intgame_message_window_write_text_centered</c> 0x5509C0): the picture at (217, 510), the header
    /// and the rows beside it, or one centred block for a plain string and for the description of the
    /// thing under the pointer. What is shown stays until something else is drawn or the window is
    /// wiped — there is no timeout. The rects are the engine's; the texts are TextMeshPro.
    /// </summary>
    public sealed class HudMessageWindow : MonoBehaviour
    {
        [Tooltip("The picture of the message's kind, at (217, 510) in its natural size.")]
        [SerializeField] private Image Icon;
        [Tooltip("The large line, {290,504,291,19}.")]
        [SerializeField] private TMP_Text Header;
        [Tooltip("Small text at the right end of the header's row (a degree's minimum intelligence).")]
        [SerializeField] private TMP_Text HeaderRight;
        [Tooltip("The row under the header, {290,528,291,18}: left and right.")]
        [SerializeField] private TMP_Text Second;
        [SerializeField] private TMP_Text SecondRight;
        [Tooltip("One more row, {290,546,291,18}.")]
        [SerializeField] private TMP_Text Third;
        [SerializeField] private TMP_Text ThirdRight;
        [Tooltip("The last row, {290,564,291,18}, red: an item's weight and its condition.")]
        [SerializeField] private TMP_Text Fourth;
        [SerializeField] private TMP_Text FourthRight;
        [Tooltip("The wrapped text over the whole window, {290,504,291,78}.")]
        [SerializeField] private TMP_Text BodyWhole;
        [Tooltip("The wrapped text under the header, {290,528,291,54}.")]
        [SerializeField] private TMP_Text BodyUnderHeader;
        [Tooltip("The wrapped text under the second row, {290,546,291,36}.")]
        [SerializeField] private TMP_Text BodyUnderSecond;
        [Tooltip("A plain string or a description, centred in {211,503,383,82}.")]
        [SerializeField] private TMP_Text Centered;
        [Tooltip("The upper and the lower half of the window: a click steps back / forward in the kept messages.")]
        [SerializeField] private Button OlderButton;
        [SerializeField] private Button NewerButton;

        private const float RowGap = 6f;     // between the two ends of a row
        private const int SmallestRow = 70; // percent of the letters' size

        private static readonly Color Red = Color.red; // intgame_flare12_red_font, (255, 0, 0)
        private static readonly Color Blue = new Color32(100, 100, 255, 255);  // intgame_morph15_blue_font
        private static readonly Color Orange = new Color32(255, 114, 0, 255);  // intgame_morph15_orange_font

        private UiSpriteProvider _sprites;

        /// <summary>The upper half was clicked (engine <c>intgame_message_history_scroll_up</c>).</summary>
        public event Action OlderClicked;

        /// <summary>The lower half was clicked (<c>intgame_message_history_scroll_down</c>).</summary>
        public event Action NewerClicked;

        /// <summary>What the window says now, rows joined by line breaks — for tooling.</summary>
        public string ShownText { get; private set; } = "";

        /// <summary>The window shows nothing.</summary>
        public bool IsEmpty => ShownText.Length == 0 && !(Icon && Icon.enabled);

        /// <summary>The half the pointer is on: 1 the upper, 2 the lower, 0 neither — the pointer wears a
        /// scroll arrow there (intgame.c:2327-2357).</summary>
        public int HalfUnderPointer { get; private set; }

        private void Awake()
        {
            if (OlderButton) OlderButton.onClick.AddListener(() => OlderClicked?.Invoke());
            if (NewerButton) NewerButton.onClick.AddListener(() => NewerClicked?.Invoke());
            WatchHalf(OlderButton, 1);
            WatchHalf(NewerButton, 2);
            Clear();
        }

        public void Bind(UiSpriteProvider sprites) => _sprites = sprites;

        /// <summary>Wipes the window (<c>intgame_message_window_clear_internal</c>).</summary>
        private void WatchHalf(Button half, int number)
        {
            if (!half) return;
            half.gameObject.AddComponent<UiHover>().Changed += inside =>
            {
                if (inside) HalfUnderPointer = number;
                else if (HalfUnderPointer == number) HalfUnderPointer = 0;
            };
        }

        public void Clear()
        {
            if (Icon) Icon.enabled = false;
            Set(Header, null);
            Set(HeaderRight, null);
            Set(Second, null);
            Set(SecondRight, null);
            Set(Third, null);
            Set(ThirdRight, null);
            Set(Fourth, null);
            Set(FourthRight, null);
            Set(BodyWhole, null);
            Set(BodyUnderHeader, null);
            Set(BodyUnderSecond, null);
            Set(Centered, null);
            ShownText = "";
        }

        /// <summary>One centred block: a plain string (<c>intgame_message_window_display_str</c>) or
        /// the description of what the pointer is on.</summary>
        public void DrawCentered(string text, int art = 0)
        {
            Clear();
            if (Centered && !string.IsNullOrEmpty(text))
            {
                // A string that fits on one line is centred; one that wraps starts at the left edge
                // and is centred only up and down (intgame.c:4233-4246).
                bool isOneLine = Centered.GetPreferredValues(text, float.PositiveInfinity, 0f).x <= Centered.rectTransform.rect.width;
                Centered.alignment = isOneLine ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
            }

            if (art > 0) DrawIcon(art);
            Set(Centered, text);
            ShownText = text ?? "";
        }

        /// <summary>A message in its kind's layout.</summary>
        public void Draw(HudMessage message)
        {
            Clear();
            if (message == null) return;
            ShownText = string.Join("\n", message.Rows());

            // A text too long for its rect is cut after its last whole line. The engine has a second
            // layout, without the picture and over the whole width (intgame.c:5667-5689), but it is
            // taken only when the text routine FAILS, and that routine does not fail on a text that
            // overflows (retail 0x535570 returns 0 on every overflow path) — so it is never seen.
            TMP_Text body = message.BodyPlace == HudMessageBody.Whole ? BodyWhole
                : message.BodyPlace == HudMessageBody.UnderSecondLine ? BodyUnderSecond : BodyUnderHeader;
            DrawIcon(message.IconArt != 0 ? message.IconArt : HudMessage.IconOf(message.Kind));
            Set(Header, message.Header);
            if (Header) Header.color = message.HeaderTint switch { HudTint.Blue => Blue, HudTint.Orange => Orange, _ => Color.white };
            Set(HeaderRight, message.HeaderRight, message.IsHeaderRightRed);
            Set(Second, message.Second, message.IsSecondRed);
            Set(SecondRight, message.SecondRight);
            Set(Third, message.Third);
            Set(ThirdRight, message.ThirdRight);
            Set(Fourth, message.Fourth, true);
            Set(FourthRight, message.FourthRight, true);
            MakeRoom(Header, HeaderRight);
            MakeRoom(Second, SecondRight);
            MakeRoom(Third, ThirdRight);
            MakeRoom(Fourth, FourthRight);
            Set(body, message.Body);
        }

        private void DrawIcon(int artNum)
        {
            if (!Icon) return;
            Sprite sprite = _sprites != null ? _sprites.GetInterfaceSprite(artNum) : null;
            Icon.sprite = sprite;
            Icon.enabled = sprite;
            if (sprite) Icon.SetNativeSize();
        }

        // The open letters are wider than the original's: a gun's third row would run into its ammunition. The left part is
        // drawn a little smaller then.
        private static void MakeRoom(TMP_Text left, TMP_Text right)
        {
            if (!left || !right || left.text.Length == 0 || right.text.Length == 0) return;
            float room = left.rectTransform.rect.width - right.GetPreferredValues(right.text).x - RowGap;
            float width = left.GetPreferredValues(left.text).x;
            if (width <= room) return;
            int percent = Mathf.Max(SmallestRow, Mathf.FloorToInt(100f * room / width));
            left.text = $"<size={percent}%>{left.text}</size>";
        }

        private static void Set(TMP_Text slot, string text, bool isRed = false)
        {
            if (!slot) return;
            slot.text = text ?? "";
            slot.color = isRed ? Red : Color.white;
        }
    }
}
