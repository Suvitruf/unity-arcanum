using ApanasikDI;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Controls;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The fate window (engine <c>fate_ui.c</c>): art 292, 250×237, at the top left of the game view;
    /// twelve rows — a label (<c>mes/fate_ui.mes</c> 0…11) at x 11, y 3 + 18·row, and a toggle button
    /// (art 293, two frames) at x 223, y 4 + 18·row. Pressing a button down buys the fate with a point;
    /// letting it up gives the point back. The first row, the full heal, happens at once and never stays
    /// down. When an armed fate is used, its button comes up — the only sign the player gets.
    /// <para>The window does not stop the game. Space closes it. Built by <c>FateWindowBuilder</c>.</para>
    /// </summary>
    public sealed class FateWindow : BaseWindow
    {
        [SerializeField] private TMP_Text[] Labels = new TMP_Text[FateRules.Count];
        [SerializeField] private Button[] Buttons = new Button[FateRules.Count];
        [SerializeField] private UiSpriteRef[] ButtonArts = new UiSpriteRef[FateRules.Count];

        [Inject(true)] private LocalPlayer _localPlayer;
        [Inject(true)] private ArcanumSectorDemo _demo;
        [Inject(true)] private UiSpriteProvider _sprites;
        [Inject(true)] private GameEvents _events;

        private bool _isBound;

        protected override void OnInit()
        {
            for (int i = 0; i < Buttons.Length; i++)
            {
                int row = i;
                if (Buttons[i]) Buttons[i].onClick.AddListener(() => Toggle((Fate)row));
            }
        }

        protected override void OnShow()
        {
            if (!_isBound && _sprites != null)
            {
                UiSpriteBinder.BindAll(gameObject, _sprites);
                _isBound = true;
            }

            for (int i = 0; i < Labels.Length; i++)
                if (Labels[i] && _demo) Labels[i].text = _demo.FateName((Fate)i);
            FateRules.Resolved -= OnResolved;
            FateRules.Resolved += OnResolved;
            Redraw();
        }

        protected override void OnHide() => FateRules.Resolved -= OnResolved;

        protected override void OnDestroyed() => FateRules.Resolved -= OnResolved;

        private void OnResolved(PlayerCharacter pc, Fate fate) => Redraw();

        protected override void OnUpdate()
        {
            if (IsShown && InputMap.Instance.TopContext != InputContext.TextEntry && GameInput.Instance.KeyDown(KeyCode.Space)) Close();
        }

        /// <summary>A row's button: down buys the fate, up returns it (retail 0x56FE70). A press that
        /// cannot be paid for, or of a fate armed already, leaves the button as it was.</summary>
        public bool Toggle(Fate fate)
        {
            PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (pc == null) return false;
            bool changed = FateRules.IsArmed(pc, fate) ? FateRules.Deactivate(pc, fate) : FateRules.Activate(pc, fate);
            if (changed) _events?.Ui.Raise(UiSound.ButtonClick);
            Redraw();
            return changed;
        }

        private void Redraw()
        {
            PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            for (int i = 0; i < ButtonArts.Length; i++)
            {
                if (!ButtonArts[i]) continue;
                ButtonArts[i].Frame = pc != null && FateRules.IsArmed(pc, (Fate)i) ? 1 : 0;
                if (_sprites != null) ButtonArts[i].Apply(_sprites);
            }
        }
    }
}
